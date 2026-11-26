using System.Collections.ObjectModel;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Harness;

/// <summary>
/// Ordering helpers that stayed on <see cref="ModsViewModel"/> (<c>SortVMsInPlace</c>). The
/// constructor is heavy, so the VM and its <see cref="ModSettingViewModel"/> inputs are allocated with
/// <see cref="Reflect.Uninitialized{T}"/> and only the fields the helpers read are poked in; ReactiveUI.Fody
/// renames each <c>[Reactive]</c> backing field with a <c>$</c> prefix.
/// </summary>
public class ModsViewModelPureTests
{
    // ------------------------------------------------------------------
    // Construction helpers (no production-code constructor invoked)
    // ------------------------------------------------------------------

    private static ModsViewModel MakeVm(Settings? settings = null, List<ModSettingViewModel>? internalList = null)
    {
        ModsViewModel vm = Reflect.Uninitialized<ModsViewModel>();
        Reflect.SetField(vm, "_settings", settings ?? new Settings());
        Reflect.SetField(vm, "_allModSettingsInternal", internalList ?? new List<ModSettingViewModel>());
        return vm;
    }

    /// <summary>
    /// Allocates a <see cref="ModSettingViewModel"/> without its heavy ctor and seeds only the
    /// fields the ModsViewModel list helpers read: DisplayName, the two collections, and the
    /// mugshot-only flag. Backing-field names match the compiled assembly (Fody '$' prefix
    /// for [Reactive] props; 'k__BackingField' for the plain bool).
    /// </summary>
    private static ModSettingViewModel MakeModSetting(
        string displayName,
        IEnumerable<string>? folderPaths = null,
        IEnumerable<ModKey>? modKeys = null,
        bool isMugshotOnly = false)
    {
        ModSettingViewModel ms = Reflect.Uninitialized<ModSettingViewModel>();
        Reflect.SetField(ms, "$DisplayName", displayName);
        Reflect.SetField(ms, "$CorrespondingFolderPaths",
            new ObservableCollection<string>(folderPaths ?? Enumerable.Empty<string>()));
        Reflect.SetField(ms, "$CorrespondingModKeys",
            new ObservableCollection<ModKey>(modKeys ?? Enumerable.Empty<ModKey>()));
        Reflect.SetField(ms, "<IsMugshotOnlyEntry>k__BackingField", isMugshotOnly);
        return ms;
    }

    // ==================================================================
    // SortVMsInPlace
    // ==================================================================

    [Fact]
    public void SortVMsInPlace_ReordersInternalList_WithReservedPinning()
    {
        var internalList = new List<ModSettingViewModel>
        {
            MakeModSetting("Yankee"),
            MakeModSetting(ModsViewModel.CreationClubModsettingName),
            MakeModSetting("Echo"),
            MakeModSetting(ModsViewModel.BaseGameModSettingName),
            MakeModSetting("alpha"),
        };
        ModsViewModel vm = MakeVm(internalList: internalList);

        vm.SortVMsInPlace();

        List<ModSettingViewModel> result = Reflect.GetField<List<ModSettingViewModel>>(vm, "_allModSettingsInternal");
        result.Select(x => x.DisplayName).Should()
            .Equal(ModsViewModel.BaseGameModSettingName, ModsViewModel.CreationClubModsettingName, "alpha", "Echo", "Yankee");
        // AllModSettings is the public read-only view over the same backing list.
        vm.AllModSettings.Select(x => x.DisplayName).Should()
            .Equal(ModsViewModel.BaseGameModSettingName, ModsViewModel.CreationClubModsettingName, "alpha", "Echo", "Yankee");
    }

    [Fact]
    public void SortVMsInPlace_PreservesElementIdentity()
    {
        ModSettingViewModel keep = MakeModSetting("Middle");
        var internalList = new List<ModSettingViewModel>
        {
            MakeModSetting("Zulu"),
            keep,
            MakeModSetting("Alpha"),
        };
        ModsViewModel vm = MakeVm(internalList: internalList);

        vm.SortVMsInPlace();

        List<ModSettingViewModel> result = Reflect.GetField<List<ModSettingViewModel>>(vm, "_allModSettingsInternal");
        result.Should().Contain(keep);
        result.Single(x => x.DisplayName == "Middle").Should().BeSameAs(keep);
    }
}
