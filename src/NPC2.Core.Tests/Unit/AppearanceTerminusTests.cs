using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <see cref="Auxilliary.TryResolveAppearanceTerminus"/> — separates the three outcomes of walking
/// an NPC's Traits template chain, which the FaceGen ladder needs because only one of them
/// (a genuinely broken chain) should stop a patch.
///
/// <para>The walk starts from the donor RECORD rather than re-resolving its FormKey, and that is
/// the subtle part: the record the user selected and the load order's winning override can
/// disagree about whether an NPC inherits at all. A first measurement pass misreported 18 healthy
/// NPCs as unfollowable for exactly that reason.</para>
/// </summary>
public class AppearanceTerminusTests
{
    /// <summary>Resolver over an explicit record set — nothing else resolves, which is how a
    /// dangling link is modelled.</summary>
    private static Func<FormKey, INpcGetter?> Resolver(params INpcGetter[] known)
    {
        Dictionary<FormKey, INpcGetter> map = known.ToDictionary(n => n.FormKey, n => n);
        return fk => map.TryGetValue(fk, out INpcGetter? n) ? n : null;
    }




    [Fact]
    public void WalkStartsFromTheDonorRecordNotTheResolvedWinner()
    {
        // The regression this class exists for. The resolver stands in for the load order, whose
        // version of the donor does NOT inherit; the selected record does. Re-resolving the donor's
        // FormKey would start the walk at the non-inheriting winner, terminate immediately, and
        // report the chain unfollowable — even though it is one clean hop.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc target = MutagenFixtures.NewNpc(mod, "Target");
        Npc donorAsSelected = MutagenFixtures.NewNpc(mod, "Donor", traitsTemplate: true, template: target);

        // Stands in for the load order's winning override of the donor: same NPC, but it does not
        // inherit. Resolving the donor's FormKey yields THIS, not the record the user selected.
        Npc winningVersion = MutagenFixtures.NewNpc(MutagenFixtures.NewMod("Winner.esp"), "DonorAsWinner");

        var map = new Dictionary<FormKey, INpcGetter>
        {
            [donorAsSelected.FormKey] = winningVersion,
            [target.FormKey] = target,
        };

        FaceGenChainStatus status = Auxilliary.TryResolveAppearanceTerminus(
            donorAsSelected, fk => map.TryGetValue(fk, out INpcGetter? n) ? n : null, out FormKey terminus);

        status.Should().Be(FaceGenChainStatus.Resolved);
        terminus.Should().Be(target.FormKey);
    }


    [Fact]
    public void LeveledLinkIsRecognisedAndIsNotAFailure()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc listStandIn = MutagenFixtures.NewNpc(mod, "PretendLeveledList");
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor", traitsTemplate: true, template: listStandIn);

        FaceGenChainStatus status = Auxilliary.TryResolveAppearanceTerminus(
            donor, Resolver(donor), out FormKey terminus,
            isLeveledNpc: fk => fk.Equals(listStandIn.FormKey));

        status.Should().Be(FaceGenChainStatus.LeveledTerminus);
        terminus.Should().Be(donor.FormKey);
    }


    [Fact]
    public void TraceRecordsEachHopAndTheOutcome()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc target = MutagenFixtures.NewNpc(mod, "Target");
        Npc donor = MutagenFixtures.NewNpc(mod, "Donor", traitsTemplate: true, template: target);

        var hops = new List<string>();
        Auxilliary.TryResolveAppearanceTerminus(
            donor, Resolver(donor, target), out _, trace: hops.Add);

        hops.Should().HaveCount(2);
        hops[0].Should().Contain(target.FormKey.ToString());
        hops[1].Should().StartWith("terminus");
    }
}
