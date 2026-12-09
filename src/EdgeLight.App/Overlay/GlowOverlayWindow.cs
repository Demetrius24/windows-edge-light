using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace EdgeLight.App.Overlay;

/// <summary>
/// Прозоре вікно поверх екрана з рамкою. Кліки проходять крізь нього,
/// фокус не забирається, у панелі задач його немає.
/// Вміст — готовий бітмап: живий BlurEffect у layered-вікні коштує секунди,
/// а кадр змінюється лише тоді, коли користувач рухає слайдер.
/// </summary>
public sealed class GlowOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    /// <summary>Вікно видно лише на екрані й немає в демонстрації (Windows 10 2004+).</summary>
    private const uint WdaExcludeFromCapture = 0x00000011;
    private static readonly IntPtr HwndTopmost = new(-1);

    /// <summary>WM_DPICHANGED: без нього WPF сам переставляє вікно під DPI монітора.</summary>
    private const int WmDpiChanged = 0x02E0;

    /// <summary>Радіус «вікна» навколо курсора, крізь яке видно робочий стіл (DIP).</summary>
    private const double HoleRadius = 120;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint affinity);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private readonly WinForms.Screen _screen;

    /// <summary>Смуга екрана, яку малює це вікно: повний екран коштував надто дорого.</summary>
    private readonly System.Drawing.Rectangle _bounds;

    private readonly Image _image = new()
    {
        Stretch = Stretch.Fill,
        IsHitTestVisible = false,
        SnapsToDevicePixels = false,
    };

    private HwndSource? _source;
    private Point? _holePoint;
    private bool _captureExcluded;
    private bool _closed;

    public GlowOverlayWindow(WinForms.Screen screen, System.Drawing.Rectangle bounds)
    {
        _screen = screen;
        _bounds = bounds;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Content = _image;
    }

    public string DeviceName => _screen.DeviceName;

    public System.Drawing.Rectangle ScreenBounds => _screen.Bounds;

    /// <summary>Частина кадру екрана, яку показує це вікно.</summary>
    public Int32Rect CropRect => new(
        _bounds.Left - _screen.Bounds.Left,
        _bounds.Top - _screen.Bounds.Top,
        _bounds.Width,
        _bounds.Height);

    /// <summary>Чи потрапляє отвір навколо курсора в межі цієї смуги.</summary>
    public bool Hits(Point screenPoint) =>
        screenPoint.X + HoleRadius >= _bounds.Left
        && screenPoint.X - HoleRadius <= _bounds.Right
        && screenPoint.Y + HoleRadius >= _bounds.Top
        && screenPoint.Y - HoleRadius <= _bounds.Bottom;

    public double DpiScale => _source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;

    /// <summary>
    /// true — рамка прихована від демонстрації екрана (і запису), але лишається
    /// видимою власнику екрана. false — система не підтримує виключення.
    /// </summary>
    public bool CaptureExcluded
    {
        get
        {
            var handle = new WindowInteropHelper(this).Handle;
            return handle != IntPtr.Zero
                   && GetWindowDisplayAffinity(handle, out var affinity)
                   && affinity == WdaExcludeFromCapture;
        }
    }

    /// <summary>Фактичний прямокутник вікна на екрані — для діагностики мультимонітора.</summary>
    public string Geometry
    {
        get
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out var rect)) return "немає вікна";

            var w = rect.Right - rect.Left;
            var h = rect.Bottom - rect.Top;
            return $"screen {_screen.Bounds} · window {rect.Left},{rect.Top} {w}x{h} · dpi {DpiScale:0.##}"
                   + (rect.Left == _bounds.Left && rect.Top == _bounds.Top && w == _bounds.Width && h == _bounds.Height
                       ? " · OK"
                       : " · РОЗБІЖНІСТЬ")
                   + (CaptureExcluded ? " · capture: приховано" : " · capture: ВИДИМО");
        }
    }

    /// <summary>null — кадр відпускається, пам'ять під нього звільняється.</summary>
    public void SetFrame(ImageSource? frame) => _image.Source = frame;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle,
            exStyle | WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate);

        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmDpiChanged) return IntPtr.Zero;

        // Свій прямокутник у фізичних пікселях важливіший за підказку системи:
        // інакше WPF масштабує вікно під DPI монітора й рамка стає маленьким квадратом.
        ApplyBounds();

        // WPF перераховує розмір вікна вже після нашої обробки зміни DPI, тому
        // повторюємо в кінці розкладки: інакше смуга на 200%-моніторі стає вдвічі товщою.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ApplyBounds);
        handled = true;
        return IntPtr.Zero;
    }

    /// <summary>Вікно рівно по фізичних межах своєї смуги.</summary>
    public void Reposition()
    {
        ApplyBounds();
    }

    private void ApplyBounds()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        // Рамку бачить лише власник екрана: у демонстрації її немає, а обличчя людини
        // все одно підсвічується локально. На Windows до 2004 виклик не спрацює й
        // рамка лишиться видимою — це краще, ніж чорний прямокутник від WDA_MONITOR.
        var watch = Stopwatch.StartNew();
        // Без SWP_SHOWWINDOW: вікно показує сам Show(), і перше встановлення
        // прямокутника не має тягнути за собою показ шару.
        SetWindowPos(handle, HwndTopmost, _bounds.Left, _bounds.Top, _bounds.Width, _bounds.Height,
            SwpNoActivate | SwpShowWindow);
        OverlayTrace.Write($"bounds {_bounds.Width}x{_bounds.Height} setwindowpos={watch.ElapsedMilliseconds}ms");
    }

    /// <summary>
    /// Вирізає в рамці круглий отвір навколо курсора, щоб під свіченням було видно
    /// і чути кліки по тому, що під ним. null — отвір закривається.
    /// </summary>
    public void SetHole(Point? screenPoint)
    {
        if (screenPoint is null)
        {
            if (_holePoint is null) return;
            _holePoint = null;
            _image.Clip = null;
            return;
        }

        if (_holePoint is { } previous
            && Math.Abs(previous.X - screenPoint.Value.X) < 3
            && Math.Abs(previous.Y - screenPoint.Value.Y) < 3)
        {
            return;
        }

        if (!IsVisible || _image.ActualWidth < 2 || _image.ActualHeight < 2) return;

        // Курсор задається в екранних координатах, а обрізання — у DIP елемента,
        // тому перераховуємо через сам елемент: це враховує і DPI, і зсув вікна.
        var local = _image.PointFromScreen(screenPoint.Value);

        // Радіус не обрізаємо розміром смуги: смуга лише показує свою частину
        // отвору, а обрізання робило отвір удвічі меншим, ніж до смуг.
        const double radius = HoleRadius;

        var full = new RectangleGeometry(new Rect(0, 0, _image.ActualWidth, _image.ActualHeight));
        var hole = new EllipseGeometry(local, radius, radius);
        var clip = new CombinedGeometry(GeometryCombineMode.Exclude, full, hole);
        clip.Freeze();

        _image.Clip = clip;
        _holePoint = screenPoint;
    }

    /// <summary>
    /// Показ без анімації: кожен кадр прозорості — це нова поверхня шару, і
    /// плавне згасання коштувало сотні мілісекунд саме в момент перемикача.
    /// </summary>
    public void ShowOverlay()
    {
        // Вікно могло закритися, поки показ стояв у черзі диспетчера:
        // Show() на закритому вікні кидає виняток і спиняє решту смуг.
        if (_closed || IsVisible) return;

        var watch = Stopwatch.StartNew();
        // Спершу невидиме вікно, потім точний прямокутник і показ: так перший
        // SetWindowPos на лівій смузі не блокує потік на секунду.
        Opacity = 0;
        Show();
        var showMs = watch.ElapsedMilliseconds;
        watch.Restart();
        Reposition();
        Opacity = 1;

        // Виключення з запису ставимо після першого показу: на щойно створеному
        // вікні цей виклик змушував DWM перебудовувати поверхню й блокував потік.
        if (!_captureExcluded)
        {
            var handle = new WindowInteropHelper(this).Handle;
            _captureExcluded = handle != IntPtr.Zero
                               && SetWindowDisplayAffinity(handle, WdaExcludeFromCapture);
        }

        OverlayTrace.Write($"show {_bounds.Width}x{_bounds.Height} show={showMs}ms "
                           + $"reposition={watch.ElapsedMilliseconds}ms capture={_captureExcluded}");
    }

    public void HideOverlay()
    {
        if (!IsVisible) return;

        SetHole(null);
        Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _source?.RemoveHook(WndProc);
        _source = null;
        base.OnClosed(e);
    }
}
