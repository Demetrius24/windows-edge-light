using EdgeLight.Core.Camera;

namespace EdgeLight.CameraSpike.Spikes;

/// <summary>Джерело в пам'яті: дозволяє прогнати логіку без реальних дзвінків.</summary>
public sealed class MutableCameraUsageSource : ICameraUsageSource
{
    private readonly List<CameraUsageEntry> _entries = new();

    public void SetActive(params string[] appIds)
    {
        _entries.Clear();
        var now = DateTimeOffset.UtcNow;
        foreach (var app in appIds)
        {
            _entries.Add(new CameraUsageEntry(
                KeyName: app,
                AppId: app,
                IsPackaged: false,
                IsActive: true,
                LastUsedStart: now,
                LastUsedStop: null,
                DisplayName: AppCatalog.Describe(app, packaged: false)));
        }
    }

    public CameraUsageSnapshot Read() =>
        new(DateTimeOffset.UtcNow, _entries.ToArray());
}
