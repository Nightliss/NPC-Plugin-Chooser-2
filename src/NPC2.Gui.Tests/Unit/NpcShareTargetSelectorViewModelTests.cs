using System.Collections.ObjectModel;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// <see cref="NpcShareTargetSelectorViewModel"/>'s filter pass: the appearance's own source NPC is kept
/// out of the pickable list (an NPC shared with itself yields an entry that can never be
/// unshared), and <c>ExclusionNote</c> explains that absence ONLY when the search has narrowed to
/// that NPC alone — otherwise the exclusion is silent.
/// <para>Both VMs are allocated with <see cref="Reflect.Uninitialized{T}"/> and only the fields
/// the filter reads are poked in, so no live game data, DI graph, STA dispatcher or ReactiveUI
/// scheduler is required.</para>
/// </summary>
public class NpcShareTargetSelectorViewModelTests
{
    private static NpcsMenuSelectionViewModel MakeNpc(string display, string editorId, string formKey)
    {
        NpcsMenuSelectionViewModel npc = Reflect.Uninitialized<NpcsMenuSelectionViewModel>();
        Reflect.SetField(npc, "DisplayName", display);
        Reflect.SetField(npc, "NpcEditorId", editorId);
        Reflect.SetField(npc, "NpcFormKeyString", formKey);
        Reflect.SetField(npc, "NpcFormKey", MutagenFixtures.Fk(formKey));
        return npc;
    }

    /// <summary>Builds the selector past its constructor (which wires commands and a throttled
    /// subscription) and drives <c>ApplyFilter</c> directly.</summary>
    private static NpcShareTargetSelectorViewModel MakeSelector(
        List<NpcsMenuSelectionViewModel> pickable, NpcsMenuSelectionViewModel? excluded,
        string searchText, NpcSearchType searchType = NpcSearchType.Name)
    {
        NpcShareTargetSelectorViewModel vm = Reflect.Uninitialized<NpcShareTargetSelectorViewModel>();
        Reflect.SetField(vm, "_allNpcs", pickable);
        Reflect.SetField(vm, "_excludedNpc", excluded);
        Reflect.SetField(vm, "FilteredNpcs", new ObservableCollection<NpcsMenuSelectionViewModel>());
        Reflect.SetField(vm, "ExclusionNote", string.Empty);
        Reflect.SetField(vm, "SearchText", searchText);
        Reflect.SetField(vm, "SearchType", searchType);
        Reflect.InvokeVoid(vm, "ApplyFilter");
        return vm;
    }

    private static readonly NpcsMenuSelectionViewModel Lydia =
        MakeNpc("Lydia", "Lydia", "0A2C94:Skyrim.esm");
    private static readonly NpcsMenuSelectionViewModel Amalee =
        MakeNpc("Amalee", "Amalee3DNPC", "000D01:3DNPC.esp");

    // ---- The exclusion itself -------------------------------------------------------

    [Fact]
    public void ExcludedNpc_IsNotInTheList()
    {
        NpcShareTargetSelectorViewModel vm = MakeSelector(new List<NpcsMenuSelectionViewModel> { Amalee }, Lydia, string.Empty);

        vm.FilteredNpcs.Should().ContainSingle().Which.Should().BeSameAs(Amalee);
    }

    // ---- When the note appears -------------------------------------------------------

    [Fact]
    public void SearchMatchingOnlyTheExcludedNpc_ExplainsWhyTheListIsEmpty()
    {
        NpcShareTargetSelectorViewModel vm = MakeSelector(new List<NpcsMenuSelectionViewModel> { Amalee }, Lydia, "Lydia");

        vm.HasExclusionNote.Should().BeTrue();
        vm.ExclusionNote.Should().Contain("Lydia").And.Contain("cannot be shared with itself");
    }

    [Fact]
    public void SearchMatchingOtherNpcsToo_StaysSilent()
    {
        // "a" matches both Amalee (listed) and Lydia (excluded): the list isn't empty, so there
        // is nothing to explain.
        NpcShareTargetSelectorViewModel vm = MakeSelector(new List<NpcsMenuSelectionViewModel> { Amalee }, Lydia, "a");

        vm.FilteredNpcs.Should().ContainSingle().Which.Should().BeSameAs(Amalee);
        vm.HasExclusionNote.Should().BeFalse();
        vm.ExclusionNote.Should().BeEmpty();
    }

    [Fact]
    public void SearchMatchingNothingAtAll_StaysSilent()
    {
        // An empty list here is the user's own search miss, not the exclusion's doing.
        NpcShareTargetSelectorViewModel vm = MakeSelector(new List<NpcsMenuSelectionViewModel> { Amalee }, Lydia, "Nobody");

        vm.FilteredNpcs.Should().BeEmpty();
        vm.HasExclusionNote.Should().BeFalse();
    }

    [Fact]
    public void NoExclusion_NeverShowsTheNote()
    {
        NpcShareTargetSelectorViewModel vm = MakeSelector(new List<NpcsMenuSelectionViewModel> { Amalee, Lydia }, null, "Lydia");

        vm.FilteredNpcs.Should().ContainSingle().Which.Should().BeSameAs(Lydia);
        vm.HasExclusionNote.Should().BeFalse();
    }

    // ---- The note honours the active search type -------------------------------------

    [Theory]
    [InlineData(NpcSearchType.EditorID, "Lydia")]
    [InlineData(NpcSearchType.FormKey, "0A2C94")]
    public void NoteAppearsForEverySearchType(NpcSearchType searchType, string searchText)
    {
        NpcShareTargetSelectorViewModel vm = MakeSelector(new List<NpcsMenuSelectionViewModel> { Amalee }, Lydia, searchText, searchType);

        vm.FilteredNpcs.Should().BeEmpty();
        vm.HasExclusionNote.Should().BeTrue();
    }

    [Fact]
    public void NoteDoesNotAppear_WhenTheSearchTypeDoesNotMatchTheExcludedNpc()
    {
        // The FormKey search text matches nothing at all, including the excluded NPC.
        NpcShareTargetSelectorViewModel vm = MakeSelector(new List<NpcsMenuSelectionViewModel> { Amalee }, Lydia, "Lydia",
            NpcSearchType.FormKey);

        vm.FilteredNpcs.Should().BeEmpty();
        vm.HasExclusionNote.Should().BeFalse();
    }
}
