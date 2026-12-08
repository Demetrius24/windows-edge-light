using System.Runtime.InteropServices;

namespace EdgeLight.Core.Camera;

/// <summary>
/// Друге джерело сигналу: хто зараз тримає активну сесію запису на default-мікрофоні (WASAPI).
/// Потрібне, бо на Windows 11 26H2 ConsentStore перестав писати usage-мітки
/// (перевірено: навіть застосунок «Камера» не оновлює свої таймстемпи).
/// Камеру не відкриває і нічого не слухає — лише читає список сесій.
/// </summary>
public sealed class AudioSessionUsageSource : ICameraUsageSource
{
    private static readonly Guid IidAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private const int ClsCtxAll = 0x17;
    private const int EDataFlowRender = 0;
    private const int EDataFlowCapture = 1;
    private const int ERoleConsole = 0;
    private const int ERoleCommunications = 2;
    private const int AudioSessionStateActive = 1;
    private const int AudioSessionStateInactive = 0;

    private readonly TimeProvider _time;

    public AudioSessionUsageSource(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public CameraUsageSnapshot Read()
    {
        var now = _time.GetUtcNow();
        var entries = new List<CameraUsageEntry>();

        ForEachSession(EDataFlowCapture, ERoleCommunications, (pid, state, _) =>
        {
            if (state != AudioSessionStateActive || pid == 0 || pid == (uint)Environment.ProcessId) return;

            var (exePath, name) = DescribeProcess(pid);
            // Та сама назва, що й у реєстровому джерелі: Zoom / Teams (new, MSIX) / тощо.
            var friendly = AppCatalog.Describe(exePath, packaged: false);
            if (friendly.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) friendly = friendly[..^4];
            if (friendly.Length > 0) friendly = char.ToUpperInvariant(friendly[0]) + friendly[1..];

            entries.Add(new CameraUsageEntry(
                KeyName: $"audio:{pid}",
                AppId: exePath,
                IsPackaged: false,
                IsActive: true,
                LastUsedStart: null,
                LastUsedStop: null,
                DisplayName: $"{friendly} (mic)"));
        });

        return new CameraUsageSnapshot(now, entries);
    }

    /// <summary>Діагностика: усі сесії на default-пристроях (render + capture).</summary>
    public IReadOnlyList<string> Dump()
    {
        var lines = new List<string>();

        void Print(string flow) => ForEachSession(flow == "capture" ? EDataFlowCapture : EDataFlowRender, ERoleConsole,
            (pid, state, display) =>
            {
                var stateName = state switch
                {
                    AudioSessionStateActive => "active",
                    AudioSessionStateInactive => "inactive",
                    _ => "expired",
                };
                var (_, name) = pid == 0 ? ("", "system") : DescribeProcess(pid);
                lines.Add($"{flow,-8} {stateName,-9} pid={pid,-7} {name,-22} {display}");
            });

        Print("render");
        Print("capture");
        return lines;
    }

    private void ForEachSession(int dataFlow, int role, Action<uint, int, string?> visit)
    {
        IMMDeviceEnumerator? deviceEnumerator = null;
        IMMDevice? device = null;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;

        try
        {
            deviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (deviceEnumerator.GetDefaultAudioEndpoint(dataFlow, role, out device) != 0 || device is null)
                return;

            var iid = IidAudioSessionManager2;
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var raw) != 0 || raw is null)
                return;

            manager = (IAudioSessionManager2)raw;
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions is null)
                return;
            if (sessions.GetCount(out var count) != 0)
                return;

            for (var i = 0; i < count; i++)
            {
                IAudioSessionControl? control = null;
                try
                {
                    if (sessions.GetSession(i, out control) != 0 || control is null) continue;

                    var control2 = (IAudioSessionControl2)control;
                    if (control2.GetState(out var state) != 0) continue;
                    if (control2.GetProcessId(out var pid) != 0) continue;

                    string? display = null;
                    try
                    {
                        if (control2.GetDisplayName(out var dn) == 0 && !string.IsNullOrWhiteSpace(dn)) display = dn;
                    }
                    catch (COMException) { }

                    visit(pid, state, display);
                }
                finally
                {
                    if (control is not null) Marshal.ReleaseComObject(control);
                }
            }
        }
        catch (COMException)
        {
            // Немає мікрофона / пристрій зайнятий ексклюзивно — порожній результат.
        }
        finally
        {
            if (sessions is not null) Marshal.ReleaseComObject(sessions);
            if (manager is not null) Marshal.ReleaseComObject(manager);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (deviceEnumerator is not null) Marshal.ReleaseComObject(deviceEnumerator);
        }
    }

    private static (string ExePath, string Name) DescribeProcess(uint pid) =>
        AppCatalog.DescribeProcess(pid);
}

// ---------- WASAPI COM interop (мінімум, потрібний для переліку сесій) ----------

[ComImport]
[Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorComObject
{
}

[ComImport]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    int RegisterEndpointNotificationCallback(IntPtr client);
    int UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    int Activate(ref Guid iid, int dwClsCtx, IntPtr activationParams,
        [MarshalAs(UnmanagedType.IUnknown)] out object? ppInterface);
    int OpenPropertyStore(int stgmAccess, out IntPtr properties);
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetState(out int state);
}

[ComImport]
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    // IAudioSessionManager
    int GetAudioSessionControl(IntPtr audioSessionGuid, int streamFlags, out IAudioSessionControl sessionControl);
    int GetSimpleAudioVolume(IntPtr audioSessionGuid, int streamFlags, out IntPtr audioVolume);
    // IAudioSessionManager2
    int GetSessionEnumerator(out IAudioSessionEnumerator? sessionEnum);
    int RegisterSessionNotification(IntPtr sessionNotification);
    int UnregisterSessionNotification(IntPtr sessionNotification);
    int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);
    int UnregisterDuckNotification(IntPtr duckNotification);
}

[ComImport]
[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    int GetCount(out int sessionCount);
    int GetSession(int sessionIndex, out IAudioSessionControl? session);
}

[ComImport]
[Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl
{
    int GetState(out int state);
    int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eventContext);
    int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr eventContext);
    int GetGroupingParam(out Guid groupingParam);
    int SetGroupingParam(ref Guid groupingParam, IntPtr eventContext);
    int RegisterAudioSessionNotification(IntPtr newNotifications);
    int UnregisterAudioSessionNotification(IntPtr newNotifications);
}

[ComImport]
[Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    // IAudioSessionControl
    int GetState(out int state);
    int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eventContext);
    int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr eventContext);
    int GetGroupingParam(out Guid groupingParam);
    int SetGroupingParam(ref Guid groupingParam, IntPtr eventContext);
    int RegisterAudioSessionNotification(IntPtr newNotifications);
    int UnregisterAudioSessionNotification(IntPtr newNotifications);
    // IAudioSessionControl2
    int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionIdentifier);
    int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionInstanceIdentifier);
    int GetProcessId(out uint processId);
    int IsSystemSoundsSession();
    int SetDuckingPreference(bool optOut);
}
