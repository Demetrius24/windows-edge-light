using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace EdgeLight.Core.Camera;

/// <summary>
/// Камера суто за Media Foundation Sensor Activity Monitor: система сама повідомляє,
/// який процес зараз тримає камеру і чи він реально стрімить (<c>GetStreamingState</c>).
/// Мікрофон тут не задіяний взагалі: дзвінок із вимкненою камерою події не дає.
/// Камеру не відкриває і нічого не захоплює — лише слухає звіти.
/// </summary>
public sealed class SensorActivityCameraUsageSource : ICameraUsageSource, IDisposable
{
    private const int MfVersion = 0x00020070; // MF_VERSION: SDK 2, API 0x70
    private const int MfStartupNoSocket = 1;

    private readonly TimeProvider _time;
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly ManualResetEventSlim _firstReport = new(false);
    private readonly object _gate = new();

    private CameraUsageEntry[] _entries = Array.Empty<CameraUsageEntry>();
    private Thread? _thread;

    public SensorActivityCameraUsageSource(TimeProvider? time = null) =>
        _time = time ?? TimeProvider.System;

    /// <summary>Остання помилка запуску монітора (для діагностики); null — монітор працює.</summary>
    public string? LastError { get; private set; }

    public CameraUsageSnapshot Read()
    {
        EnsureStarted();

        var entries = Volatile.Read(ref _entries);
        return new CameraUsageSnapshot(_time.GetUtcNow(), entries);
    }

