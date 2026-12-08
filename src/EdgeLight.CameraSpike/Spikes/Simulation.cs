using EdgeLight.Core.Camera;

namespace EdgeLight.CameraSpike.Spikes;

/// <summary>
/// Демонстраційний прогін: таймлайн типового дзвінка через той самий монітор,
/// що й реальний. Нічого не читає з реєстру — у логу позначено [SIM].
/// </summary>
public static class Simulation
{
    private static readonly DateTimeOffset Epoch = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = Epoch;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    public static void Run(int pollMs = 100)
    {
        var clock = new ManualClock();
        var source = new MutableCameraUsageSource();
        var events = 0;

        var monitor = new CameraActivityMonitor(
            source,
            clock,
            new CameraMonitorOptions
            {
                StartDebounce = TimeSpan.FromMilliseconds(300),
                StopDebounce = TimeSpan.FromMilliseconds(800),
            },
            e =>
            {
                events++;
                var apps = string.Join(" + ", e.Apps.Select(a => a.DisplayName).Distinct());
                Console.WriteLine($"[SIM] {e.At:HH:mm:ss.fff} {(e.IsActive ? "START" : "STOP ")} {apps} " +
                                  $"(debounce {e.Debounce.TotalMilliseconds:0} ms)");
            });

        Console.WriteLine("[SIM] синтетичний таймлайн, poll 100 ms, start 300 ms, stop 800 ms — НЕ реальний дзвінок");
        Console.WriteLine();

        void Step(double seconds, params string[] active)
        {
            var target = Epoch + TimeSpan.FromSeconds(seconds);
            while (clock.GetUtcNow() < target)
            {
                clock.Advance(TimeSpan.FromMilliseconds(pollMs));
                monitor.Tick();
            }

            source.SetActive(active);
            monitor.Tick();
        }

        Step(0.0);
        Step(0.5, @"C:\Users\me\AppData\Roaming\Zoom\bin\Zoom.exe");
        Step(1.6);                                     // 500 мс без камери — менше stop debounce
        Step(2.0, @"C:\Users\me\AppData\Roaming\Zoom\bin\Zoom.exe");
        Step(3.0, @"C:\Users\me\AppData\Roaming\Zoom\bin\Zoom.exe",
                   @"C:\Program Files\Google\Chrome\Application\chrome.exe");
        Step(4.2);                                     // Zoom вийшов
        Step(5.4, "MSTeams_8wekyb3d8bbwe");
        Step(8.0);                                     // Teams вийшов
        Step(9.0);                                     // пауза, щоб stop debounce устиг спрацювати

        Console.WriteLine();
        Console.WriteLine($"[SIM] подій: {events} — очікується 4: START Zoom, STOP, START Teams, STOP");
        Console.WriteLine("[SIM] зверніть увагу: Chrome приєднався до вже активної камери (3.0 s) — це не нова подія;");
        Console.WriteLine("[SIM] і провал 1.6–2.0 s не дав STOP, бо він коротший за stop debounce.");
    }
}
