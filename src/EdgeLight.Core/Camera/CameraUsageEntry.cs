namespace EdgeLight.Core.Camera;

/// <summary>
/// Один запис із ConsentStore\webcam: застосунок (Packaged або NonPackaged)
/// і його останні мітки старту/зупинки доступу до камери.
/// </summary>
public sealed record CameraUsageEntry(
    string KeyName,
    string AppId,
    bool IsPackaged,
    bool IsActive,
    DateTimeOffset? LastUsedStart,
    DateTimeOffset? LastUsedStop,
    string DisplayName);
