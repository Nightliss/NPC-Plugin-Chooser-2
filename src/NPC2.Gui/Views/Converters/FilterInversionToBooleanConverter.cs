using System.Globalization;
using Avalonia.Data.Converters;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public class FilterInversionToBooleanConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is FilterInversionType.IsNot;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? FilterInversionType.IsNot : FilterInversionType.Is;
}
