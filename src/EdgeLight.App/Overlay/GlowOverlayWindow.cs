using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
    private readonly Image _image = new()
    {
        Stretch = Stretch.Fill,
        IsHitTestVisible = false,
        SnapsToDevicePixels = false,
    };

    private HwndSource? _source;
    private bool _fadeOutPending;
    private Point? _holePoint;

    public GlowOverlayWindow(WinForms.Screen screen)
    {
        _screen = screen;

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

    public int PixelWidth => _screen.Bounds.Width;

    public int PixelHeight => _screen.Bounds.Height;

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
                   + (w == _screen.Bounds.Width && h == _screen.Bounds.Height ? " · OK" : " · РОЗБІЖНІСТЬ")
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

        Reposition();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmDpiChanged) return IntPtr.Zero;

        // Свій прямокутник у фізичних пікселях важливіший за підказку системи:
        // інакше WPF масштабує вікно під DPI монітора й рамка стає маленьким квадратом.
        Reposition();
        handled = true;
        return IntPtr.Zero;
    }

    /// <summary>Вікно рівно по фізичних межах монітора (без перерахунку в DIP).</summary>
    public void Reposition()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var bounds = _screen.Bounds;

        // Рамку бачить лише власник екрана: у демонстрації її немає, а обличчя людини
        // все одно підсвічується локально. На Windows до 2004 виклик не спрацює й
        // рамка лишиться видимою — це краще, ніж чорний прямокутник від WDA_MONITOR.
        _ = SetWindowDisplayAffinity(handle, WdaExcludeFromCapture);
        SetWindowPos(handle, HwndTopmost, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            SwpNoActivate | SwpShowWindow);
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
        var radius = Math.Min(HoleRadius, Math.Min(_image.ActualWidth, _image.ActualHeight) / 2);

        var full = new RectangleGeometry(new Rect(0, 0, _image.ActualWidth, _image.ActualHeight));
        var hole = new EllipseGeometry(local, radius, radius);
        var clip = new CombinedGeometry(GeometryCombineMode.Exclude, full, hole);
        clip.Freeze();

        _image.Clip = clip;
        _holePoint = screenPoint;
    }

    public void ShowOverlay()
    {
        if (!IsVisible)
        {
            _fadeOutPending = false;
            Opacity = 1;
            Show();
            Reposition();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            return;
        }

        if (_fadeOutPending)
        {
            _fadeOutPending = false;
            BeginAnimation(OpacityProperty, new DoubleAnimation(Opacity, 1, TimeSpan.FromMilliseconds(120)));
        }
    }

    public void HideOverlay()
    {
        if (!IsVisible) return;

        SetHole(null);
        _fadeOutPending = true;
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) =>
        {
            if (!_fadeOutPending) return;
            _fadeOutPending = false;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    protected override void OnClosed(EventArgs e)
    {
        _source?.RemoveHook(WndProc);
        _source = null;
        base.OnClosed(e);
    }
}
