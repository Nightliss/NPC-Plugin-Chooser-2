using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace NPC2.Gui.Views;

public class PathExistenceToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return Brushes.Red;
        }

        Application? app = Application.Current;
        if (app != null && app.TryFindResource("PrimaryForeground", app.ActualThemeVariant, out object? resource) && resource is IBrush brush)
        {
            return brush;
        }

        return AvaloniaProperty.UnsetValue;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
