using System.IO;
using System.Windows;
using System.Windows.Threading;
using EdgeLight.App.Overlay;
using EdgeLight.App.Rendering;
using WinForms = System.Windows.Forms;

namespace EdgeLight.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var renderIndex = Array.IndexOf(e.Args, "--render");
        if (renderIndex >= 0)
        {
            var directory = renderIndex + 1 < e.Args.Length
                ? e.Args[renderIndex + 1]
                : Path.Combine(Path.GetTempPath(), "edge-light-render");

            GlowRenderProbe.Run(directory);
            Shutdown();
            return;
        }

        var probeIndex = Array.IndexOf(e.Args, "--overlay-probe");
        if (probeIndex >= 0)
        {
            var report = probeIndex + 1 < e.Args.Length
                ? e.Args[probeIndex + 1]
                : Path.Combine(Path.GetTempPath(), "edge-light-overlay.txt");

            RunOverlayProbe(report);
            return;
        }

        new MainWindow().Show();
    }

    /// <summary>
    /// Діагностика мультимонітора: показує оверлей на кілька секунд і записує,
    /// чи збігається прямокутник вікна з межами кожного екрана (різні DPI й роздільності).
    /// </summary>
    private void RunOverlayProbe(string reportPath)
    {
        var manager = new OverlayManager();
        var screens = WinForms.Screen.AllScreens.Select(screen => screen.DeviceName).ToList();
        manager.Apply(4, 4300, 10, true, screens);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();

            var lines = manager.Windows
                .Select(window => $"{window.DeviceName}: {window.Geometry}")
                .ToList();

            try
            {
                File.WriteAllLines(reportPath, lines);
            }
            catch (IOException ex)
            {
                File.WriteAllLines(reportPath, lines.Append($"запис: {ex.Message}"));
            }

            manager.Dispose();
            Shutdown();
        };
        timer.Start();
    }
}
