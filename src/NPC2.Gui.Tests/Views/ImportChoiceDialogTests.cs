using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using Xunit;
using static NPC2.Gui.Tests.TestSupport.ViewHelpers;

namespace NPC2.Gui.Tests.Views;

[Collection(StaticStateGroup.Name)]
public sealed class ImportChoiceDialogTests : IDisposable
{
    private const string KeepOthers = "Import & Keep Others";
    private const string ClearOthers = "Import & Clear Others";

    private readonly StaticStateGuard _guard = new();

    public void Dispose() => _guard.Dispose();

    private static (ScrollableMessageBox Box, ScrollableMessageBoxViewModel Vm) Open()
    {
        var vm = new ScrollableMessageBoxViewModel(
            "Import 2 choices? You have choices for 3 NPCs not listed in this file.", "Confirm Import",
            primaryText: KeepOthers, secondaryText: ClearOthers, showCancel: true);
        var box = new ScrollableMessageBox { ViewModel = vm, DataContext = vm };
        return (Show(box), vm);
    }

    [AvaloniaFact]
    public void ButtonsAreOrderedWithKeepAsDefaultAndCancelAsCancel()
    {
        (ScrollableMessageBox box, _) = Open();

        var buttons = Find<Button>(box).Where(b => b.IsVisible).ToList();
        buttons.Select(b => b.Content).Should().Equal(KeepOthers, ClearOthers, "Cancel");
        buttons[0].IsDefault.Should().BeTrue();
        buttons[2].IsCancel.Should().BeTrue();
        box.Close();
    }

    [AvaloniaTheory]
    [InlineData(KeepOthers, true)]
    [InlineData(ClearOthers, false)]
    [InlineData("Cancel", null)]
    public void EachButtonMapsToItsChoice(string button, bool? expected)
    {
        (ScrollableMessageBox box, ScrollableMessageBoxViewModel vm) = Open();

        Press(box, button);

        vm.Result.Should().Be(expected);
        box.Close();
    }

    [AvaloniaFact]
    public void ClosingTheWindowWithoutChoosingIsCancel()
    {
        (ScrollableMessageBox box, ScrollableMessageBoxViewModel vm) = Open();

        box.Close();

        vm.Result.Should().BeNull();
    }
}