    /// <summary>Чекає перший звіт від системи (для діагностичного знімка).</summary>
    public bool WaitForReport(TimeSpan timeout)
    {
        EnsureStarted();
        return _firstReport.Wait(timeout);
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    private void EnsureStarted()
    {
        lock (_gate)
        {
            if (_thread is not null) return;

            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "edge-light-camera-monitor",
            };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    private void Run()
    {
        IMFSensorActivityMonitor? monitor = null;
        var sink = new ReportSink(this);
        var callback = IntPtr.Zero;
        var mfStarted = false;

        try
        {
            var hr = MFStartup(MfVersion, MfStartupNoSocket);
            if (hr != 0)
            {
                LastError = $"MFStartup 0x{hr:X8}";
                return;
            }

            mfStarted = true;

            callback = Marshal.GetComInterfaceForObject(sink, typeof(IMfSensorActivitiesReportCallback));
            hr = MFCreateSensorActivityMonitor(callback, out monitor);
            if (hr != 0 || monitor is null)
            {
                LastError = $"MFCreateSensorActivityMonitor 0x{hr:X8}";
                return;
            }

            hr = monitor.Start();
            if (hr != 0)
            {
                LastError = $"IMFSensorActivityMonitor.Start 0x{hr:X8}";
                return;
            }

            _stop.Wait();

            try
            {
                monitor.Stop();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Debug.WriteLine($"[edge-light] monitor.Stop failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastError = $"{ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            if (monitor is not null) Marshal.ReleaseComObject(monitor);
            if (callback != IntPtr.Zero) Marshal.Release(callback);
            GC.KeepAlive(sink);
            if (mfStarted) MFShutdown();
        }
    }

    /// <summary>Розбирає один звіт: усі процеси камер із їхнім станом стрімінгу.</summary>
    private void OnReport(IMFSensorActivitiesReport report)
    {
        _firstReport.Set();

        var entries = new List<CameraUsageEntry>();

        try
        {
            if (report.GetCount(out var reportCount) != 0) return;

            for (uint i = 0; i < reportCount; i++)
            {
                IMFSensorActivityReport? device = null;
                try
                {
                    if (report.GetActivityReport(i, out device) != 0 || device is null) continue;
                    if (device.GetProcessCount(out var processCount) != 0) continue;

                    for (uint p = 0; p < processCount; p++)
                    {
                        IMFSensorProcessActivity? activity = null;
                        try
                        {
                            if (device.GetProcessActivity(p, out activity) != 0 || activity is null) continue;
                            if (activity.GetProcessId(out var pid) != 0) continue;
                            if (activity.GetStreamingState(out var streaming) != 0) continue;

                            var (appId, name) = AppCatalog.DescribeProcess(pid);
                            entries.Add(new CameraUsageEntry(
                                KeyName: $"mf:{pid}",
                                AppId: appId,
                                IsPackaged: false,
                                IsActive: streaming != 0,
                                LastUsedStart: null,
                                LastUsedStop: null,
                                DisplayName: name));
                        }
                        finally
                        {
                            if (activity is not null) Marshal.ReleaseComObject(activity);
                        }
                    }
                }
                finally
                {
                    if (device is not null) Marshal.ReleaseComObject(device);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Debug.WriteLine($"[edge-light] report parse failed: {ex.GetType().Name}: {ex.Message}");
        }

        // Один процес може з'явитися для кількох камер — лишаємо по одному запису на PID.
        var distinct = entries
            .GroupBy(entry => entry.KeyName)
            .Select(group => group.Any(entry => entry.IsActive)
                ? group.First(entry => entry.IsActive)
                : group.First())
            .ToArray();

        Volatile.Write(ref _entries, distinct);
    }

    /// <summary>COM-об'єкт, який система викликає зі звітами (CCW у бік native).</summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    public sealed class ReportSink : IMfSensorActivitiesReportCallback
    {
        private readonly SensorActivityCameraUsageSource _owner;

        public ReportSink(SensorActivityCameraUsageSource owner) => _owner = owner;

        /// <summary>
        /// ПОКАЖЧИК, а не RCW: так підпис збігається з native-віртуальною таблицею
        /// (IMFSensorActivitiesReport*), і COM-обгортка .NET не намагається володіти ним.
        /// </summary>
        public int OnActivitiesReport(IntPtr sensorActivitiesReport)
        {
            if (sensorActivitiesReport == IntPtr.Zero) return 0;

            try
            {
                var report = (IMFSensorActivitiesReport)Marshal.GetObjectForIUnknown(sensorActivitiesReport);
                try
                {
                    _owner.OnReport(report);
                }
                finally
                {
                    Marshal.ReleaseComObject(report);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Debug.WriteLine($"[edge-light] OnActivitiesReport failed: {ex.GetType().Name}: {ex.Message}");
            }

            return 0; // S_OK
        }
    }

    // ---------- Media Foundation interop (мінімум для звітів про активність) ----------

    /// <summary>Інтерфейс зворотного виклику; GUID мусить збігатися з IID_IMFSensorActivitiesReportCallback.</summary>
    [ComVisible(true)]
    [Guid("DE5072EE-DBE3-46DC-8A87-B6F631194751")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMfSensorActivitiesReportCallback
    {
        [PreserveSig]
        int OnActivitiesReport(IntPtr sensorActivitiesReport);
    }

    [ComImport]
    [Guid("D0CEF145-B3F4-4340-A2E5-7A5080CA05CB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivityMonitor
    {
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
    }

    [ComImport]
    [Guid("683F7A5E-4A19-43CD-B1A9-DBF4AB3F7777")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivitiesReport
    {
        [PreserveSig] int GetCount(out uint count);

        [PreserveSig]
        int GetActivityReport(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFSensorActivityReport? report);

        [PreserveSig]
        int GetActivityReportByDeviceName(
            [MarshalAs(UnmanagedType.LPWStr)] string symbolicName,
            [MarshalAs(UnmanagedType.Interface)] out IMFSensorActivityReport? report);
    }

    [ComImport]
    [Guid("3E8C4BE1-A8C2-4528-90DE-2851BDE5FEAD")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorActivityReport
    {
        [PreserveSig]
        int GetFriendlyName([MarshalAs(UnmanagedType.LPWStr)] StringBuilder friendlyName, uint capacity, out uint written);

        [PreserveSig]
        int GetSymbolicLink([MarshalAs(UnmanagedType.LPWStr)] StringBuilder symbolicLink, uint capacity, out uint written);

        [PreserveSig] int GetProcessCount(out uint count);

        [PreserveSig]
        int GetProcessActivity(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFSensorProcessActivity? activity);
    }

    [ComImport]
    [Guid("39DC7F4A-B141-4719-813C-A7F46162A2B8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSensorProcessActivity
    {
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int GetStreamingState(out int streaming);
        [PreserveSig] int GetStreamingMode(out int mode);
        [PreserveSig] int GetReportTime(out FileTime reportTime);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(int version, int flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfsensorgroup.dll", ExactSpelling = true)]
    private static extern int MFCreateSensorActivityMonitor(
        IntPtr callback,
        out IMFSensorActivityMonitor? monitor);
}
