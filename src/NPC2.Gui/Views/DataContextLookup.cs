using Avalonia;
using Avalonia.VisualTree;

namespace NPC2.Gui.Views;

internal static class DataContextLookup
{
    public static T? FindDataContext<T>(object? source) where T : class =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<StyledElement>().Select(e => e.DataContext).OfType<T>().FirstOrDefault();
}
