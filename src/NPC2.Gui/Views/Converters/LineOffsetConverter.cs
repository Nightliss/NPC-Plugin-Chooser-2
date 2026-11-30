using System.Globalization;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class LineOffsetConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is double dimension)
        {
            return dimension - 0.5;
        }
        return value;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
