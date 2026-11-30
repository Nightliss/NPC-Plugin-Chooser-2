using System.Globalization;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class TupleConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        return values.ToArray();
    }
}
