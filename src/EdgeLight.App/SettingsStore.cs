using System.IO;
using System.Text.Json;

namespace EdgeLight.App;

/// <summary>
/// Те, що програма запам'ятовує між запусками. Жодної кнопки «Зберегти» немає:
/// зміна будь-якого перемикача чи повзунка сама пише файл.
/// </summary>
public sealed class AppSettings
{
    public double LineWidth { get; set; } = 10;

    public int Kelvin { get; set; } = 4300;

    public double Intensity { get; set; } = 65;

    public bool IsAuto { get; set; } = true;

    public bool IsManualOn { get; set; }

    /// <summary>"uk", "en" або порожньо — тоді мова системи.</summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>Назви пристроїв увімкнених екранів; порожньо — усі екрани.</summary>
    public List<string> Screens { get; set; } = new();
}

/// <summary>Читання й запис <see cref="AppSettings"/> у %LOCALAPPDATA%\EdgeLight\settings.json.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(AppLog.DirectoryPath, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();

            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
            return settings ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            AppLog.Write("налаштування: файл не прочитано, беру типові", ex);
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        var temp = FilePath + ".tmp";

        try
        {
            Directory.CreateDirectory(AppLog.DirectoryPath);
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));

            // Пишемо через тимчасовий файл: обірваний запис не лишить битий JSON.
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("налаштування: не збережено", ex);

            try
            {
                File.Delete(temp);
            }
            catch (IOException)
            {
                // Не критично: тимчасовий файл прибере наступний запис.
            }
        }
    }
}
