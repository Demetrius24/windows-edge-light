using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeLight.App.Overlay;
using EdgeLight.App.Rendering;
using WinForms = System.Windows.Forms;

namespace EdgeLight.App;

public partial class App : Application
{
    // Живе стільки, скільки живе програма: якщо відпустити м'ютекс раніше,
    // наступний запуск знову вважатиме себе першим.
    private SingleInstance? _instance;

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

        var paintIndex = Array.IndexOf(e.Args, "--paint-probe");
        if (paintIndex >= 0)
        {
            var report = paintIndex + 1 < e.Args.Length
                ? e.Args[paintIndex + 1]
                : Path.Combine(Path.GetTempPath(), "edge-light-paint.txt");

            PaintProbe.Run(report, e.Args.Contains("--software"), e.Args.Contains("--static"));
            return;
        }

        // Програмне малювання: апаратний рендер тримав сотні мегабайт відеопам'яті
        // й не віддавав їх навіть після закриття вікон. Рамка тепер складається
        // з вузьких смуг, тому перемальовування під курсором коштує мало.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        var probeIndex = Array.IndexOf(e.Args, "--overlay-probe");
        if (probeIndex >= 0)
        {
            var report = probeIndex + 1 < e.Args.Length
                ? e.Args[probeIndex + 1]
                : Path.Combine(Path.GetTempPath(), "edge-light-overlay.txt");

            RunOverlayProbe(report);
            return;
        }

        var updateIndex = Array.IndexOf(e.Args, "--update-check");
        if (updateIndex >= 0)
        {
            var report = updateIndex + 1 < e.Args.Length
                ? e.Args[updateIndex + 1]
                : Path.Combine(Path.GetTempPath(), "edge-light-update.txt");

            RunUpdateCheck(report);
            return;
        }

        var applyIndex = Array.IndexOf(e.Args, "--update-apply");
        if (applyIndex >= 0)
        {
            var report = applyIndex + 1 < e.Args.Length
                ? e.Args[applyIndex + 1]
                : Path.Combine(Path.GetTempPath(), "edge-light-update-apply.txt");

            using var updater = new UpdateService();
            var applied = UpdateService.ApplyStaged(updater.UpdateDirectory);
            File.WriteAllText(report, applied ? "застосовано" : "не застосовано");
            Shutdown();
            return;
        }

        // Другий запуск не створює другу іконку в треї: він лише показує панель
        // того екземпляра, який уже працює, і завершується.
        _instance = SingleInstance.TryAcquire();
        if (_instance is null)
        {
            AppLog.Write("другий запуск: показав панель першого");
            Shutdown();
            return;
        }

        AppLog.Write($"старт {UpdateService.CurrentVersion} з {Environment.ProcessPath}");

        // Автозапуск при вході в систему увімкнений завжди: перемикача немає,
        // бо без нього програма просто не побачить дзвінок.
        StartupRegistration.Ensure();

        // Вікно може стартувати згорнутим у трей, тому програма не закривається
        // сама, коли жодне вікно ще не показане.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var startHidden = e.Args.Any(arg =>
            string.Equals(arg, "--tray", StringComparison.OrdinalIgnoreCase));

        var window = new MainWindow(startHidden);
        _instance.Listen(window.ShowPanelFromSecondInstance);

        // З автозапуску вікно не показуємо: тільки трей і рамка.
        if (!startHidden) window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        _instance = null;
        base.OnExit(e);
    }

    /// <summary>Діагностика тихого оновлення: одна перевірка й короткий звіт у файл.</summary>
    private void RunUpdateCheck(string reportPath)
    {
        using var updater = new UpdateService();
        var result = updater.CheckAsync().GetAwaiter().GetResult();

        try
        {
            File.WriteAllText(reportPath, $"current {UpdateService.CurrentVersion}: {result}");
        }
        catch (IOException)
        {
            // Не критично: вихід однаково завершує роботу.
        }

        Shutdown();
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
