using System.Globalization;
using Avalonia.Data.Converters;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public class OutfitOverrideStateConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3 ||
            values[0] is not OutfitOverride itemOverride ||
            values[1] is not FormKey npcFormKey ||
            values[2] is not NpcSelectionBarViewModel vm)
        {
            return false;
        }

        return vm.GetNpcOutfitOverride(npcFormKey) == itemOverride;
    }
}
