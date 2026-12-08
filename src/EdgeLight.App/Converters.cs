using System.Globalization;
using System.Windows.Data;

namespace EdgeLight.App;

/// <summary>Ширина заповнення треку: (value - min) / (max - min) * ширина треку.</summary>
public sealed class SliderFillConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 4) return 0d;
        if (!double.TryParse(values[0]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)) return 0d;
        if (!double.TryParse(values[1]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var min)) return 0d;
        if (!double.TryParse(values[2]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var max)) return 0d;
        if (!double.TryParse(values[3]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var width)) return 0d;

        if (max <= min || width <= 0) return 0d;
        var ratio = Math.Clamp((value - min) / (max - min), 0, 1);
        return ratio * width;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
