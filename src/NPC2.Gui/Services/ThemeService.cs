using Avalonia;
using Avalonia.Styling;

namespace NPC2.Gui.Services;

public sealed class ThemeService : IThemeService
{
    private static readonly string[] Themes = ["Dark", "Light"];

    public IReadOnlyList<string> GetAvailableThemes() => Themes;

    public void ApplyTheme(string themeName)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = themeName == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;
        }
    }
}
