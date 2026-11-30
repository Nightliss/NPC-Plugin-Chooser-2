using Avalonia.Media;

namespace NPC2.Gui.Services;

public interface IThemeService
{
    string CurrentTheme { get; }

    event EventHandler? ThemeChanged;

    IReadOnlyList<string> GetAvailableThemes();

    void ApplyTheme(string themeName);

    void ApplySavedTheme();

    SolidColorBrush? FindBrush(string key);
}
