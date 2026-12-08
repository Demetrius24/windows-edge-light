using System.IO;

namespace EdgeLight.App;

/// <summary>
/// Простий журнал у %LOCALAPPDATA%\EdgeLight\edge-light.log: кілька рядків про
/// старт, камеру, оновлення й помилки. Файл обмежений за розміром, тому не росте
/// без кінця, а попередній лишається як .1.
/// </summary>
public static class AppLog
{
    private const long MaxBytes = 256 * 1024;

    private static readonly object Gate = new();

    /// <summary>Тека програми в профілі користувача: налаштування, журнал, оновлення.</summary>
    public static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "EdgeLight");

    public static string FilePath => Path.Combine(DirectoryPath, "edge-light.log");

    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);

                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > MaxBytes)
                {
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                }

                File.AppendAllText(
                    FilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Журнал не має ламати програму: не записалось — працюємо далі.
            }
        }
    }

    public static void Write(string message, Exception error) =>
        Write($"{message}: {error.GetType().Name}: {error.Message}");
}
