namespace EdgeLight.App.Overlay;

/// <summary>
/// Діагностика затримок: рядки пишуться в журнал лише коли задано
/// змінну середовища EDGELIGHT_TRACE=1. У звичайному запуску нічого не робить.
/// </summary>
internal static class OverlayTrace
{
    public static readonly bool On =
        Environment.GetEnvironmentVariable("EDGELIGHT_TRACE") == "1";

    public static void Write(string message)
    {
        if (On) AppLog.Write("trace: " + message);
    }
}
