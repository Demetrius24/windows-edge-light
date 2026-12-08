using Microsoft.Win32;

namespace EdgeLight.Core.Camera;

/// <summary>
/// Читає HKCU\...\CapabilityAccessManager\ConsentStore\webcam.
/// Верхній рівень — Packaged (package family name), гілка NonPackaged — шляхи .exe
/// із '#' замість '\'. Камеру НЕ відкриває: тільки реєстр.
/// </summary>
public sealed class RegistryCameraUsageSource : ICameraUsageSource
{
    public const string WebcamKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";

    private readonly TimeProvider _time;

    public RegistryCameraUsageSource(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public CameraUsageSnapshot Read()
    {
        var now = _time.GetUtcNow();
        var entries = new List<CameraUsageEntry>();

        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(WebcamKeyPath);
            if (root is null) return CameraUsageSnapshot.Empty(now);

            ReadChildren(root, packaged: true, entries);

            using var nonPackaged = root.OpenSubKey("NonPackaged");
            if (nonPackaged is not null) ReadChildren(nonPackaged, packaged: false, entries);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Частковий доступ (політики, інший профіль) — не валимо процес.
            Console.Error.WriteLine($"[warn] registry read failed: {ex.GetType().Name}: {ex.Message}");
        }

        return new CameraUsageSnapshot(now, entries);
    }

    private static void ReadChildren(RegistryKey parent, bool packaged, List<CameraUsageEntry> entries)
    {
        foreach (var name in parent.GetSubKeyNames())
        {
            if (packaged && name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase)) continue;

            using var key = parent.OpenSubKey(name);
            if (key is null) continue;

            var start = ReadFileTime(key, "LastUsedTimeStart");
            var stop = ReadFileTime(key, "LastUsedTimeStop");

            var active = IsActive(start, stop);

            var appId = packaged ? name : name.Replace('#', '\\');

            entries.Add(new CameraUsageEntry(
                KeyName: name,
                AppId: appId,
                IsPackaged: packaged,
                IsActive: active,
                LastUsedStart: start,
                LastUsedStop: stop,
                DisplayName: AppCatalog.Describe(appId, packaged)));
        }
    }

    /// <summary>
    /// Активна, коли доступ почався і ще не завершився. Stop == 0 (немає значення)
    /// теж означає «триває»; Stop &lt; Start трапляється після перезапуску застосунку.
    /// </summary>
    public static bool IsActive(DateTimeOffset? start, DateTimeOffset? stop) =>
        start.HasValue && (stop is null || stop.Value < start.Value);

    private static DateTimeOffset? ReadFileTime(RegistryKey key, string valueName)
    {
        var raw = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw is null) return null;

        long fileTime = raw switch
        {
            long l => l,
            int i => i,
            byte[] bytes when bytes.Length == 8 => BitConverter.ToInt64(bytes, 0),
            _ => 0,
        };

        if (fileTime <= 0) return null;

        try
        {
            return new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime), TimeSpan.Zero);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
