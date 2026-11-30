using System.Globalization;
using Avalonia.Data.Converters;
using Mutagen.Bethesda.Plugins;

namespace NPC2.Gui.Views;

public class ModKeyToStringConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is ModKey modKey ? modKey.FileName : string.Empty;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
