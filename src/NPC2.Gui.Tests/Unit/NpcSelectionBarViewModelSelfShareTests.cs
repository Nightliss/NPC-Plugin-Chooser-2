using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// <see cref="NpcSelectionBarViewModel.AddGuestAppearance"/> — the single funnel every share path
/// (share dialog, favorites, profile import, randomizer) goes through. Its job here is the
/// self-share guard: an NPC shared with ITSELF produces a guest entry indistinguishable from
/// the NPC's own native appearance, so the resulting tile is built with
/// <c>IsGuestAppearance == false</c>, never offers "Unshare from this NPC", and the entry can
/// never be removed. The VM is allocated with <see cref="Reflect.Uninitialized{T}"/> with only
/// the fields this path reads poked in (<c>_settings</c>, <c>_consistencyProvider</c>);
/// <c>SelectedNpc</c> stays null so no view refresh is attempted. No STA / game install needed.
/// </summary>
public class NpcSelectionBarViewModelSelfShareTests
{
    private static readonly FormKey Npc = MutagenFixtures.Fk("000801:Skyrim.esm");
    private static readonly FormKey OtherNpc = MutagenFixtures.Fk("000802:Skyrim.esm");

    private const string Mod = "Chooey's Replacer";

    private static NpcSelectionBarViewModel MakeBar(Settings settings)
    {
        NpcSelectionBarViewModel bar = Reflect.Uninitialized<NpcSelectionBarViewModel>();
        Reflect.SetField(bar, "_settings", settings);
        Reflect.SetField(bar, "_consistencyProvider",
            new NpcConsistencyProvider(settings, new Lazy<ISettingsSaveRequester>(() => null!)));
        return bar;
    }

    [Fact]
    public void SelfShare_IsNotPersisted()
    {
        var s = new Settings();
        NpcSelectionBarViewModel bar = MakeBar(s);

        bar.AddGuestAppearance(Npc, Mod, Npc, "Lydia");

        s.GuestAppearances.Should().BeEmpty(
            "an NPC shared with itself yields an entry that can never be unshared");
    }

    [Fact]
    public void SelfShare_DoesNotCreateAnEmptyTargetEntry()
    {
        var s = new Settings();
        NpcSelectionBarViewModel bar = MakeBar(s);

        bar.AddGuestAppearance(Npc, Mod, Npc, "Lydia");

        // The guard returns before the target's set is created, so no stray empty key is left
        // behind for later readers to iterate.
        s.GuestAppearances.Should().NotContainKey(Npc);
    }

    [Fact]
    public void SelfShare_LeavesExistingSharesForTheSameNpcIntact()
    {
        var s = new Settings();
        NpcSelectionBarViewModel bar = MakeBar(s);
        bar.AddGuestAppearance(Npc, Mod, OtherNpc, "Amalee");

        bar.AddGuestAppearance(Npc, Mod, Npc, "Lydia");

        s.GuestAppearances[Npc].Should().ContainSingle()
            .Which.Should().Be((Mod, OtherNpc, "Amalee"));
    }

    [Fact]
    public void CrossNpcShare_IsStillPersisted()
    {
        var s = new Settings();
        NpcSelectionBarViewModel bar = MakeBar(s);

        bar.AddGuestAppearance(Npc, Mod, OtherNpc, "Amalee");

        s.GuestAppearances[Npc].Should().ContainSingle()
            .Which.Should().Be((Mod, OtherNpc, "Amalee"));
    }
}
