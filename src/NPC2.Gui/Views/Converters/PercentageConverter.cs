using System.Globalization;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class PercentageConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double dimension)
        {
            return value;
        }

        string[] parts = (parameter as string ?? string.Empty).Split('|');
        double percentage = parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedPercentage)
            ? parsedPercentage
            : 100.0;
        double minimum = parts.Length > 1 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedMinimum)
            ? parsedMinimum
            : 0.0;

        return Math.Max(minimum, dimension * (percentage / 100.0));
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
