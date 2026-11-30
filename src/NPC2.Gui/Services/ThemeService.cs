using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using NPC2.Core.Models;

namespace NPC2.Gui.Services;

public sealed class ThemeService : IThemeService
{
    public const string DefaultTheme = "Catppuccin Mocha";
    private const string FluentPaletteKey = "FluentPalette";
    public const string ToolTipMaxWidthKey = "ToolTipMaxWidth";
    private const double ToolTipScreenFraction = 0.25;
    private const double ToolTipMinMaxWidth = 480;

    private static readonly Dictionary<string, (string File, ThemeVariant Variant)> Themes = new(StringComparer.Ordinal)
    {
        ["Catppuccin Mocha"] = ("CatppuccinMocha", ThemeVariant.Dark),
        ["Dark"] = ("Dark", ThemeVariant.Dark),
        ["Light"] = ("Light", ThemeVariant.Light),
        ["Tokyo Night"] = ("TokyoNight", ThemeVariant.Dark),
        ["GitHub Light"] = ("GitHubLight", ThemeVariant.Light),
    };

    private static readonly string[] ThemeNames = [.. Themes.Keys];

    private readonly Settings _settings;
    private ResourceInclude? _applied;

    public ThemeService(Settings settings)
    {
        _settings = settings;
    }

    public string CurrentTheme { get; private set; } = DefaultTheme;

    public event EventHandler? ThemeChanged;

    public IReadOnlyList<string> GetAvailableThemes() => ThemeNames;

    public static double ComputeToolTipMaxWidth(double screenWidth) =>
        Math.Max(ToolTipMinMaxWidth, Math.Round(screenWidth * ToolTipScreenFraction));

    public void ApplySavedTheme() =>
        ApplyTheme(!string.IsNullOrEmpty(_settings.ThemeName) ? _settings.ThemeName : _settings.IsDarkMode ? DefaultTheme : "Light");

    public void ApplyTheme(string themeName)
    {
        bool known = themeName != null && Themes.ContainsKey(themeName);
        string name = known ? themeName! : DefaultTheme;
        (string file, ThemeVariant variant) = Themes[name];
        if (known)
        {
            _settings.ThemeName = name;
        }

        CurrentTheme = name;

        if (Application.Current is not { } app)
        {
            return;
        }

        var include = new ResourceInclude(new Uri("avares://npc2/"))
        {
            Source = new Uri($"avares://npc2/Themes/{file}.axaml"),
        };
        if (_applied != null)
        {
            app.Resources.MergedDictionaries.Remove(_applied);
        }

        app.Resources.MergedDictionaries.Add(include);
        _applied = include;
        app.Resources[ToolTipMaxWidthKey] = ComputeToolTipMaxWidth(PrimaryScreenWidth(app));
        FluentTheme? fluent = app.Styles.OfType<FluentTheme>().FirstOrDefault();
        if (fluent != null && include.Loaded.TryGetResource(FluentPaletteKey, null, out object? palette) && palette is ColorPaletteResources colors)
        {
            fluent.Palettes.Clear();
            fluent.Palettes[variant] = colors;
        }

        app.RequestedThemeVariant = variant;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public SolidColorBrush? FindBrush(string key) =>
        Application.Current is { } app && app.TryGetResource(key, app.ActualThemeVariant, out object? value)
            ? value as SolidColorBrush
            : null;

    private static double PrimaryScreenWidth(Application app)
    {
        Window? window = app.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { Windows.Count: > 0 } lifetime ? lifetime.Windows[0] : null;
        Screen? screen = window?.Screens.Primary;
        return screen == null ? 0 : screen.WorkingArea.Width / screen.Scaling;
    }
}
