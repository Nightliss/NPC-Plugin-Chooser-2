using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Gui.Services;
using NPC2.Gui.Tests.TestSupport;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

[Collection(StaticStateGroup.Name)]
public sealed class ThemeServiceTests
{
    private static readonly string[] BrushKeys =
    [
        "PrimaryBackground", "SecondaryBackground", "TertiaryBackground", "NavBarBackground",
        "PrimaryForeground", "SecondaryForeground", "HintForeground", "DisabledForeground",
        "BorderBrush", "TextBoxBackground",
        "ButtonBackground", "ButtonHoverBackground", "ButtonPressBackground", "DisabledButtonBackground", "ToggleButtonBackground",
        "AccentBrush", "AccentForeground", "FocusBrush",
        "StatusValidForeground", "StatusErrorForeground", "StatusPendingForeground", "StatusWarningForeground", "SelectionNoDataBrush",
        "SelectedItemBackground", "LogSelectionBackground",
        "HighlightAlteredText", "MugshotCaptionBackground", "MugshotCaptionForeground", "MugshotCaptionSecondaryForeground",
        "ScrollBarThumbBackground", "LinkAutoColor", "LinkManualColor", "LinkUsedColor",
    ];

    [AvaloniaTheory]
    [InlineData("Catppuccin Mocha", "Dark")]
    [InlineData("Dark", "Dark")]
    [InlineData("Light", "Light")]
    [InlineData("Tokyo Night", "Dark")]
    [InlineData("GitHub Light", "Light")]
    public void ThemeAppliesEveryKeyAndVariant(string name, string variant)
    {
        var settings = new Settings();
        var service = new ThemeService(settings);

        service.ApplyTheme(name);

        foreach (string key in BrushKeys)
        {
            service.FindBrush(key).Should().NotBeNull($"{name} defines {key}");
        }

        Application.Current!.RequestedThemeVariant.Should().Be(variant == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light);
        settings.ThemeName.Should().Be(name);
        service.CurrentTheme.Should().Be(name);
    }

    [AvaloniaFact]
    public void LegacyLightSettingsApplyLight()
    {
        var settings = new Settings { ThemeName = null, IsDarkMode = false };
        var service = new ThemeService(settings);

        service.ApplySavedTheme();

        service.CurrentTheme.Should().Be("Light");
    }

    [AvaloniaFact]
    public void ListsTheNamesSettingsStores()
    {
        new ThemeService(new Settings()).GetAvailableThemes()
            .Should().Equal("Catppuccin Mocha", "Dark", "Light", "Tokyo Night", "GitHub Light");
    }

    [AvaloniaFact]
    public void SwitchingUpdatesADynamicResourceAndRaisesThemeChanged()
    {
        var service = new ThemeService(new Settings());
        int raised = 0;
        service.ThemeChanged += (_, _) => raised++;
        var border = new Border();
        border.Bind(Border.BackgroundProperty, border.GetResourceObservable("PrimaryBackground"));
        var window = new Window { Content = border };
        window.Show();
        try
        {
            service.ApplyTheme("Dark");
            ((SolidColorBrush)border.Background!).Color.Should().Be(Color.Parse("#252526"));

            service.ApplyTheme("Tokyo Night");
            ((SolidColorBrush)border.Background!).Color.Should().Be(Color.Parse("#1A1B26"));

            service.ApplyTheme("Light");
            ((SolidColorBrush)border.Background!).Color.Should().Be(Color.Parse("#FFFFFF"));
            raised.Should().Be(3);
        }
        finally
        {
            window.Close();
            service.ApplyTheme(ThemeService.DefaultTheme);
        }
    }

    [AvaloniaTheory]
    [InlineData("No Such Theme")]
    [InlineData("")]
    [InlineData(null)]
    public void UnknownNameFallsBackToDefault(string? name)
    {
        var settings = new Settings();
        var service = new ThemeService(settings);
        service.ApplyTheme("Light");

        service.ApplyTheme(name!);

        service.CurrentTheme.Should().Be("Catppuccin Mocha");
        settings.ThemeName.Should().Be("Light");
        service.FindBrush("PrimaryBackground")!.Color.Should().Be(Color.Parse("#1E1E2E"));
    }

    [AvaloniaFact]
    public void ToolTipMaxWidthIsPublishedWithTheFloor()
    {
        new ThemeService(new Settings()).ApplyTheme("Dark");

        Application.Current!.Resources[ThemeService.ToolTipMaxWidthKey].Should().Be(480d);
    }

    [Theory]
    [InlineData(1000, 480)]
    [InlineData(1920, 480)]
    [InlineData(2560, 640)]
    [InlineData(3840, 960)]
    public void ToolTipMaxWidthIsAQuarterOfTheScreenAboveTheFloor(double screenWidth, double expected)
    {
        ThemeService.ComputeToolTipMaxWidth(screenWidth).Should().Be(expected);
    }
}
