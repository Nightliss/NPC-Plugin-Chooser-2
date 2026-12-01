using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Gui.Services;

namespace NPC2.Gui.Tests.Unit;

public class MainWindowPlacementTests
{
    [AvaloniaFact]
    public void TheWindowIsCenteredOnThePrimaryScreen()
    {
        var window = new Window();
        var settings = new Settings();

        MainWindowPlacement.Apply(window, settings);

        PixelRect area = window.Screens.Primary!.WorkingArea;
        window.WindowStartupLocation.Should().Be(WindowStartupLocation.Manual);
        window.Position.Should().Be(new PixelPoint(
            area.X + Math.Max(0, (area.Width - 1000) / 2),
            area.Y + Math.Max(0, (area.Height - 700) / 2)));
    }
}
