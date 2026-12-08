using System.Windows.Media;

namespace EdgeLight.App.Rendering;

/// <summary>
/// Кельвіни → sRGB за апроксимацією чорного тіла (Tanner Helland), як у glow-spec.md.
/// </summary>
public static class KelvinColor
{
    public static Color FromKelvin(int kelvin)
    {
        var t = Math.Clamp(kelvin, 1000, 40000) / 100.0;

        double r, g, b;
        if (t <= 66)
        {
            r = 255;
            g = 99.4708025861 * Math.Log(t) - 161.1195681661;
            b = t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
        }
        else
        {
            r = 329.698727446 * Math.Pow(t - 60, -0.1332047592);
            g = 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
            b = 255;
        }

        return Color.FromRgb(Clamp(r), Clamp(g), Clamp(b));
    }

    private static byte Clamp(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
}
