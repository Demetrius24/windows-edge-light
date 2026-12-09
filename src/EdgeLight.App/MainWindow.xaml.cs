using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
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
    private readonly DispatcherTimer _saveTimer;
    private readonly TrayIcon _tray;
    private readonly UpdateService _updates;
    private readonly bool _startHidden;

    /// <summary>Тільки ці властивості потрапляють у файл; дзвінок і статус — ні.</summary>
    private static readonly HashSet<string?> SavedProperties = new()
    {
        nameof(PanelState.LineWidth),
        nameof(PanelState.Kelvin),
        nameof(PanelState.Intensity),
        nameof(PanelState.IsAuto),
        nameof(PanelState.IsManualOn),
        nameof(PanelState.IsUkrainian),
        nameof(PanelState.IsEnglish),
        nameof(PanelState.Screens),
    };

    /// <summary>Повзунки сиплють змінами на кожен піксель — їх застосовуємо з паузою.</summary>
    private static readonly HashSet<string?> SliderProperties = new()
    {
        nameof(PanelState.LineWidth),
        nameof(PanelState.Kelvin),
        nameof(PanelState.Intensity),
    };

    private bool _exitRequested;
    private string? _lastPollError;

    /// <param name="startHidden">
    /// Запуск з автозапуску: вікно не показується, тільки трей і рамка.
    /// </param>
    public MainWindow(bool startHidden = false)
    {
        _startHidden = startHidden;

        InitializeComponent();

        // Тінь панелі малюємо готовим бітмапом: живий DropShadowEffect у
        // програмному рендері перераховувався, коли над панеллю з'являлась
        // рамка, і блокував потік на секунду.
        Panel.SizeChanged += (_, _) => SchedulePanelShadow();

        // Панель має відкритися з тими самими повзунками, що були вчора.
        _state.Restore(SettingsStore.Load());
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

        // Налаштування пишуться самі: пів секунди після останньої зміни.
        // Кнопки «Зберегти» немає, тому пропустити збереження неможливо.
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveSettings();
        };

        _state.PropertyChanged += (_, e) =>
        {
            // Перемикачі мають спрацьовувати одразу: пауза 120 мс, потрібна
            // повзункам, робила кожен клік помітно повільним.
            if (SliderProperties.Contains(e.PropertyName))
            {
                _applyTimer.Stop();
                _applyTimer.Start();
            }
            else
            {
                _applyTimer.Stop();
                Apply();
            }

            if (!SavedProperties.Contains(e.PropertyName)) return;

            _saveTimer.Stop();
            _saveTimer.Start();
        };
        _timer = new System.Threading.Timer(_ => Poll(), null, 250, 250);

        _tray = new TrayIcon(this, _state, ExitApp);

        _updates = new UpdateService();
        _updates.Start();

        // Запуск з автозапуску не показує вікно, тому рамка має запрацювати одразу.
        if (_startHidden) Apply();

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
        // Вихід із системи або вимкнення Windows має закривати програму: під час
        // завершення сеансу закриття вікна справжнє, а не «сховати в трей».
        // Інакше фонове вікно заважає системі завершити сеанс.
        Application.Current.SessionEnding += OnSessionEnding;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            Application.Current.SessionEnding -= OnSessionEnding;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _timer.Dispose();
            _tray.Dispose();
            (_usageSource as IDisposable)?.Dispose();
            _overlays.Dispose();

            SaveSettings();

            // Тихе оновлення: якщо нова версія вже завантажена, підміняємо файл на виході.
            var updateDirectory = _updates.UpdateDirectory;
            _updates.Dispose();
            if (UpdateService.ApplyStaged(updateDirectory)) AppLog.Write("оновлення: застосовано");

            AppLog.Write("вихід");

            // Вікно може бути жодного разу не показане (автозапуск у трей),
            // тому закриття закриває й програму.
            Application.Current?.Shutdown();
        };
    }

    /// <summary>Другий запуск програми просить показати панель першого.</summary>
    public void ShowPanelFromSecondInstance() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => _tray.ShowPanel());

    private bool _shadowPending;

    /// <summary>Перемальовує тінь один раз на розмір панелі, уже після розкладки.</summary>
    private void SchedulePanelShadow()
    {
        if (_shadowPending) return;
        _shadowPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _shadowPending = false;
            RenderPanelShadow();
        });
    }

    private void RenderPanelShadow()
    {
        var width = Panel.ActualWidth;
        var height = Panel.ActualHeight;
        if (width < 40 || height < 40) return;

        const double margin = 60;
        const double depth = 12;

        // Тінь малюємо в 1x: це розмиття, при 200 % воно й так м'яке, а бітмап
        // виходить учетверо менший (2,5 МБ замість 10 МБ) і малюється вчетверо швидше.
        const double scale = 1;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushOpacity(0.45);
            dc.DrawRoundedRectangle(Brushes.Black, null,
                new Rect(margin, margin + depth, width, height), 24, 24);
            dc.Pop();
        }

        visual.Effect = new BlurEffect { Radius = 22, KernelType = KernelType.Gaussian };

        var watch = Stopwatch.StartNew();
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling((width + margin * 2) * scale),
            (int)Math.Ceiling((height + margin * 2) * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        PanelShadow.Source = bitmap;
        OverlayTrace.Write($"panel shadow {width:0}x{height:0}: {watch.ElapsedMilliseconds}ms");
    }

    private void SaveSettings() => SettingsStore.Save(new AppSettings
    {
        LineWidth = _state.LineWidth,
        Kelvin = _state.Kelvin,
        Intensity = _state.Intensity,
        IsAuto = _state.IsAuto,
        IsManualOn = _state.IsManualOn,
        Language = _state.Ui.Language == AppLanguage.Ukrainian ? "uk" : "en",
        Screens = _state.EnabledScreens.ToList(),
    });

    private void Poll()
    {
        try
        {
            _monitor.Tick();
            _lastPollError = null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[edge-light] poll failed: {ex}");

            // Опитування йде чотири рази на секунду: та сама помилка забила б журнал.
            var message = $"{ex.GetType().Name}: {ex.Message}";
            if (message == _lastPollError) return;

            _lastPollError = message;
            AppLog.Write("опитування камери не вдалося", ex);
        }
    }

    private void OnActivity(CameraActivityEvent e)
    {
        var app = e.IsActive && e.Apps.Count > 0
            ? e.Apps[0].DisplayName.Replace(" (mic)", string.Empty)
            : string.Empty;

        AppLog.Write(e.IsActive
            ? $"камера: дзвінок ({app})"
            : "камера: очікування");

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

    /// <summary>Завершення сеансу — це справжній вихід, а не «сховати в трей».</summary>
    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e) =>
        _exitRequested = true;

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
