using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using EdgeLight.App.Rendering;
using WinForms = System.Windows.Forms;

namespace EdgeLight.App;

/// <summary>Монітор у списку екранів: назва, роздільність і чи малювати на ньому рамку.</summary>
public sealed class ScreenOption : INotifyPropertyChanged
{
    private bool _isOn = true;
    private bool _isLocked;

    public ScreenOption(string deviceName, string label)
    {
        DeviceName = deviceName;
        Label = label;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string DeviceName { get; }

    public string Label { get; }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            // Заблокований (єдиний увімкнений) екран вимкнути не можна — інакше рамки не буде ніде.
            if (_isOn == value) return;
            if (IsLocked)
            {
                // Значення не змінилося — штовхаємо його назад у перемикач.
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOn)));
                return;
            }

            _isOn = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOn)));
        }
    }

    /// <summary>Екран блокується, поки він єдиний увімкнений.</summary>
    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (_isLocked == value) return;
            _isLocked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLocked)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanToggle)));
        }
    }

    public bool CanToggle => !_isLocked;
}

/// <summary>Стан панелі: режим, ширина, температура, статус дзвінка, екрани.</summary>
public sealed class PanelState : INotifyPropertyChanged
{
    private static readonly SolidColorBrush GoodBrush = Freeze("#7BD88F");
    private static readonly SolidColorBrush MutedBrush = Freeze("#A2A9B4");

    private double _lineWidth = 10;
    private int _kelvin = 4300;
    private double _intensity = 65;
    private bool _isAuto = true;
    private bool _isManualOn;
    private bool _inCall;
    private string _activeApp = string.Empty;
    private double _previewScale = 1;
    private IReadOnlyCollection<string>? _savedScreens;

