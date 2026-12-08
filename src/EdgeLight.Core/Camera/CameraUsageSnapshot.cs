namespace EdgeLight.Core.Camera;

/// <summary>Знімок усіх записів ConsentStore на момент читання.</summary>
public sealed record CameraUsageSnapshot(DateTimeOffset ReadAt, IReadOnlyList<CameraUsageEntry> Entries)
{
    public static CameraUsageSnapshot Empty(DateTimeOffset at) => new(at, Array.Empty<CameraUsageEntry>());

    public bool HasActive => Entries.Any(e => e.IsActive);

    public IReadOnlyList<CameraUsageEntry> Active =>
        Entries.Where(e => e.IsActive).ToArray();
}
