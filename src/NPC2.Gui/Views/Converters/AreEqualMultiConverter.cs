using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class AreEqualMultiConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2 || values[0] == null || values[1] == null ||
            values[0] == AvaloniaProperty.UnsetValue || values[1] == AvaloniaProperty.UnsetValue)
        {
            return false;
        }

        return Equals(values[0], values[1]);
    }
}
