using System.Globalization;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class NoneTrueConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        !values.Any(v => v is true);
}
