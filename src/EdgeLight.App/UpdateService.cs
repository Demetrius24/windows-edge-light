using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace EdgeLight.App;

/// <summary>
/// Тихе оновлення: раз на кілька годин перевіряє останній реліз на GitHub,
/// у фоні завантажує новий EdgeLight.exe і підміняє файл при виході.
/// Жодних діалогів, банерів чи написів в інтерфейсі — оновлення не помітне.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private const string LatestReleaseUrl =
        "https://api.github.com/repos/Demetrius24/windows-edge-light/releases/latest";

    private const string AssetName = "EdgeLight.exe";

    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly HttpClient _http;
    private Timer? _timer;

    public UpdateService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("EdgeLight-Updater/1.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

        UpdateDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EdgeLight", "update");
    }

    /// <summary>Тека, де лежить завантажена, але ще не застосована копія.</summary>
    public string UpdateDirectory { get; }

    private string StagedPath => Path.Combine(UpdateDirectory, AssetName);

    private string StagedVersionPath => Path.Combine(UpdateDirectory, "version.txt");

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);

    /// <summary>Запускає фонові перевірки: перша через 20 с, далі раз на 6 годин.</summary>
    public void Start()
    {
        DeleteOldCopy();

        _timer = new Timer(_ => _ = CheckAsync(), null, FirstCheckDelay, CheckInterval);
    }

    /// <summary>Одна перевірка. Повертає короткий опис результату (для діагностики).</summary>
    public async Task<string> CheckAsync()
    {
        try
        {
            using var response = await _http.GetAsync(LatestReleaseUrl).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return $"перевірка: HTTP {(int)response.StatusCode}";

            await using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(body).ConfigureAwait(false);

            var root = json.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (!TryParseVersion(tag, out var latest)) return $"тег не розібрано: {tag}";
            if (latest <= CurrentVersion) return $"актуально: {CurrentVersion} >= {latest}";

            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return "у релізі немає активів";

            string? url = null;
            long expectedSize = 0;
            string? digest = null;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                if (!string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase)) continue;

                url = asset.TryGetProperty("browser_download_url", out var urlProp) ? urlProp.GetString() : null;
                if (asset.TryGetProperty("size", out var sizeProp)) expectedSize = sizeProp.GetInt64();
                if (asset.TryGetProperty("digest", out var digestProp) && digestProp.ValueKind == JsonValueKind.String)
                    digest = digestProp.GetString();
                break;
            }

            if (string.IsNullOrEmpty(url)) return "у релізі немає EdgeLight.exe";

            Directory.CreateDirectory(UpdateDirectory);
            var temp = StagedPath + ".tmp";

            using (var download = await _http.GetAsync(url).ConfigureAwait(false))
            {
                download.EnsureSuccessStatusCode();
                await using var file = File.Create(temp);
                await download.Content.CopyToAsync(file).ConfigureAwait(false);
            }

            var length = new FileInfo(temp).Length;
            if (expectedSize > 0 && length != expectedSize)
            {
                File.Delete(temp);
                return $"розмір не збігається: {length} != {expectedSize}";
            }

            if (!string.IsNullOrEmpty(digest)
                && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(digest[7..], await Sha256Async(temp).ConfigureAwait(false),
                    StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(temp);
                return "sha256 не збігається";
            }

            File.Move(temp, StagedPath, overwrite: true);
            await File.WriteAllTextAsync(StagedVersionPath, latest.ToString()).ConfigureAwait(false);

            return $"завантажено {latest}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return $"помилка: {ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>
    /// Підміняє exe на завантажений. Викликається при виході: файл, що працює,
    /// Windows дозволяє перейменувати, тому копія стає на його місце без перезапуску.
    /// </summary>
    public static bool ApplyStaged(string updateDirectory)
    {
        var staged = Path.Combine(updateDirectory, AssetName);
        var versionPath = Path.Combine(updateDirectory, "version.txt");
        var exe = Environment.ProcessPath;

        if (exe is null || !File.Exists(staged) || !File.Exists(versionPath)) return false;
        if (!Version.TryParse(File.ReadAllText(versionPath).Trim(), out var stagedVersion)) return false;
        if (stagedVersion <= CurrentVersion) return false;

        // З dev-збірки в bin/ нічого не підміняємо: там exe не для користувача.
        if (exe.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)) return false;

        var backup = exe + ".old";

        try
        {
            if (File.Exists(backup)) File.Delete(backup);

            File.Move(exe, backup);
            File.Move(staged, exe);
            File.Delete(versionPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Немає прав на запис або файл зайнятий — лишаємо стару версію, спробуємо пізніше.
            if (!File.Exists(exe) && File.Exists(backup))
            {
                try { File.Move(backup, exe); } catch (IOException) { }
            }

            return false;
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        _http.Dispose();
    }

    /// <summary>Прибирає .old від попереднього оновлення (виконується на старті).</summary>
    private static void DeleteOldCopy()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return;

        try
        {
            var backup = exe + ".old";
            if (File.Exists(backup)) File.Delete(backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Файл ще зайнятий — не критично, видалимо наступного разу.
        }
    }

    private static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0);

        if (string.IsNullOrWhiteSpace(tag)) return false;

        var text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];

        return Version.TryParse(text, out version!);
    }

    private static async Task<string> Sha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }
}
