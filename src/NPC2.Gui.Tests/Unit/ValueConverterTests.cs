using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.Views;

namespace NPC2.Gui.Tests.Unit;

public class ValueConverterTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [AvaloniaFact]
    public void EnumMatchToBooleanMatchesParameterIgnoringCase()
    {
        var converter = new EnumMatchToBooleanConverter();
        converter.Convert(PatchingMode.Create, typeof(bool), "create", Culture).Should().Be(true);
        converter.Convert(PatchingMode.Create, typeof(bool), "CreateAndPatch", Culture).Should().Be(false);
        converter.Convert(null, typeof(bool), "Create", Culture).Should().Be(false);
    }

    [AvaloniaFact]
    public void EnumMatchToBooleanConvertBackParsesOrDoesNothing()
    {
        var converter = new EnumMatchToBooleanConverter();
        converter.ConvertBack(true, typeof(PatchingMode), "CreateAndPatch", Culture).Should().Be(PatchingMode.CreateAndPatch);
        converter.ConvertBack(false, typeof(PatchingMode), "Create", Culture).Should().Be(BindingOperations.DoNothing);
        converter.ConvertBack(true, typeof(PatchingMode), "Nonsense", Culture).Should().Be(BindingOperations.DoNothing);
        converter.ConvertBack(true, typeof(PatchingMode), "99", Culture).Should().Be(BindingOperations.DoNothing);
        converter.ConvertBack(true, typeof(string), "Create", Culture).Should().Be(BindingOperations.DoNothing);
    }

    [AvaloniaFact]
    public void BooleanToBrushUsesParameterColors()
    {
        var converter = new BooleanToBrushConverter();
        ((ISolidColorBrush)converter.Convert(true, typeof(IBrush), "#FF0000|#00FF00", Culture)!).Color.Should().Be(Colors.Red);
        ((ISolidColorBrush)converter.Convert(false, typeof(IBrush), "#FF0000|#00FF00", Culture)!).Color.Should().Be(Colors.Lime);
        converter.Convert(true, typeof(IBrush), null, Culture).Should().Be(Brushes.LimeGreen);
        converter.Convert(false, typeof(IBrush), "not a colour", Culture).Should().Be(Brushes.Transparent);
    }

    [AvaloniaFact]
    public void PathToFolderNameReturnsLastSegmentIgnoringTrailingSeparator()
    {
        var converter = new PathToFolderNameConverter();
        converter.Convert("/mods/Bijin", typeof(string), null, Culture).Should().Be("Bijin");
        converter.Convert("/mods/Bijin/", typeof(string), null, Culture).Should().Be("Bijin");
        converter.Convert(null, typeof(string), null, Culture).Should().Be(string.Empty);
    }

    [AvaloniaFact]
    public void PathExistenceToBrushMissingPathIsRed()
    {
        new PathExistenceToBrushConverter().Convert("/definitely/not/here", typeof(IBrush), null, Culture)
            .Should().Be(Brushes.Red);
        new PathExistenceToBrushConverter().Convert(null, typeof(IBrush), null, Culture).Should().Be(Brushes.Red);
    }

    [AvaloniaFact]
    public void PercentageScalesWithOptionalMinimum()
    {
        var converter = new PercentageConverter();
        converter.Convert(200.0, typeof(double), "50", Culture).Should().Be(100.0);
        converter.Convert(200.0, typeof(double), null, Culture).Should().Be(200.0);
        converter.Convert(10.0, typeof(double), "10|5", Culture).Should().Be(5.0);
        converter.Convert(10.0, typeof(double), "10", Culture).Should().Be(1.0);
        converter.Convert("x", typeof(double), "50", Culture).Should().Be("x");
    }

    [AvaloniaFact]
    public void LineOffsetShiftsHalfPixel()
    {
        new LineOffsetConverter().Convert(10.0, typeof(double), null, Culture).Should().Be(9.5);
    }

    [AvaloniaFact]
    public void AreEqualTreatsNullAndUnsetAsNotEqual()
    {
        var converter = new AreEqualMultiConverter();
        var key = ModKey.FromNameAndExtension("Foo.esp");
        converter.Convert(new object?[] { 1, 1 }, typeof(bool), null, Culture).Should().Be(true);
        converter.Convert(new object?[] { 1, 2 }, typeof(bool), null, Culture).Should().Be(false);
        converter.Convert(new object?[] { key, key }, typeof(bool), null, Culture).Should().Be(true);
        converter.Convert(new object?[] { null, null }, typeof(bool), null, Culture).Should().Be(false);
        converter.Convert(new object?[] { AvaloniaProperty.UnsetValue, AvaloniaProperty.UnsetValue }, typeof(bool), null, Culture).Should().Be(false);
    }

    [AvaloniaFact]
    public void OrbitalRadiusTranslatesByMinDimensionTimesModifier()
    {
        var converter = new OrbitalRadiusConverter();
        var group = (TransformGroup)converter.Convert(new object?[] { 100.0, 40.0, 0.25 }, typeof(ITransform), null, Culture)!;
        ((TranslateTransform)group.Children[0]).Y.Should().Be(-10.0);
        group = (TransformGroup)converter.Convert(new object?[] { 100.0, 40.0 }, typeof(ITransform), 0.5, Culture)!;
        ((TranslateTransform)group.Children[0]).Y.Should().Be(-20.0);
        group = (TransformGroup)converter.Convert(new object?[] { 0.0, 40.0, 0.25 }, typeof(ITransform), null, Culture)!;
        ((TranslateTransform)group.Children[0]).Y.Should().Be(0.0);
    }
}
