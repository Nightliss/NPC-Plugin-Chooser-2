using System.Globalization;
using Avalonia.Data.Converters;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public class IsFolderLockedConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count >= 2 && values[0] is string path && values[1] is ModSettingViewModel modSetting && modSetting.IsFolderLocked(path);
}
