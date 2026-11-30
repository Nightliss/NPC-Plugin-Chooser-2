using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace NPC2.Gui.Views;

public class OrbitalRadiusConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2 || values[0] == AvaloniaProperty.UnsetValue || values[1] == AvaloniaProperty.UnsetValue)
        {
            return CreateTransform(0);
        }

        object? modifierSource = values.Count > 2 ? values[2] : parameter;
        try
        {
            double width = System.Convert.ToDouble(values[0], CultureInfo.InvariantCulture);
            double height = System.Convert.ToDouble(values[1], CultureInfo.InvariantCulture);
            double modifier = System.Convert.ToDouble(modifierSource, CultureInfo.InvariantCulture);

            if (width <= 0 || height <= 0)
            {
                return CreateTransform(0);
            }

            return CreateTransform(-Math.Min(width, height) * modifier);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return CreateTransform(0);
        }
    }

    private static TransformGroup CreateTransform(double y)
    {
        var group = new TransformGroup();
        group.Children.Add(new TranslateTransform { Y = y });
        group.Children.Add(new RotateTransform { Angle = 0 });
        return group;
    }
}
