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
/// Одне прозоре вікно на вибраний монітор. Кадр малюється офскрін у роздільності
/// цього монітора (свічення — це плавний градієнт, деталізація не потрібна), тому
/// зміна слайдера коштує десятки мілісекунд, а не секунди.
/// </summary>
public sealed class OverlayManager : IDisposable
{
    /// <summary>Бюджет градієнта в пікселях — той самий, що в GlowSurface.</summary>
    private const double Reach = 120;

    private readonly Dictionary<string, GlowOverlayWindow> _windows = new();
    private readonly Dictionary<string, ImageSource> _frameCache = new();
    private readonly GlowSurface _generator = new();
    private readonly DispatcherTimer _cursorTimer;

    private bool _visible;
    private double _lineWidth = -1;
    private int _kelvin = -1;
    private double _intensity = -1;
    private ImageSource? _frame;

    public IReadOnlyCollection<GlowOverlayWindow> Windows => _windows.Values;

    public OverlayManager()
    {
        _cursorTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(70),
        };
        _cursorTimer.Tick += (_, _) => UpdateHoles();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public void Apply(
        double lineWidth,
        int kelvin,
        double intensity,
        bool visible,
        IReadOnlyCollection<string> enabledScreens)
    {
        // Без дзвінка рамки немає: вікна не створюємо, кадри не малюємо і
        // відпускаємо все, що тримали, — у треї програма має майже не займати пам'ять.
        if (!visible)
        {
            SetVisible(false);
            ReleaseRenderResources();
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

        if (settingsChanged || _frame is null)
        {
            foreach (var window in _windows.Values)
                window.SetFrame(GetFrame(window, lineWidth, kelvin, intensity));

            _frame = GetFrame(_windows.Values.First(), lineWidth, kelvin, intensity);
        }

        SetVisible(visible);
    }

    /// <summary>
    /// Закриває оверлеї й віддає пам'ять: повноекранні layered-вікна та кадри
    /// в роздільності монітора — найдорожче, що тримає програма.
    /// </summary>
    private void ReleaseRenderResources()
    {
        var hadWindows = _windows.Count > 0;
        var hadFrames = _frame is not null || _frameCache.Count > 0;

        if (hadWindows)
        {
            foreach (var window in _windows.Values)
            {
                window.SetFrame(null);
                window.Close();
            }

            _windows.Clear();
            _visible = false;
            _lineWidth = _kelvin = -1;
            _intensity = -1;
        }

        if (hadFrames)
        {
            _frameCache.Clear();
            _frame = null;
        }

        if (!hadWindows && !hadFrames) return;

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        TrimWorkingSet();
    }

    /// <summary>
    /// Обрізає робочий набір, коли вікно програми пішло в трей: без дзвінка
    /// інтерфейс не потрібен, і система може забрати сторінки.
    /// </summary>
    public void TrimMemory()
    {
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
        if (visible == _visible) return;
        _visible = visible;

        foreach (var window in _windows.Values)
        {
            if (visible)
            {
                window.ShowOverlay();
                window.Reposition();
            }
            else
            {
                window.HideOverlay();
            }
        }

        if (visible) _cursorTimer.Start();
        else _cursorTimer.Stop();
    }

    /// <summary>
    /// Кадр малюється в пікселях конкретного монітора й кешується: без blur це векторний
    /// градієнт, тому повна роздільність коштує десятки мілісекунд і дає чистий край.
    /// </summary>
    private ImageSource GetFrame(GlowOverlayWindow window, double lineWidth, int kelvin, double intensity)
    {
        var key = $"{window.PixelWidth}x{window.PixelHeight}|{lineWidth:0.##}|{kelvin}|{intensity:0.##}";
        if (_frameCache.TryGetValue(key, out var cached)) return cached;

        var frame = RenderFrame(window.PixelWidth, window.PixelHeight, lineWidth, kelvin, intensity);
        _frameCache[key] = frame;
        return frame;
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
        var screens = WinForms.Screen.AllScreens
            .Where(screen => enabledScreens.Contains(screen.DeviceName))
            .ToArray();

        if (screens.Length == 0 && WinForms.Screen.PrimaryScreen is { } primary)
            screens = new[] { primary };

        var changed = false;
        var keep = screens.Select(screen => screen.DeviceName).ToHashSet();

        foreach (var name in _windows.Keys.Where(name => !keep.Contains(name)).ToArray())
        {
            _windows[name].Close();
            _windows.Remove(name);
            changed = true;
        }

        foreach (var screen in screens)
        {
            if (_windows.TryGetValue(screen.DeviceName, out var existing))
            {
                if (existing.ScreenBounds == screen.Bounds) continue;
                existing.Close();
                _windows.Remove(screen.DeviceName);
            }

            _windows[screen.DeviceName] = new GlowOverlayWindow(screen);
            changed = true;
        }

        if (!changed) return;

        _frameCache.Clear();
        _frame = null;
        _visible = false;
        _cursorTimer.Stop();
    }

    /// <summary>
    /// Отвір навколо курсора: свічення поступається місцем лише тоді, коли курсор
    /// підійшов до краю, — інакше кожен рух мишки перемальовував би весь екран.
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

        foreach (var window in _windows.Values)
        {
            var here = nearEdge && window.DeviceName == screen.DeviceName;
            window.SetHole(here ? new Point(cursor.X, cursor.Y) : null);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            foreach (var window in _windows.Values) window.Close();
            _windows.Clear();
            _cursorTimer.Stop();
            _visible = false;
            _frame = null;
            _frameCache.Clear();
            _lineWidth = _kelvin = -1;
            _intensity = -1;
        });
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _cursorTimer.Stop();
        foreach (var window in _windows.Values) window.Close();
        _windows.Clear();
    }
}
