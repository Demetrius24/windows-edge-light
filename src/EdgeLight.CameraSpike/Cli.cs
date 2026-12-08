using System.Diagnostics;
using EdgeLight.Core.Camera;
using EdgeLight.CameraSpike.Logging;
using EdgeLight.CameraSpike.Spikes;

namespace EdgeLight.CameraSpike;

internal static class Cli
{
    public static async Task<int> RunAsync(string[] args)
    {
        var positional = new List<string>();
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                var key = a[2..];
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    flags[key] = args[++i];
                }
                else
                {
                    flags[key] = "true";
                }
            }
            else
            {
                positional.Add(a);
            }
        }

        var command = positional.FirstOrDefault() ?? "watch";
        var sourceMode = flags.TryGetValue("source", out var sm) ? sm : "both";

        int Int(string key, int fallback) =>
            flags.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : fallback;

        switch (command.ToLowerInvariant())
        {
            case "watch":
                return await Watch(
                    pollMs: Int("poll", 300),
                    startDebounceMs: Int("start-debounce", 300),
                    stopDebounceMs: Int("stop-debounce", 800),
                    durationSeconds: Int("duration", 0),
                    verbose: flags.ContainsKey("verbose"),
                    sourceMode: sourceMode);

            case "snapshot":
                Snapshot(sourceMode);
                return 0;

            case "matrix":
                Matrix();
                return 0;

            case "sessions":
                Sessions();
                return 0;

            case "sim":
                Simulation.Run();
                return 0;

            case "help":
            case "-h":
                Help();
                return 0;

            default:
                Console.Error.WriteLine($"Невідома команда: {command}");
                Help();
                return 2;
        }
    }

    private static void Help()
    {
        Console.WriteLine("""
            Edge Light — spike детекції камери (Фаза 0)

              watch     стежити за станом і писати лог старт/стоп
                        --poll 300 --start-debounce 300 --stop-debounce 800
                        --duration 0 (сек, 0 = до Ctrl+C) --verbose
                        --source mf|camera|audio (default mf+camera)
              snapshot  один знімок (--source mf|camera|audio)
              matrix    готовність матриці: Zoom / Teams new / Teams classic / Chrome / Edge
              sessions  діагностика WASAPI: усі сесії на default-пристроях
              sim       синтетичний таймлайн (не реальний дзвінок)

            Логи: ./logs/camera-*.log і *.jsonl
            """);
    }

    private static ICameraUsageSource CreateSource(string mode) => mode.ToLowerInvariant() switch
    {
        "camera" => new RegistryCameraUsageSource(),
        "mf" or "sensor" => new SensorActivityCameraUsageSource(),
        "audio" => new AudioSessionUsageSource(),
        _ => new CompositeCameraUsageSource(new SensorActivityCameraUsageSource(), new RegistryCameraUsageSource()),
    };

    private static async Task<int> Watch(int pollMs, int startDebounceMs, int stopDebounceMs, int durationSeconds, bool verbose, string sourceMode)
    {
        var source = CreateSource(sourceMode);
        var options = new CameraMonitorOptions
        {
            StartDebounce = TimeSpan.FromMilliseconds(startDebounceMs),
            StopDebounce = TimeSpan.FromMilliseconds(stopDebounceMs),
        };

        using var log = new SpikeLog(Path.Combine(Environment.CurrentDirectory, "logs"));
        var starts = 0;
        var stops = 0;

        var monitor = new CameraActivityMonitor(source, TimeProvider.System, options, e =>
        {
            if (e.IsActive) starts++; else stops++;
            log.Event(e);
        });

        log.Info($"watch pid={Environment.ProcessId} poll={pollMs}ms startDebounce={startDebounceMs}ms stopDebounce={stopDebounceMs}ms");
        log.Info($"source={sourceMode}");
        log.Info($"key HKCU\\{RegistryCameraUsageSource.WebcamKeyPath}");
        log.Info($"log {log.TextPath}");
        log.Info("очікую зміни в реєстрі...");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        var sw = Stopwatch.StartNew();
        var lastRaw = "\u0000";
        var lastHeartbeat = TimeSpan.Zero;

        try
        {
            while (!cts.IsCancellationRequested)
            {
                var snapshot = source.Read();

                var rawKey = string.Join(" | ", snapshot.Active.Select(a => a.DisplayName).Distinct().OrderBy(x => x));
                if (rawKey != lastRaw)
                {
                    lastRaw = rawKey;
                    if (rawKey.Length == 0)
                        log.Raw("камера вільна");
                    else
                        log.Raw($"камера зайнята: {rawKey}");
                }
                else if (verbose && snapshot.Entries.Count > 0)
                {
                    log.Raw($"poll: {snapshot.Entries.Count} ключів, активних {snapshot.Active.Count}");
                }

                monitor.Tick(snapshot);

                if (sw.Elapsed - lastHeartbeat >= TimeSpan.FromSeconds(60))
                {
                    lastHeartbeat = sw.Elapsed;
                    log.Info($"heartbeat: {starts} старт(ів), {stops} стоп(ів), зараз {(monitor.IsActive ? "увімкнено" : "вимкнено")}");
                }

                if (durationSeconds > 0 && sw.Elapsed.TotalSeconds >= durationSeconds) break;

                await Task.Delay(pollMs, cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C — нормальний вихід.
        }

        log.Info($"зупинено: {starts} старт(ів), {stops} стоп(ів)");
        log.Info($"файли: {log.TextPath} | {log.JsonPath}");
        return 0;
    }

    private static void Snapshot(string sourceMode)
    {
        var source = CreateSource(sourceMode);
        if (source is SensorActivityCameraUsageSource mf)
        {
            var gotReport = mf.WaitForReport(TimeSpan.FromSeconds(2));
            var state = string.IsNullOrEmpty(mf.LastError) ? "запущено" : mf.LastError;
            Console.WriteLine($"mf monitor: {state} · перший звіт: {(gotReport ? "так" : "немає")}");
        }

        var snapshot = source.Read();
        Console.WriteLine($"source: {sourceMode}");
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        Console.WriteLine($"[{sourceMode}] @ {snapshot.ReadAt.ToLocalTime():HH:mm:ss.fff}  записів: {snapshot.Entries.Count}  активних: {snapshot.Active.Count}");
        Console.WriteLine();
        Console.WriteLine($"{"ST",-3}{"APP",-26}{"PKG",-5}{"START",-17}{"STOP",-17}KEY");
        Console.WriteLine(new string('-', 130));

        foreach (var e in snapshot.Entries.OrderByDescending(e => e.IsActive).ThenBy(e => e.DisplayName))
        {
            var start = e.LastUsedStart?.ToLocalTime().ToString("dd.MM HH:mm:ss", culture) ?? "-";
            var stop = e.LastUsedStop?.ToLocalTime().ToString("dd.MM HH:mm:ss", culture) ?? "-";
            Console.WriteLine($"{(e.IsActive ? "*" : " "),-3}{Trim(e.DisplayName, 25),-26}{(e.IsPackaged ? "yes" : "no"),-5}{start,-17}{stop,-17}{e.KeyName}");
        }
    }

    private static void Sessions()
    {
        var lines = new AudioSessionUsageSource().Dump();
        if (lines.Count == 0)
        {
            Console.WriteLine("сесій немає (або COM не віддав список)");
            return;
        }

        foreach (var line in lines) Console.WriteLine(line);
    }

    private static void Matrix()
    {
        var snapshot = new RegistryCameraUsageSource().Read();

        Console.WriteLine("Матриця Фази 0 — що вже є в реєстрі цього користувача:");
        Console.WriteLine();
        Console.WriteLine($"{"ЦІЛЬ",-22}{"КЛЮЧ",-10}{"ОСТАННІЙ СТАРТ",-18}СТАТУС");
        Console.WriteLine(new string('-', 90));

        foreach (var (target, _) in AppCatalog.Matrix)
        {
            var matches = snapshot.Entries
                .Where(e => e.DisplayName == target)
                .OrderByDescending(e => e.LastUsedStart)
                .ToList();

            if (matches.Count == 0)
            {
                Console.WriteLine($"{target,-22}{"ні",-10}{"-",-18}ключа немає — застосунок ще не брав камеру");
                continue;
            }

            var latest = matches[0];
            var start = latest.LastUsedStart?.ToLocalTime().ToString("dd.MM HH:mm:ss") ?? "-";
            var status = latest.IsActive ? "АКТИВНА ЗАРАЗ" : "ключ є";
            Console.WriteLine($"{target,-22}{"так",-10}{start,-18}{status}");
        }

        Console.WriteLine();
        Console.WriteLine("Підказки:");
        foreach (var (target, howTo) in AppCatalog.Matrix)
            Console.WriteLine($"  {target,-22} {howTo}");
        Console.WriteLine();
        Console.WriteLine("Браузерні ключі (chrome.exe / msedge.exe) означають «браузер узяв камеру»,");
        Console.WriteLine("а не «це Meet»: розрізнити вкладку з реєстру неможливо.");
    }

    private static string Trim(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";
}
