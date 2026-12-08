using EdgeLight.Core.Camera;

namespace EdgeLight.CameraSpike.Tests;

/// <summary>
/// Мінімальний раннер без зовнішніх пакетів: rc=0 коли всі кейси пройшли.
/// Кожен кейс — сценарій дебаунсу на синтетичних знімках, без камери й без реєстру.
/// </summary>
internal static class Program
{
    private static int _failed;

    public static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("блип коротший за start debounce не дає START", BlipIsIgnored),
            ("стабільний старт дає рівно один START через 300 мс", StartEmittedOnceAfterDebounce),
            ("короткий стоп не дає STOP і не смикає стан", ShortStopIsSuppressed),
            ("стабільний стоп дає STOP із застосунком у події", StopEmittedAfterDebounce),
            ("два застосунки в одному START", TwoAppsInOneStart),
            ("stop < start вважається активною", StopBeforeStartIsActive),
            ("start=0 ніколи не активна", ZeroStartIsInactive),
            ("порожній знімок нічого не ламає", EmptySnapshotIsInactive),
        };

        foreach (var (name, run) in tests)
        {
            try
            {
                run();
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"[FAIL] {name}\n       {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"OK: {tests.Length} кейсів пройдено"
            : $"ПРОВАЛЕНО: {_failed} з {tests.Length}");

        return _failed == 0 ? 0 : 1;
    }

    // ---------- кейси ----------

    private static void BlipIsIgnored()
    {
        var rig = new Rig().Set("C:\\x\\Zoom.exe");
        rig.Run(200);                       // 200 мс < 300
        rig.Set();
        rig.Run(500);

        Expect(rig.Events.Count == 0, $"подій має бути 0, було {rig.Events.Count}");
        Expect(!rig.Active, "стан має лишитися вимкненим");
    }

    private static void StartEmittedOnceAfterDebounce()
    {
        var rig = new Rig().Set("C:\\x\\Zoom.exe");
        rig.Run(200);
        Expect(rig.Events.Count == 0, "до 300 мс події бути не має");

        rig.Run(300);                       // перший знімок на 100 мс, подія на ~400 мс
        Expect(rig.Events.Count == 1, $"очікувався 1 START, було {rig.Events.Count}");
        Expect(rig.Events[0].IsActive, "перша подія має бути START");
        Expect(rig.Active, "стан має стати увімкненим");

        rig.Run(1000);
        Expect(rig.Events.Count == 1, "повторних START бути не має");
    }

    private static void ShortStopIsSuppressed()
    {
        var rig = new Rig().Set("C:\\x\\Zoom.exe");
        rig.Run(500);
        Expect(rig.Events.Count == 1, "START мав відбутися");

        rig.Set();
        rig.Run(500);                       // 500 мс < 800
        Expect(rig.Events.Count == 1, "короткий стоп не має давати STOP");

        rig.Set("C:\\x\\Zoom.exe");
        rig.Run(100);
        Expect(rig.Events.Count == 1, "повернення камери не має давати другу подію");
        Expect(rig.Active, "стан має лишитися увімкненим");
    }

    private static void StopEmittedAfterDebounce()
    {
        var rig = new Rig().Set("C:\\x\\Zoom.exe");
        rig.Run(500);

        rig.Set();
        rig.Run(700);
        Expect(rig.Events.Count == 1, "800 мс ще не минуло");

        rig.Run(400);                       // разом понад 800 мс
        Expect(rig.Events.Count == 2, $"очікувався STOP, подій {rig.Events.Count}");
        Expect(!rig.Events[1].IsActive, "друга подія має бути STOP");
        Expect(rig.Events[1].Apps.Any(a => a.DisplayName == "Zoom"), "у STOP має бути Zoom");
        Expect(!rig.Active, "стан має стати вимкненим");
    }

    private static void TwoAppsInOneStart()
    {
        var rig = new Rig().Set("C:\\x\\Zoom.exe", "C:\\x\\chrome.exe");
        rig.Run(500);

        Expect(rig.Events.Count == 1, "має бути один START");
        var names = rig.Events[0].Apps.Select(a => a.DisplayName).Distinct().OrderBy(x => x).ToArray();
        Expect(names.Length == 2, $"очікував 2 застосунки, було {names.Length}");
        Expect(names.Contains("Zoom") && names.Contains("Chrome / Meet"), string.Join(",", names));
    }

    private static void StopBeforeStartIsActive()
    {
        var start = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var stop = start.AddSeconds(-5);
        Expect(RegistryCameraUsageSource.IsActive(start, stop), "stop < start -> активна");
    }

    private static void ZeroStartIsInactive()
    {
        Expect(!RegistryCameraUsageSource.IsActive(null, null), "без start -> неактивна");
        var stop = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        Expect(!RegistryCameraUsageSource.IsActive(null, stop), "start=0 -> неактивна");
    }

    private static void EmptySnapshotIsInactive()
    {
        var rig = new Rig();
        rig.Run(1000);
        Expect(rig.Events.Count == 0, "порожній знімок не має давати подій");
        Expect(!rig.Active, "стан вимкнений");
    }

    private static void Expect(bool condition, string message)
    {
        if (condition) return;
        throw new InvalidOperationException(message);
    }
}

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan delta) => _now += delta;
}

internal sealed class Rig
{
    private readonly CameraActivityMonitor _monitor;

    public ManualClock Clock { get; } = new();
    public Spikes.MutableCameraUsageSource Source { get; } = new();
    public List<CameraActivityEvent> Events { get; } = new();

    public Rig(CameraMonitorOptions? options = null)
    {
        _monitor = new CameraActivityMonitor(
            Source,
            Clock,
            options ?? new CameraMonitorOptions
            {
                StartDebounce = TimeSpan.FromMilliseconds(300),
                StopDebounce = TimeSpan.FromMilliseconds(800),
            },
            Events.Add);
    }

    public bool Active => _monitor.IsActive;

    public Rig Set(params string[] apps)
    {
        Source.SetActive(apps);
        return this;
    }

    /// <summary>Проходить інтервал, роблячи тик кожні 100 мс — як реальний poll.</summary>
    public Rig Run(int milliseconds)
    {
        for (var elapsed = 0; elapsed < milliseconds; elapsed += 100)
        {
            Clock.Advance(TimeSpan.FromMilliseconds(100));
            _monitor.Tick();
        }

        return this;
    }
}
