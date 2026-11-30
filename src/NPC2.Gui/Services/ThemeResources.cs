using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NPC2.Gui.Services;

public static class ThemeResources
{
    public static IBrush? Brush(string key)
    {
        Application? app = Application.Current;
        return app != null && app.TryFindResource(key, app.ActualThemeVariant, out object? resource) && resource is IBrush brush
            ? brush
            : null;
    }
}
