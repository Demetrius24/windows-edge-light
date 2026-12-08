using System.IO;
using Microsoft.Win32;

namespace EdgeLight.App;

/// <summary>
/// Автозапуск при вході в систему. Він увімкнений завжди: у програмі немає
/// перемикача, бо без запуску вона не побачить дзвінок. Запуск із ключем
/// <c>--tray</c> стартує одразу згорнутою в трей.
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "EdgeLight";

    public static void Ensure()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return;

        // Dev-збірка в bin\ не має потрапляти в автозапуск: користувач має
        // отримати встановлену копію, а не теку збірки.
        if (exe.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Write("автозапуск: пропущено (dev-збірка)");
            return;
        }

        var command = $"\"{exe}\" --tray";

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null)
            {
                AppLog.Write("автозапуск: ключ Run недоступний");
                return;
            }

            var current = key.GetValue(ValueName) as string;
            if (string.Equals(current, command, StringComparison.Ordinal)) return;

            key.SetValue(ValueName, command, RegistryValueKind.String);
            AppLog.Write(current is null
                ? $"автозапуск: увімкнено ({command})"
                : $"автозапуск: шлях оновлено ({command})");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException
                                       or System.Security.SecurityException)
        {
            AppLog.Write("автозапуск: не вдалося записати", ex);
        }
    }
}
