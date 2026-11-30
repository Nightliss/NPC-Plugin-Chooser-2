using System.Globalization;
using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public class ModSettingLinkButtonTooltipConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2)
        {
            return "Show NPCs for this mod";
        }

        bool hasValidMugshots = values[0] is true;
        int npcCount = values[1] is int count ? count : 0;

        if (hasValidMugshots)
        {
            return "Show all mugshots for this mod";
        }
        if (npcCount > 0)
        {
            return $"Show placeholders for {npcCount} NPC{(npcCount == 1 ? "" : "s")} (actual mugshot folder not found or is empty)";
        }
        return "No NPCs defined for this mod";
    }
}
