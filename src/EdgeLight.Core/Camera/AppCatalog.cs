using System.Diagnostics;

namespace EdgeLight.Core.Camera;

/// <summary>
/// Розпізнавання застосунків матриці за сирим ключем реєстру.
/// Нічого не вирішує про «активність» — лише дає людську назву.
/// </summary>
public static class AppCatalog
{
    public static string Describe(string appId, bool packaged)
    {
        var id = appId.ToLowerInvariant();

        // Порядок важливий: MSTeams_ перевіряємо раніше за "teams.exe".
        if (id.Contains("msteams_")) return "Teams (new, MSIX)";
        if (id.EndsWith("teams.exe") || id.Contains("microsoft teams")) return "Teams (classic)";
        if (id.EndsWith("zoom.exe")) return "Zoom";
        if (id.EndsWith("msedge.exe")) return "Edge / Meet";
        if (id.EndsWith("chrome.exe")) return "Chrome / Meet";
        if (id.EndsWith("firefox.exe")) return "Firefox";
        if (id.Contains("slack")) return "Slack";
        if (id.Contains("whatsapp")) return "WhatsApp";
        if (id.Contains("windowscamera")) return "Camera (Windows)";

        if (packaged)
        {
            // Package family name: "Publisher.App_hash" -> "Publisher.App"
            var underscore = appId.LastIndexOf('_');
            return underscore > 0 ? appId[..underscore] : appId;
        }

        var fileName = Path.GetFileName(appId);
        return string.IsNullOrEmpty(fileName) ? appId : fileName;
    }

    /// <summary>PID → шлях до .exe (або імʼя процесу) і людська назва без суфіксів.</summary>
    public static (string AppId, string DisplayName) DescribeProcess(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            string? path = null;
            try { path = process.MainModule?.FileName; } catch { /* захищений процес */ }

            var name = process.ProcessName;
            var pretty = string.IsNullOrEmpty(name) ? $"pid {pid}" : char.ToUpperInvariant(name[0]) + name[1..];
            return (path ?? name, pretty);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return ($"pid:{pid}", $"pid {pid}");
        }
    }

    /// <summary>Цілі матриці Фази 0 — те, що треба перевірити реальними дзвінками.</summary>
    public static IReadOnlyList<(string Target, string HowToTrigger)> Matrix =>
        new[]
        {
            ("Zoom", "Zoom desktop: Start Video у зустрічі або прев'ю в налаштуваннях"),
            ("Teams (new, MSIX)", "Новий Teams: Join -> Camera on (пакет MSTeams_8wekyb3d8bbwe)"),
            ("Teams (classic)", "Класичний Teams: Join -> Camera on (%LOCALAPPDATA%\\Microsoft\\Teams\\current\\Teams.exe)"),
            ("Chrome / Meet", "meet.google.com у Chrome -> Turn on camera"),
            ("Edge / Meet", "meet.google.com в Edge -> Turn on camera"),
        };
}