    public PanelState()
    {
        // Мова — це не лише написи в XAML: статус, кнопка й назви екранів теж перебудовуються.
        Ui.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(ToggleText));
            RefreshScreens();
        };

        RefreshScreens();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Написи інтерфейсу; XAML читає їх через індексатор: <c>Ui[Width]</c>.</summary>
    public UiText Ui { get; } = new();

    public bool IsUkrainian
    {
        get => Ui.Language == AppLanguage.Ukrainian;
        set { if (value) SetLanguage(AppLanguage.Ukrainian); }
    }

    public bool IsEnglish
    {
        get => Ui.Language == AppLanguage.English;
        set { if (value) SetLanguage(AppLanguage.English); }
    }

    public double LineWidth
    {
        get => _lineWidth;
        set { if (Set(ref _lineWidth, value)) OnPropertyChanged(nameof(FrameVisible)); }
    }

    public int Kelvin
    {
        get => _kelvin;
        set { if (Set(ref _kelvin, value)) OnPropertyChanged(nameof(FrameVisible)); }
    }

    /// <summary>65 % — базова прозорість зі специфікації; 100 % — помітно яскравіше.</summary>
    public double Intensity
    {
        get => _intensity;
        set => Set(ref _intensity, value);
    }

    public bool IsAuto
    {
        get => _isAuto;
        set
        {
            if (!Set(ref _isAuto, value)) return;
            OnPropertyChanged(nameof(IsManual));
            OnPropertyChanged(nameof(CanToggle));
            OnPropertyChanged(nameof(FrameVisible));
        }
    }

    public bool IsManual
    {
        get => !_isAuto;
        set { if (value) IsAuto = false; }
    }

    public bool IsManualOn
    {
        get => _isManualOn;
        set
        {
            if (!Set(ref _isManualOn, value)) return;
            OnPropertyChanged(nameof(ToggleText));
            OnPropertyChanged(nameof(FrameVisible));
        }
    }

    public bool CanToggle => IsManual;

    public string ToggleText => _isManualOn ? Ui["ToggleOff"] : Ui["ToggleOn"];

    public bool InCall
    {
        get => _inCall;
        set
        {
            if (!Set(ref _inCall, value)) return;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusBrush));
            OnPropertyChanged(nameof(FrameVisible));
        }
    }

    public string ActiveApp
    {
        get => _activeApp;
        set { if (Set(ref _activeApp, value)) OnPropertyChanged(nameof(StatusText)); }
    }

    public bool FrameVisible => IsAuto ? InCall : IsManualOn;

    public string StatusText => !LightsEnabled
        ? Ui["StatusNoScreens"]
        : InCall
            ? (string.IsNullOrEmpty(ActiveApp) ? Ui["StatusInCall"] : Ui.Format("StatusInCallApp", ActiveApp))
            : Ui["StatusWaiting"];

    public Brush StatusBrush => InCall ? GoodBrush : MutedBrush;

    /// <summary>
    /// Повертає збережені налаштування у стан. Викликається один раз на старті,
    /// до появи панелі, тому в інтерфейсі немає кнопки «Зберегти».
    /// </summary>
    public void Restore(AppSettings settings)
    {
        // Список екранів скидаємо: перший вибір беремо зі збереженого, а не з типового «все увімкнено».
        _savedScreens = settings.Screens;
        Screens.Clear();

        if (settings.Language == "uk") SetLanguage(AppLanguage.Ukrainian);
        else if (settings.Language == "en") SetLanguage(AppLanguage.English);

        // Значення з файлу може бути зіпсоване — тримаємо їх у межах повзунків.
        LineWidth = Math.Clamp(settings.LineWidth, 10, 90);
        Kelvin = Math.Clamp(settings.Kelvin, 2000, 6500);
        Intensity = Math.Clamp(settings.Intensity, 0, 100);
        IsAuto = settings.IsAuto;
        IsManualOn = settings.IsManualOn;
        RefreshScreens();

        // Далі вибір живе у самому списку: новий монітор має бути ввімкнений,
        // а не вимкнений через старий файл.
        _savedScreens = null;
    }

    /// <summary>Список моніторів; увімкнені показують рамку кожен у своїй роздільності.</summary>
    public ObservableCollection<ScreenOption> Screens { get; } = new();

    public IReadOnlyCollection<string> EnabledScreens =>
        Screens.Where(screen => screen.IsOn).Select(screen => screen.DeviceName).ToArray();

    /// <summary>Чи є хоч один екран, на якому малювати рамку зараз.</summary>
    public bool LightsEnabled => Screens.Count == 0 || Screens.Any(screen => screen.IsOn);

    /// <summary>Підказка під списком: показуємо, коли основний перемикач заблокований.</summary>
    public bool HasLockedScreen => Screens.Any(screen => screen.IsLocked);

    /// <summary>Масштаб прев'ю: ширина прев'ю поділена на ширину реального екрана.</summary>
    public double PreviewScale
    {
        get => _previewScale;
        set
        {
            if (!Set(ref _previewScale, value)) return;
            OnPropertyChanged(nameof(PreviewScaleText));
        }
    }

    public string PreviewScaleText =>
        _previewScale > 0.001 ? $"1 : {Math.Round(1 / _previewScale):0}" : string.Empty;

    /// <summary>
    /// Градієнт треку температури. Теплі стопи — точково ті самі кольори, що їх дає
    /// <see cref="KelvinColor"/> для рамки; верхівку діапазону підмішуємо до холодного
    /// блакитного, бо 6500 K за формулою майже біле і «холодний» край не читався б.
    /// </summary>
    public Brush KelvinScaleBrush { get; } = BuildKelvinScale();

    /// <summary>Перебудовує список моніторів, зберігаючи вибір за назвою пристрою.</summary>
    public void RefreshScreens()
    {
        var previous = Screens.ToDictionary(screen => screen.DeviceName, screen => screen.IsOn);
        Screens.Clear();

        var all = WinForms.Screen.AllScreens;
        for (var i = 0; i < all.Length; i++)
        {
            var screen = all[i];
            var label = Ui.Format("MonitorLabel", i + 1, screen.Bounds.Width, screen.Bounds.Height)
                        + (screen.Primary ? Ui["MonitorPrimarySuffix"] : string.Empty);

            // Пріоритет: поточний вибір → збережений вибір → усе увімкнено.
            var isOn = previous.TryGetValue(screen.DeviceName, out var wasOn)
                ? wasOn
                : _savedScreens is null || _savedScreens.Count == 0 || _savedScreens.Contains(screen.DeviceName);

            var option = new ScreenOption(screen.DeviceName, label) { IsOn = isOn };
            option.PropertyChanged += OnScreenChanged;
            Screens.Add(option);
        }

        UpdateScreenLocks();
        OnPropertyChanged(nameof(Screens));
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScreenOption.IsOn)) UpdateScreenLocks();
        OnPropertyChanged(nameof(Screens));
    }

    /// <summary>
    /// Останній увімкнений екран вимкнути не можна — рамці ніде буде малюватися.
    /// Блокуємо саме той перемикач, який зараз єдиний увімкнений; вимкнений
    /// перемикач лишається доступним, щоб екран можна було повернути.
    /// </summary>
    private void UpdateScreenLocks()
    {
        var onCount = Screens.Count(screen => screen.IsOn);
        foreach (var screen in Screens)
        {
            screen.IsLocked = screen.IsOn && onCount == 1;
        }

        OnPropertyChanged(nameof(LightsEnabled));
        OnPropertyChanged(nameof(HasLockedScreen));
        OnPropertyChanged(nameof(StatusText));
    }

    private void SetLanguage(AppLanguage language)
    {
        if (Ui.Language == language) return;

        Ui.Language = language;
        OnPropertyChanged(nameof(IsUkrainian));
        OnPropertyChanged(nameof(IsEnglish));
    }

    private static Brush BuildKelvinScale()
    {
        const int min = 2000;
        const int max = 6500;
        var cool = Color.FromRgb(0xCF, 0xE0, 0xFF);

        (int Kelvin, double Cool)[] stops =
        {
            (2000, 0),
            (3000, 0),
            (4300, 0),
            (5400, 0.35),
            (6500, 0.6),
        };

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };

        foreach (var (kelvin, coolMix) in stops)
        {
            var warm = KelvinColor.FromKelvin(kelvin);
            var color = Color.FromRgb(
                Blend(warm.R, cool.R, coolMix),
                Blend(warm.G, cool.G, coolMix),
                Blend(warm.B, cool.B, coolMix));

            brush.GradientStops.Add(new GradientStop(color, (double)(kelvin - min) / (max - min)));
        }

        brush.Freeze();
        return brush;
    }

    private static byte Blend(byte from, byte to, double amount) =>
        (byte)Math.Round(from + (to - from) * amount);

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static SolidColorBrush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
