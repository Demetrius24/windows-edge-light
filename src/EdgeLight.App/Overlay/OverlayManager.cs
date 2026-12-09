using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EdgeLight.App.Rendering;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace EdgeLight.App.Overlay;

/// <summary>
/// Рамка на вибраних моніторах. Кожен екран малюється чотирма вузькими смугами
/// (верх, низ, ліво, право), а не одним вікном на весь екран: отвір навколо курсора
/// змушує перемальовувати вікно цілком, і повноекранне вікно 4K на програмному
/// рендері з'їдало ціле ядро — саме звідси була затримка під курсором.
/// Кадр малюється офскрін у роздільності монітора й кешується, а смуги лише
/// вирізають з нього свою частину.
/// </summary>
public sealed class OverlayManager : IDisposable
{
    /// <summary>Бюджет градієнта в пікселях — той самий, що в GlowSurface.</summary>
    private const double Reach = 120;

    private readonly Dictionary<string, List<GlowOverlayWindow>> _windows = new();
    private readonly Dictionary<string, System.Drawing.Rectangle> _bounds = new();
    private readonly Dictionary<string, ImageSource> _frameCache = new();
    private readonly HashSet<string> _enabled = new();
    private readonly GlowSurface _generator = new();
    private readonly DispatcherTimer _cursorTimer;
    private readonly DispatcherTimer _displayTimer;

    /// <summary>Останній стан, який просив інтерфейс: після зміни екранів його повторюємо.</summary>
    private string[] _lastScreens = Array.Empty<string>();
    private bool _lastVisible;

    private bool _visible;
    private double _lineWidth = -1;
    private int _kelvin = -1;
    private double _intensity = -1;
    private bool _framesReady;
    private int _showGeneration;
    private TimeSpan _lastPause;

    public IReadOnlyCollection<GlowOverlayWindow> Windows =>
        _windows.Values.SelectMany(windows => windows).ToArray();

    public OverlayManager()
    {
        _cursorTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(70),
        };
        _cursorTimer.Tick += (_, _) => UpdateHoles();

