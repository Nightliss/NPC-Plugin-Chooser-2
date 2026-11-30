using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace NPC2.Gui.Views;

public class BooleanToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        IBrush trueBrush = Brushes.LimeGreen;
        IBrush falseBrush = Brushes.Transparent;

        if (parameter is string paramString)
        {
            string[] parts = paramString.Split('|');
            if (parts.Length >= 1 && Color.TryParse(parts[0], out Color trueColor))
            {
                trueBrush = new ImmutableSolidColorBrush(trueColor);
            }
            if (parts.Length >= 2 && Color.TryParse(parts[1], out Color falseColor))
            {
                falseBrush = new ImmutableSolidColorBrush(falseColor);
            }
        }

        return value is true ? trueBrush : falseBrush;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
