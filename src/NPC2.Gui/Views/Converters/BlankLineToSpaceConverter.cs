using System.Globalization;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class BlankLineToSpaceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string? text = value as string;
        return string.IsNullOrWhiteSpace(text) ? " " : text;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
