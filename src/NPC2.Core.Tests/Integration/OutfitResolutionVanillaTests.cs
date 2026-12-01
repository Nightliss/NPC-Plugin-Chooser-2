using Autofac;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services.ModIssues;
using NPC2.Core.Tests.GoldenOutput;
using SkyRender.Character;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Core.Tests.Integration;

/// <summary>
/// The outfit walk against vanilla Skyrim.esm, for the female Sons of Skyrim guard of the in-game outfit tests of 2026-10-29.
/// <c>GuardSonsOutfit</c> is a Use All list of two <c>ArmorStormcloakSet</c>s (each with a plain helmet list:
/// hide, scaled, full) and four <c>ArmorStormcloakSetHelmetFullFace</c>s (full helmet). Every spawn carries the
/// full helmet; the preview used to draw the hide helmet AND the full helmet, and drew no boots on a female
/// soldier (<c>StormCloakBootsAA</c> has only a male model). Skips without the golden game environment.
/// </summary>
[Collection(StaticStateGroup.Name)]
public class OutfitResolutionVanillaTests(GoldenEnvFixture fixture, ITestOutputHelper output) : IClassFixture<GoldenEnvFixture>
{
    private static readonly FormKey FemaleSonsGuard = FormKey.Factory("0AA922:Skyrim.esm");
    private static readonly FormKey SonsCommander = FormKey.Factory("0EA32C:Skyrim.esm");


    [Fact]
    public void GuardSonsOutfitDrawsBootsOnAFemaleSoldierAndOnlyTheFullHelmet()
    {
        if (!fixture.Available)
        {
            output.WriteLine("SKIP: " + fixture.SkipReason);
            return;
        }

        using IContainer container = CliComposition.Build(new Settings(), fixture.Env!.Provider, new ConsolePatchHost(verbose: false, strict: false));
        NpcMeshResolver resolver = container.Resolve<NpcMeshResolver>();

        IReadOnlyList<MeshOverride> overrides = resolver.ResolveAttireMeshOverrides(
            FemaleSonsGuard, null, includeDefaultOutfit: true, includeHeadgear: true);
        foreach (MeshOverride o in overrides)
        {
            output.WriteLine($"{FemaleSonsGuard}: {o.Kind} slots={o.BipedSlots} {o.MeshPath}");
        }

        var paths = overrides.Select(o => o.MeshPath).ToList();
        paths.Should().Contain(p => p.EndsWith(@"StormCloaks\BootsM_1.nif", StringComparison.OrdinalIgnoreCase),
            "every spawn wears ArmorStormcloakBoots, female ones the male model");
        paths.Should().NotContain(p => p.Contains(@"Armor\Hide\", StringComparison.OrdinalIgnoreCase),
            "the always-carried full helmet takes slot 31 from the rolled hide/scaled helmet");
        overrides.Where(o => o.Kind == MeshOverrideKind.Headgear).Should().ContainSingle()
            .Which.MeshPath.Should().Contain(@"StormCloaks\Helm");
    }

    [Fact]
    public void CommanderWhoseTraitsChainEndsInALeveledNpcDrawsNoMeshes()
    {
        if (!fixture.Available)
        {
            output.WriteLine("SKIP: " + fixture.SkipReason);
            return;
        }

        using IContainer container = CliComposition.Build(new Settings(), fixture.Env!.Provider, new ConsolePatchHost(verbose: false, strict: false));

        container.Resolve<NpcMeshResolver>().ResolveAttireMeshOverrides(SonsCommander, null, includeDefaultOutfit: true, includeHeadgear: true)
            .Should().BeEmpty("the Traits chain ends in a Leveled NPC, whose appearance is not fixed, so the NPC keeps its placeholder FoxRace");
    }
}
