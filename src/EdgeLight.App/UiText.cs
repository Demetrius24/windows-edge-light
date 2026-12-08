using System.ComponentModel;
using System.Globalization;

namespace EdgeLight.App;

public enum AppLanguage
{
    Ukrainian,
    English,
}

/// <summary>
/// Мінімальна локалізація: словники на дві мови й індексатор для біндингів
/// (<c>{Binding Ui[Width]}</c>). Зміна мови смикає <c>Item[]</c>, і WPF сам
/// перечитує всі прив'язки.
/// </summary>
public sealed class UiText : INotifyPropertyChanged
{
    private static readonly Dictionary<string, (string Uk, string En)> Strings = new()
    {
        ["Title"] = ("Світло для дзвінків", "Light for calls"),
        ["Subtitle"] = (
            "Рамка навколо екрана, поки камера в роботі. Нічого не блокує і не забирає кліки.",
            "A frame around the screen while your camera is on. It never blocks or steals clicks."),

        ["ModeAuto"] = ("Автоматично", "Automatic"),
        ["ModeAutoSub"] = ("Коли камера в роботі", "While the camera is on"),
        ["ModeManual"] = ("Вручну", "Manual"),
        ["ModeManualSub"] = ("Тільки за кнопкою", "Only when you press the button"),

        ["Width"] = ("Ширина рамки", "Frame width"),
        ["Temperature"] = ("Температура", "Temperature"),
        ["Intensity"] = ("Інтенсивність", "Intensity"),

        ["Screens"] = ("Екрани", "Screens"),
        ["ScreenLockTooltip"] = (
            "Останній увімкнений екран вимкнути не можна",
            "The last enabled screen can't be turned off"),
        ["ScreensLockHint"] = (
            "Останній увімкнений екран вимкнути не можна — рамка має де малюватися.",
            "The last enabled screen can't be turned off — the frame needs somewhere to draw."),
        ["PreviewTooltip"] = (
            "Прев'ю в масштабі реального екрана",
            "Preview at the real screen scale"),

        ["MonitorLabel"] = ("Монітор {0} · {1}×{2}", "Monitor {0} · {1}×{2}"),
        ["MonitorPrimarySuffix"] = (" · основний", " · primary"),

        ["StatusWaiting"] = ("Очікую камеру", "Waiting for camera"),
        ["StatusInCall"] = ("Камера в роботі — рамка увімкнена", "Camera is on — frame is shown"),
        ["StatusInCallApp"] = ("{0} — рамка увімкнена", "{0} — frame is shown"),
        ["StatusNoScreens"] = ("Не вибрано жодного екрана", "No screen selected"),

        ["ToggleOn"] = ("Увімкнути зараз", "Turn on now"),
        ["ToggleOff"] = ("Вимкнути зараз", "Turn off now"),

        ["TrayOpen"] = ("Відкрити панель", "Open panel"),
        ["TrayExit"] = ("Вихід", "Exit"),
    };

    private AppLanguage _language = DetectDefault();

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            _language = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }
    }

    public string this[string key] =>
        Strings.TryGetValue(key, out var pair)
            ? (_language == AppLanguage.Ukrainian ? pair.Uk : pair.En)
            : key;

    public string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, this[key], args);

    /// <summary>Мова системи: українська — українською, решта — англійською.</summary>
    private static AppLanguage DetectDefault() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
            .Equals("uk", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Ukrainian
            : AppLanguage.English;
}
