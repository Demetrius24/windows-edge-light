using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace EdgeLight.App.Overlay;

/// <summary>
/// Вимірює ціну живого оверлея: показ рамки, рух отвору навколо курсора і закриття.
/// Потрібен, щоб порівняти програмний та апаратний рендер числами, а не на око.
/// </summary>
public static class PaintProbe
{
    /// <summary>Скільки разів посунути отвір: 40 кроків по 70 мс — приблизно три секунди.</summary>
    private const int HoleTicks = 40;

    public static void Run(string reportPath, bool software, bool staticFrame = false)
    {
        if (software) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // Закриття останнього вікна не має завершувати пробу раніше за звіт.
        if (Application.Current is { } app) app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var lines = new List<string>
        {
            $"режим: {(software ? "програмний" : "апаратний")}"
            + (staticFrame ? ", без отвору (рамка не змінюється)" : ", з отвором навколо курсора"),
        };

        var screens = WinForms.Screen.AllScreens;
        var names = screens.Select(screen => screen.DeviceName).ToArray();
        lines.Add($"екрани: {string.Join("; ", screens.Select(screen => $"{screen.DeviceName} {screen.Bounds.Width}x{screen.Bounds.Height}"))}");

        var manager = new OverlayManager();
        var process = Process.GetCurrentProcess();
        lines.Add($"пам'ять на старті: робочий набір {process.WorkingSet64 / 1024 / 1024} МБ, приватні {process.PrivateMemorySize64 / 1024 / 1024} МБ");

        var showWatch = Stopwatch.StartNew();
        manager.Apply(30, 4300, 65, true, names);
        showWatch.Stop();
        lines.Add($"показ рамки: {showWatch.ElapsedMilliseconds} мс, вікон {manager.Windows.Count}");

        var screen = WinForms.Screen.PrimaryScreen!;
        var clock = Stopwatch.StartNew();
        var cpuStart = TimeSpan.Zero;
        var lastFrameAt = 0.0;
        var lastTickAt = 0.0;
        var phaseStart = 0.0;
        var frames = new List<double>();
        var gaps = new List<double>();
        var holeCosts = new List<double>();
        var ticks = 0;

        void OnRendering(object? sender, EventArgs e)
        {
            var now = clock.Elapsed.TotalMilliseconds;
            frames.Add(now - lastFrameAt);
            lastFrameAt = now;
        }

        var ticker = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(70) };

        ticker.Tick += (_, _) =>
        {
            var now = clock.Elapsed.TotalMilliseconds;
            gaps.Add(now - lastTickAt);
            lastTickAt = now;
            ticks++;

            // Курсор немов іде вздовж лівого краю — саме там отвір і потрібен.
            var y = screen.Bounds.Top + 200 + ticks * 9;
            if (y > screen.Bounds.Bottom - 200) y = screen.Bounds.Top + 200;
            var point = new Point(screen.Bounds.Left + 2, y);

            var watch = Stopwatch.StartNew();
            if (!staticFrame) manager.MoveHole(point);

            watch.Stop();
            holeCosts.Add(watch.Elapsed.TotalMilliseconds);

            if (ticks < HoleTicks) return;

            ticker.Stop();
            CompositionTarget.Rendering -= OnRendering;

            var seconds = (clock.Elapsed.TotalMilliseconds - phaseStart) / 1000.0;
            var cpu = process.TotalProcessorTime - cpuStart;
            var fps = frames.Count / Math.Max(0.001, seconds);

            lines.Add($"рух отвору {seconds:0.0} с: кадрів {frames.Count} ({fps:0} fps)");
            lines.Add($"  інтервал кадру: середній {Stats(frames, avg: true):0.0} мс, найдовший {Stats(frames, avg: false):0.0} мс");
            lines.Add($"  пауза UI-таймера: середня {Stats(gaps, avg: true):0.0} мс, найдовша {Stats(gaps, avg: false):0.0} мс");
            lines.Add($"  SetHole: середньо {Stats(holeCosts, avg: true):0.0} мс, максимум {Stats(holeCosts, avg: false):0.0} мс");
            lines.Add($"  CPU: {cpu.TotalMilliseconds / Math.Max(1, seconds * 1000) * 100:0} % одного ядра");

            process.Refresh();
            lines.Add($"  пам'ять: робочий набір {process.WorkingSet64 / 1024 / 1024} МБ, приватні {process.PrivateMemorySize64 / 1024 / 1024} МБ");

            var hideWatch = Stopwatch.StartNew();
            manager.Apply(30, 4300, 65, false, names);
            hideWatch.Stop();
            lines.Add($"вимкнення рамки: {hideWatch.ElapsedMilliseconds} мс");

            // Вікна закриваються через 1,2 с після вимкнення — міряємо вже після цього.
            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                process.Refresh();
                lines.Add($"  пам'ять після вимкнення: робочий набір {process.WorkingSet64 / 1024 / 1024} МБ, приватні {process.PrivateMemorySize64 / 1024 / 1024} МБ");

                var reshowWatch = Stopwatch.StartNew();
                manager.Apply(30, 4300, 65, true, names);
                reshowWatch.Stop();
                lines.Add($"повторне вмикання: {reshowWatch.ElapsedMilliseconds} мс, вікон {manager.Windows.Count}");

                manager.Dispose();
                TryWrite(reportPath, lines);
                Application.Current?.Shutdown();
            };
            settle.Start();
        };

        // Перший крок — через кадр після показу, щоб вікна вже мали розміри.
        var start = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        start.Tick += (_, _) =>
        {
            start.Stop();
            cpuStart = process.TotalProcessorTime;
            CompositionTarget.Rendering += OnRendering;
            phaseStart = clock.Elapsed.TotalMilliseconds;
            lastFrameAt = phaseStart;
            lastTickAt = phaseStart;
            ticker.Start();
        };
        start.Start();
    }

    private static double Stats(List<double> values, bool avg) =>
        values.Count == 0 ? 0 : avg ? values.Average() : values.Max();

    private static void TryWrite(string path, List<string> lines)
    {
        try
        {
            File.WriteAllLines(path, lines);
        }
        catch (IOException)
        {
            // Звіт — діагностика: якщо файл не пишеться, програма все одно завершується.
        }
    }
}
