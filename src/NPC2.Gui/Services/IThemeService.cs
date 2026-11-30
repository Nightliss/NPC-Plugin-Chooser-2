namespace NPC2.Gui.Services;

public interface IThemeService
{
    IReadOnlyList<string> GetAvailableThemes();

    void ApplyTheme(string themeName);
}