        // Екрани заспокоюються не одразу після вимкнення чи вмикання монітора:
        // повторюємо стан один раз, коли система вже віддала нові межі.
        _displayTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(700),
        };
        _displayTimer.Tick += (_, _) =>
        {
            _displayTimer.Stop();
            Reapply();
        };

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public void Apply(
        double lineWidth,
        int kelvin,
        double intensity,
        bool visible,
        IReadOnlyCollection<string> enabledScreens)
    {
        var applyWatch = Stopwatch.StartNew();
        OverlayTrace.Write($"apply enter visible={visible} screens={enabledScreens.Count}");

        // Запам'ятовуємо бажаний стан: після зміни екранів його треба повторити,
        // інакше рамка зникає й повертається лише від зміни налаштувань.
        _lastVisible = visible;
        _lastScreens = enabledScreens.ToArray();

        // Без дзвінка рамки немає: вікна не створюємо і нічого не малюємо.
        if (!visible)
        {
            SetVisible(false);
            return;
        }

        EnsureWindows(enabledScreens);

        if (_windows.Count == 0)
        {
            SetVisible(false);
            return;
        }

        var settingsChanged = Math.Abs(lineWidth - _lineWidth) > 0.001
                              || kelvin != _kelvin
                              || Math.Abs(intensity - _intensity) > 0.001;

        if (settingsChanged)
        {
            _lineWidth = lineWidth;
            _kelvin = kelvin;
            _intensity = intensity;
            _frameCache.Clear();
        }

        var frameWatch = Stopwatch.StartNew();
        if (settingsChanged || !_framesReady)
        {
            foreach (var device in _enabled)
            {
                if (!_windows.TryGetValue(device, out var windows)) continue;

                var screen = _bounds[device];
                var frame = GetFrame(screen, lineWidth, kelvin, intensity);

                // Смуги беруть готові пікселі: зайвий рендер на кожне вікно не потрібен.
                foreach (var window in windows)
                {
                    var cropWatch = Stopwatch.StartNew();
                    var crop = Crop(frame, window);
                    var cropMs = cropWatch.ElapsedMilliseconds;
                    cropWatch.Restart();
                    window.SetFrame(crop);
                    OverlayTrace.Write($"crop {window.CropRect.Width}x{window.CropRect.Height}: "
                                       + $"{cropMs}ms, set={cropWatch.ElapsedMilliseconds}ms");
                }
            }

            _framesReady = true;
        }

        var frameMs = frameWatch.ElapsedMilliseconds;
        var showWatch = Stopwatch.StartNew();
        SetVisible(visible);
        var pause = GC.GetTotalPauseDuration();
        OverlayTrace.Write($"apply total={applyWatch.ElapsedMilliseconds}ms frames={frameMs}ms "
                           + $"show={showWatch.ElapsedMilliseconds}ms "
                           + $"gc pause={((pause - _lastPause).TotalMilliseconds):0}ms gen2={GC.CollectionCount(2)}");
        _lastPause = pause;
    }

    /// <summary>
    /// Відпускає кадри смуг, але лишає готовий кадр у кеші: повторне вмикання
    /// світла після паузи не має знову малювати 4K-кадр (це секунда роботи).
    /// Кеш чиститься лише коли панель іде в трей або змінюються налаштування.
    /// </summary>
    private void ReleaseWindowFrames()
    {
        foreach (var window in _windows.Values.SelectMany(windows => windows)) window.SetFrame(null);
        _framesReady = false;
    }

    /// <summary>Повне прибирання кадрів: кеш розмірів зникає, пам'ять повертається системі.</summary>
    private void DropFrames()
    {
        ReleaseWindowFrames();
        _frameCache.Clear();
        _lineWidth = _kelvin = -1;
        _intensity = -1;

        // Без блокуючого збирання: воно спиняло інтерфейс на 100–200 мс саме
        // в момент перемикання, а сторінки система забере сама.
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
    }

    /// <summary>
    /// Обрізає робочий набір, коли вікно програми пішло в трей: без дзвінка
    /// інтерфейс не потрібен, і система може забрати сторінки.
    /// </summary>
    /// <summary>
    /// Повторює останній стан після зміни екранів. Раніше тут лишалася тільки
    /// вказівка «непоказано», тому ввімкнений монітор давав короткий спалах, а далі
    /// рамка зникала до першої зміни налаштувань.
    /// </summary>
    private void Reapply()
    {
        if (!_lastVisible) return;
        if (_lineWidth < 0) return;

        Apply(_lineWidth, _kelvin, _intensity, true, _lastScreens);
    }

    public void TrimMemory()
    {
        // У треї без дзвінка рамка не потрібна: закриваємо і вікна, і кадри, щоб
        // програма справді спала. Під час дзвінка вікна лишаються — інакше рамка зникла б.
        if (!_visible)
        {
            DropFrames();
            CloseAllWindows();
        }

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        TrimWorkingSet();
    }

    /// <summary>Віддає сторінки системі: у треї програма спить і пам'ять їй не потрібна.</summary>
    private static void TrimWorkingSet()
    {
        try
        {
            EmptyWorkingSet(Process.GetCurrentProcess().Handle);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Старі Windows — просто без обрізання.
        }
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(IntPtr process);

    private void SetVisible(bool visible)
    {
        _visible = visible;
        _showGeneration++;

        var pending = new List<GlowOverlayWindow>();

        foreach (var (device, windows) in _windows)
        {
            var screenOn = _enabled.Contains(device);

            foreach (var window in windows)
            {
                if (visible && screenOn)
                {
                    if (!window.IsVisible) pending.Add(window);
                }
                else
                {
                    window.HideOverlay();

                    // Вимкнений екран більше не покаже цей кадр: тримаємо лише вікна,
                    // щоб наступне вмикання не створювало їх заново пів секунди.
                    // Кадр відпущено — наступне вмикання мусить узяти його з кешу,
                    // інакше смуги показалися б порожніми (без свічення).
                    if (!screenOn)
                    {
                        window.SetFrame(null);
                        _framesReady = false;
                    }
                }
            }
        }

        if (visible) _cursorTimer.Start();
        else _cursorTimer.Stop();

        // Перший показ шару коштує 40–80 мс на вікно: на 4K-екрані це пів секунди
        // суцільного застигання. Показуємо по одному на прохід черги — панель
        // і перемикачі відповідають одразу, а смуги з'являються за кілька кадрів.
        ShowNext(pending, _showGeneration, 0);
    }

    private void ShowNext(List<GlowOverlayWindow> pending, int generation, int index)
    {
        if (index >= pending.Count || generation != _showGeneration) return;

        var windowWatch = Stopwatch.StartNew();
        pending[index].ShowOverlay();
        var showMs = windowWatch.ElapsedMilliseconds;
        if (showMs > 5)
            OverlayTrace.Write($"window show {pending[index].CropRect.Width}x{pending[index].CropRect.Height}: {showMs}ms");

        if (index + 1 >= pending.Count) return;

        _cursorTimer.Dispatcher.BeginInvoke(DispatcherPriority.Background,
            () => ShowNext(pending, generation, index + 1));
    }

    /// <summary>Ставить отвір туди, де зараз курсор; решта смуг отвір закриває.</summary>
    public void MoveHole(Point screenPoint)
    {
        if (!_visible) return;

        foreach (var window in _windows.Values.SelectMany(windows => windows))
        {
            window.SetHole(window.Hits(screenPoint) ? screenPoint : null);
        }
    }

    /// <summary>Прибирає отвір з усіх смуг: курсор далеко від краю.</summary>
    private void CloseHoles()
    {
        foreach (var window in _windows.Values.SelectMany(windows => windows)) window.SetHole(null);
    }

    /// <summary>
    /// Кадр малюється в пікселях конкретного монітора й кешується: без blur це векторний
    /// градієнт, тому повна роздільність коштує десятки мілісекунд і дає чистий край.
    /// </summary>
    private ImageSource GetFrame(
        System.Drawing.Rectangle screen,
        double lineWidth,
        int kelvin,
        double intensity)
    {
        var key = $"{screen.Width}x{screen.Height}|{lineWidth:0.##}|{kelvin}|{intensity:0.##}";
        if (_frameCache.TryGetValue(key, out var cached)) return cached;

        var renderWatch = Stopwatch.StartNew();
        var frame = RenderFrame(screen.Width, screen.Height, lineWidth, kelvin, intensity);
        OverlayTrace.Write($"render {screen.Width}x{screen.Height}: {renderWatch.ElapsedMilliseconds}ms");
        _frameCache[key] = frame;
        return frame;
    }

    private static ImageSource Crop(ImageSource frame, GlowOverlayWindow window)
    {
        var cropped = new CroppedBitmap((BitmapSource)frame, window.CropRect);
        cropped.Freeze();
        return cropped;
    }

    private ImageSource RenderFrame(int pixelWidth, int pixelHeight, double lineWidth, int kelvin, double intensity)
    {
        var width = Math.Max(2, pixelWidth);
        var height = Math.Max(2, pixelHeight);

        _generator.LineWidth = lineWidth;
        _generator.Kelvin = kelvin;
        _generator.Intensity = intensity;
        _generator.Width = width;
        _generator.Height = height;
        _generator.Measure(new Size(width, height));
        _generator.Arrange(new Rect(0, 0, width, height));
        _generator.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(_generator);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// Вікна тримаються рівно для вибраних моніторів і перебудовуються, якщо змінився
    /// набір екранів або їхні межі (інша роздільність, поворот, інший DPI).
    /// </summary>
    private void EnsureWindows(IReadOnlyCollection<string> enabledScreens)
    {
        var screens = WinForms.Screen.AllScreens.ToDictionary(screen => screen.DeviceName);

        _enabled.Clear();
        foreach (var name in enabledScreens)
        {
            if (screens.ContainsKey(name)) _enabled.Add(name);
        }

        if (_enabled.Count == 0 && WinForms.Screen.PrimaryScreen is { } primary)
            _enabled.Add(primary.DeviceName);

        var changed = false;

        // Вікна вимкненого екрана лишаються: створення чотирьох вікон на 4K коштує
        // пів секунди, і саме воно гальмувало кожне повторне вмикання екрана.
        foreach (var name in _windows.Keys.ToArray())
        {
            if (screens.TryGetValue(name, out var screen) && _bounds[name] == screen.Bounds) continue;
            CloseWindows(name);
            changed = true;
        }

        foreach (var name in _enabled)
        {
            if (_windows.ContainsKey(name)) continue;

            var screen = screens[name];
            var createWatch = Stopwatch.StartNew();
            _windows[name] = CreateWindows(screen);
            OverlayTrace.Write($"create 4 windows {name} {screen.Bounds}: {createWatch.ElapsedMilliseconds}ms");
            _bounds[name] = screen.Bounds;
            changed = true;
        }

        if (!changed) return;

        // Кеш кадрів не чистимо: ключ містить розмір екрана, тому вимкнений
        // і знову ввімкнений екран отримує готовий кадр, а не новий рендер на 4K.
        _framesReady = false;
        _cursorTimer.Stop();
    }

    /// <summary>
    /// Чотири смуги на екран. Верх і низ ідуть на всю ширину й містять кути,
    /// тому бічні смуги займають лише середину — інакше кути подвоїли б яскравість.
    /// </summary>
    private static List<GlowOverlayWindow> CreateWindows(WinForms.Screen screen)
    {
        var b = screen.Bounds;
        var reach = (int)Reach;
        var top = Math.Min(reach, b.Height / 2);
        var side = Math.Min(reach, b.Width / 2);
        var middle = Math.Max(1, b.Height - 2 * top);

        return new List<GlowOverlayWindow>
        {
            new(screen, new System.Drawing.Rectangle(b.Left, b.Top, b.Width, top)),
            new(screen, new System.Drawing.Rectangle(b.Left, b.Bottom - top, b.Width, top)),
            new(screen, new System.Drawing.Rectangle(b.Left, b.Top + top, side, middle)),
            new(screen, new System.Drawing.Rectangle(b.Right - side, b.Top + top, side, middle)),
        };
    }

    private void CloseWindows(string deviceName)
    {
        if (!_windows.Remove(deviceName, out var windows)) return;

        foreach (var window in windows)
        {
            window.SetFrame(null);
            window.Close();
        }

        _bounds.Remove(deviceName);
    }

    private void CloseAllWindows()
    {
        foreach (var window in _windows.Values.SelectMany(windows => windows))
        {
            window.SetFrame(null);
            window.Close();
        }

        _windows.Clear();
        _bounds.Clear();
    }

    /// <summary>
    /// Отвір навколо курсора: свічення поступається місцем лише тоді, коли курсор
    /// підійшов до краю, — інакше кожен рух мишки перемальовував би екран.
    /// </summary>
    private void UpdateHoles()
    {
        if (!_visible) return;

        var cursor = WinForms.Cursor.Position;
        var screen = WinForms.Screen.FromPoint(cursor);
        var bounds = screen.Bounds;
        var margin = (int)(Reach * 1.6);
        var nearEdge = cursor.X - bounds.Left < margin
                       || bounds.Right - cursor.X < margin
                       || cursor.Y - bounds.Top < margin
                       || bounds.Bottom - cursor.Y < margin;

        if (nearEdge) MoveHole(new Point(cursor.X, cursor.Y));
        else CloseHoles();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            // Незавершений показ смуг спиняємо, але вікна не закриваємо: смуги на
            // екрані, який лишився, мають горіти далі без блимання. Вікна зі
            // старими межами прибере EnsureWindows під час повторення стану.
            _showGeneration++;
            _cursorTimer.Stop();
            _visible = false;
            _framesReady = false;
            _frameCache.Clear();

            // Ширина, температура й інтенсивність лишаються: повторення стану
            // має намалювати рамку без участі панелі.
            _displayTimer.Stop();
            _displayTimer.Start();
        });
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _cursorTimer.Stop();
        _displayTimer.Stop();
        DropFrames();
        CloseAllWindows();
    }
}
