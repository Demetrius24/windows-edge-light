using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using EdgeLight.App.Overlay;
using EdgeLight.Core.Camera;
using Microsoft.Win32;

namespace EdgeLight.App;

public partial class MainWindow : Window
{
    private readonly PanelState _state = new();
    private readonly OverlayManager _overlays = new();
    private readonly ICameraUsageSource _usageSource;
    private readonly CameraActivityMonitor _monitor;
    private readonly System.Threading.Timer _timer;
    private readonly DispatcherTimer _applyTimer;
    private readonly TrayIcon _tray;
    private readonly UpdateService _updates;
    private bool _exitRequested;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _state;

        // Суто камера: MF sensor activity (реальний стрімінг) + реєстр webcam там, де він ще пише.
        // Мікрофон не використовується — дзвінок із вимкненою камерою рамку не вмикає.
        _usageSource = new CompositeCameraUsageSource(
            new SensorActivityCameraUsageSource(),
            new RegistryCameraUsageSource());

        _monitor = new CameraActivityMonitor(
            _usageSource,
            TimeProvider.System,
            new CameraMonitorOptions
            {
                StartDebounce = TimeSpan.FromMilliseconds(300),
                StopDebounce = TimeSpan.FromMilliseconds(800),
            },
            OnActivity);

        // Слайдер сипле змінами на кожен піксель — перемальовуємо не частіше ніж раз на 120 мс.
        _applyTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(120),
        };
        _applyTimer.Tick += (_, _) =>
        {
            _applyTimer.Stop();
            Apply();
        };

        _state.PropertyChanged += (_, _) =>
        {
            _applyTimer.Stop();
            _applyTimer.Start();
        };
        _timer = new System.Threading.Timer(_ => Poll(), null, 250, 250);

        _tray = new TrayIcon(this, _state, ExitApp);

        _updates = new UpdateService();
        _updates.Start();

        Loaded += (_, _) =>
        {
            // Прев'ю має той самий масштаб, що й рамка: ширина прев'ю до фізичної ширини
            // екрана (рамка малюється в пікселях монітора, а не в DIP).
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _state.PreviewScale = 280.0 / Math.Max(1, SystemParameters.PrimaryScreenWidth * dpi);
            Apply();
            CenterOnPrimaryScreen();

            // Остаточна висота відома лише після другого проходу розкладки.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, CenterOnPrimaryScreen);
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _timer.Dispose();
            _tray.Dispose();
            (_usageSource as IDisposable)?.Dispose();
            _overlays.Dispose();

            // Тихе оновлення: якщо нова версія вже завантажена, підміняємо файл на виході.
            var updateDirectory = _updates.UpdateDirectory;
            _updates.Dispose();
            UpdateService.ApplyStaged(updateDirectory);
        };
    }

    private void Poll()
    {
        try
        {
            _monitor.Tick();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[edge-light] poll failed: {ex}");
        }
    }

    private void OnActivity(CameraActivityEvent e)
    {
        var app = e.IsActive && e.Apps.Count > 0
            ? e.Apps[0].DisplayName.Replace(" (mic)", string.Empty)
            : string.Empty;

        Dispatcher.BeginInvoke(() =>
        {
            _state.InCall = e.IsActive;
            _state.ActiveApp = app;
        });
    }

    /// <summary>
    /// SizeToContent рахує висоту вже після показу, тому стандартний CenterScreen
    /// на мультимоніторі ставить вікно за старою оцінкою. Центруємо самі.
    /// </summary>
    private void CenterOnPrimaryScreen()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;

        // Після SizeToContent вікно може бути вище за робочу область — тоді
        // притискаємо його до краю, інакше нижні кнопки опиняються під панеллю задач.
        var centered = area.Top + (area.Height - ActualHeight) / 2;
        Top = Math.Max(area.Top, Math.Min(centered, area.Bottom - ActualHeight));
    }

    /// <summary>Монітор підключили або змінили роздільність — список екранів має це побачити.</summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _state.RefreshScreens();
            Apply();
        });

    private void Apply() => _overlays.Apply(
        _state.LineWidth,
        _state.Kelvin,
        _state.Intensity,
        _state.FrameVisible,
        _state.EnabledScreens);

    private void OnToggleClick(object sender, RoutedEventArgs e) => _state.IsManualOn = !_state.IsManualOn;

    private void OnCloseClick(object sender, RoutedEventArgs e) => HideToTray();

    /// <summary>
    /// Ховає панель і віддає системі сторінки, які більше не потрібні: коли вікно
    /// згорнуте, у пам'яті має лишитися тільки рамка й детекція камери.
    /// </summary>
    private void HideToTray()
    {
        Hide();
        _overlays.TrimMemory();
    }

    /// <summary>Хрестик ховає вікно в трей, а не закриває програму.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_exitRequested) return;

        e.Cancel = true;
        HideToTray();
    }

    /// <summary>Повний вихід: тільки з меню трею.</summary>
    private void ExitApp()
    {
        _exitRequested = true;
        Close();
    }

    /// <summary>Згортання ховає панель у трей: рамка й детекція камери працюють далі.</summary>
    private void OnMinimizeClick(object sender, RoutedEventArgs e) => HideToTray();

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        var origin = e.OriginalSource as DependencyObject;
        if (FindAncestor<Slider>(origin) is not null) return;
        if (FindAncestor<ButtonBase>(origin) is not null) return;

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove кидає, якщо кнопку вже відпустили — не критично.
        }
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match) return match;
            node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : null;
        }

        return null;
    }
}
