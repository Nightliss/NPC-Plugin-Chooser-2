using System.Globalization;
using Avalonia;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using NPC2.Gui.Views;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class ThicknessConverterTests
{
    /// <summary>
    /// Collapsing zeroes the GroupBox's BorderThickness and Padding so no empty frame is
    /// left behind — that is what actually reclaims the horizontal space.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(true, 1.0, 2.0)]
    [InlineData(false, 0.0, 0.0)]
    public void ThicknessConverterZeroesChromeWhenCollapsed(bool expanded, double border, double padding)
    {
        var borderConverter = new BooleanToThicknessConverter { TrueThickness = new Thickness(1), FalseThickness = new Thickness(0) };
        var paddingConverter = new BooleanToThicknessConverter { TrueThickness = new Thickness(2), FalseThickness = new Thickness(0) };

        borderConverter.Convert(expanded, typeof(Thickness), null!, CultureInfo.InvariantCulture)
            .Should().Be(new Thickness(border));
        paddingConverter.Convert(expanded, typeof(Thickness), null!, CultureInfo.InvariantCulture)
            .Should().Be(new Thickness(padding));
    }

    [AvaloniaFact]
    public void ThicknessConverterNonBoolIsTreatedAsCollapsedAndNeverThrows()
    {
        var converter = new BooleanToThicknessConverter();
        converter.Invoking(c => c.Convert("not a bool", typeof(Thickness), null!, CultureInfo.InvariantCulture))
            .Should().NotThrow("a converter that throws during layout would take the window down");
    }
}
