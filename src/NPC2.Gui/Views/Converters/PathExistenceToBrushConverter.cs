using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using NPC2.Core.Services;
using NPC2.Gui.Services;

namespace NPC2.Gui.Views;

public class PathExistenceToBrushConverter : IValueConverter, IMultiValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path) || !UserRoots.DirectoryExists(path))
        {
            return Brushes.Red;
        }

        return (object?)ThemeResources.Brush("PrimaryForeground") ?? AvaloniaProperty.UnsetValue;
    }

    object? IMultiValueConverter.Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        Convert(values.Count > 0 ? values[0] : null, targetType, parameter, culture);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
