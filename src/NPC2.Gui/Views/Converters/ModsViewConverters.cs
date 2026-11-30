using Avalonia.Data.Converters;

namespace NPC2.Gui.Views;

public static class ModsViewConverters
{
    public static readonly IValueConverter Favorite =
        new FuncValueConverter<bool, string>(isFavorite => isFavorite ? "Remove from Favorites" : "Add to Favorites");

    public static readonly IValueConverter IsZero = new FuncValueConverter<int, bool>(count => count == 0);
}
