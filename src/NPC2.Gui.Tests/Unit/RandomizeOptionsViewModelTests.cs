using System.Reactive.Linq;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class RandomizeOptionsViewModelTests
{
    private static RandomizeOptionsViewModel Make(params string[] mods) => new(mods, () => Task.CompletedTask, new RecordingDialogService());

    [Fact]
    public void CtorDedupsSortsAndDropsBlankModNames()
    {
        using RandomizeOptionsViewModel vm = Make("Zeta", "alpha", "ALPHA", "  ", "", "Beta", null!);

        // FilteredMods mirrors _allMods initially: distinct (case-insensitive), blanks dropped, sorted.
        vm.FilteredMods.Select(m => m.DisplayName).Should().Equal("alpha", "Beta", "Zeta");
    }

    [Fact]
    public void CtorHasSpecDefaults()
    {
        using RandomizeOptionsViewModel vm = Make("A");

        vm.Scope.Should().Be(RandomizeScope.VisibleNpcs);
        vm.AllowBaseMod.Should().BeFalse();
        vm.AllowSingleOptionNpcs.Should().BeFalse();
        vm.ForceSharedAppearance.Should().BeTrue();
        vm.AllowSharedAppearance.Should().BeFalse();
        vm.AppearanceSource.Should().Be(RandomizeAppearanceSource.ModsAndFavorites);
        vm.AvailableAppearanceSources.Should().HaveCount(3);
        vm.Confirmed.Should().BeFalse();
    }

    [Fact]
    public void GetSelectedModNamesReturnsCheckedModsCaseInsensitively()
    {
        using RandomizeOptionsViewModel vm = Make("Apachii", "KS Hair", "SG Brows");

        vm.FilteredMods.Single(m => m.DisplayName == "Apachii").IsSelected = true;
        vm.FilteredMods.Single(m => m.DisplayName == "SG Brows").IsSelected = true;

        HashSet<string> names = vm.GetSelectedModNames();
        names.Should().HaveCount(2).And.Contain("Apachii").And.Contain("SG Brows");
        names.Contains("apachii").Should().BeTrue("the set is OrdinalIgnoreCase");
    }

    [Fact]
    public async Task SelectAllCommandThenSelectNoneCommandToggleEveryMod()
    {
        using RandomizeOptionsViewModel vm = Make("A", "B", "C");

        await vm.SelectAllCommand.Execute();
        vm.GetSelectedModNames().Should().HaveCount(3);

        await vm.SelectNoneCommand.Execute();
        vm.GetSelectedModNames().Should().BeEmpty();
    }

    [Fact]
    public async Task SelectVisibleCommandOnlySelectsFilteredMods()
    {
        using RandomizeOptionsViewModel vm = Make("Apachii", "Apachii Female", "KS Hair");

        // Narrow the visible set, then select-visible should only check the filtered rows.
        vm.ModFilterText = "apachii";
        Reflect.InvokeVoid(vm, "ApplyModFilter");
        vm.FilteredMods.Select(m => m.DisplayName).Should().Equal("Apachii", "Apachii Female");

        await vm.SelectVisibleCommand.Execute();
        vm.GetSelectedModNames().Should().HaveCount(2).And.Contain("Apachii").And.Contain("Apachii Female");
    }

    [Fact]
    public async Task ClearRandomizedNpcsCommandInvokesSuppliedAction()
    {
        int calls = 0;
        using var vm = new RandomizeOptionsViewModel(new List<string> { "A" }, () => { calls++; return Task.CompletedTask; }, new RecordingDialogService());

        await vm.ClearRandomizedNpcsCommand.Execute();
        calls.Should().Be(1);
    }

    [Fact]
    public void ApplyModFilterPreservesSelectionStateWhenFilterClears()
    {
        using RandomizeOptionsViewModel vm = Make("Apachii", "KS Hair");

        vm.FilteredMods.Single(m => m.DisplayName == "Apachii").IsSelected = true;

        vm.ModFilterText = "KS";
        Reflect.InvokeVoid(vm, "ApplyModFilter");
        vm.FilteredMods.Select(m => m.DisplayName).Should().ContainSingle().Which.Should().Be("KS Hair");

        // Clearing the filter brings Apachii back with its check intact (same VM instances).
        vm.ModFilterText = "";
        Reflect.InvokeVoid(vm, "ApplyModFilter");
        vm.FilteredMods.Single(m => m.DisplayName == "Apachii").IsSelected.Should().BeTrue();
    }

    [Fact]
    public void AppearanceSourceOptionToStringIsDisplayAndValueEquality()
    {
        var a = new AppearanceSourceOption("Mods and Favorites", RandomizeAppearanceSource.ModsAndFavorites);
        var b = new AppearanceSourceOption("Mods and Favorites", RandomizeAppearanceSource.ModsAndFavorites);
        a.ToString().Should().Be("Mods and Favorites");
        a.Should().Be(b);
    }

    [Fact]
    public void SelectableModSettingViewModelCtorStoresNameAndSelection()
    {
        var m = new SelectableModSettingViewModel("Apachii", isSelected: true);
        m.DisplayName.Should().Be("Apachii");
        m.IsSelected.Should().BeTrue();
        new SelectableModSettingViewModel("X").IsSelected.Should().BeFalse();
    }

    [Fact]
    public async Task OkCommandConfirmsAndRequestsClose()
    {
        using RandomizeOptionsViewModel vm = Make("A");
        int closes = 0;
        vm.RequestClose += () => closes++;

        await vm.OkCommand.Execute();

        vm.Confirmed.Should().BeTrue();
        closes.Should().Be(1);
    }

    [Fact]
    public async Task CancelCommandAfterOkClearsConfirmedAndRequestsClose()
    {
        using RandomizeOptionsViewModel vm = Make("A");
        int closes = 0;
        vm.RequestClose += () => closes++;

        await vm.OkCommand.Execute();
        await vm.CancelCommand.Execute();

        vm.Confirmed.Should().BeFalse();
        closes.Should().Be(2);
    }
}
