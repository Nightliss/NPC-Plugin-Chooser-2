using System.Globalization;
using Avalonia.Data.Converters;
using Mutagen.Bethesda.Plugins;

namespace NPC2.Gui.Views;

public class ResourceModKeyTooltipConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count == 0 || values[0] is not ModKey currentModKey)
        {
            return string.Empty;
        }

        string fileName = currentModKey.FileName.String;
        bool resourceOnly = values.Count >= 2 && values[1] is HashSet<ModKey> resourceKeys && resourceKeys.Contains(currentModKey);
        return resourceOnly ? $"(Resource Only) {fileName}" : fileName;
    }
}
