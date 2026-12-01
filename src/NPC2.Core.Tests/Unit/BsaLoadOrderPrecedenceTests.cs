using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services;
using NPC2.Core.Services.CharacterViewerHost.Adapters;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Broadcast archive lookup: enumerating every archive that holds a path
/// (<see cref="BsaHandler.LocateAllInBsas"/>) and picking between them by load
/// order (<see cref="NpcChooserBsaProviderAdapter.SelectByLoadOrder"/>).
///
/// <para>What these pin: the broadcast used to stop at the first hit, which made
/// the winner a function of the order mods were INDEXED (i.e. Settings.ModSettings
/// order) rather than of the load order. That is invisible while paths are
/// mod-unique and silently wrong the moment two archives ship the same path.</para>
///
/// <para>An unranked candidate (owner not in the given order) yields null. Since
/// the 2.8.0 engine-order work the broadcast tier passes ENABLED plugins only and
/// treats null as a MISS — an archive no enabled plugin loads is invisible to the
/// game. A mod's own archives resolve through the strict scope chain instead
/// (TryLocateInScopedBsa), which is how a disabled mod's mugshot still renders.</para>
/// </summary>
public class BsaLoadOrderPrecedenceTests
{
    private static readonly ModKey Skyrim = ModKey.FromNameAndExtension("Skyrim.esm");
    private static readonly ModKey EarlyMod = ModKey.FromNameAndExtension("EarlyMod.esp");
    private static readonly ModKey LateMod = ModKey.FromNameAndExtension("LateMod.esp");
    private static readonly ModKey NotInLoadOrder = ModKey.FromNameAndExtension("Disabled.esp");

    private static readonly IReadOnlyList<ModKey> ListedOrder =
        new List<ModKey> { Skyrim, EarlyMod, LateMod };
    private static readonly string[] StringArray = new[] { @"meshes\armor\boots.nif" };

    // ─── SelectByLoadOrder ───────────────────────────────────────────────

    [Fact]
    public void LatestLoadingPluginWinsRegardlessOfCandidateOrder()
    {
        var candidates = new List<(ModKey, string)>
        {
            (LateMod, @"S:\mods\Late\Late.bsa"),
            (Skyrim, @"C:\Game\Data\Skyrim - Meshes0.bsa"),
            (EarlyMod, @"S:\mods\Early\Early.bsa"),
        };

        (ModKey ModKey, string BsaPath, int LoadOrderIndex)? winner = NpcChooserBsaProviderAdapter.SelectByLoadOrder(candidates, ListedOrder);

        winner.Should().NotBeNull();
        winner!.Value.ModKey.Should().Be(LateMod);
        winner.Value.BsaPath.Should().Be(@"S:\mods\Late\Late.bsa");

        // Same set, reversed: the verdict must come from the load order, not
        // from where the candidate happened to sit in the list.
        (ModKey ModKey, string BsaPath, int LoadOrderIndex)? reversed = NpcChooserBsaProviderAdapter.SelectByLoadOrder(
            candidates.AsEnumerable().Reverse().ToList(), ListedOrder);
        reversed!.Value.ModKey.Should().Be(LateMod);
    }

    [Fact]
    public void VanillaLosesToAnyLoadedMod()
    {
        // The case the old first-hit broadcast got wrong most often: vanilla is
        // always indexed early, so it won by default.
        var candidates = new List<(ModKey, string)>
        {
            (Skyrim, @"C:\Game\Data\Skyrim - Meshes0.bsa"),
            (EarlyMod, @"S:\mods\Early\Early.bsa"),
        };

        (ModKey ModKey, string BsaPath, int LoadOrderIndex)? winner = NpcChooserBsaProviderAdapter.SelectByLoadOrder(candidates, ListedOrder);

        winner!.Value.ModKey.Should().Be(EarlyMod);
    }

    [Fact]
    public void CandidatesOutsideTheLoadOrderAreNotRanked()
    {
        var candidates = new List<(ModKey, string)>
        {
            (NotInLoadOrder, @"S:\mods\Disabled\Disabled.bsa"),
            (EarlyMod, @"S:\mods\Early\Early.bsa"),
        };

        (ModKey ModKey, string BsaPath, int LoadOrderIndex)? winner = NpcChooserBsaProviderAdapter.SelectByLoadOrder(candidates, ListedOrder);

        // The disabled mod contributes nothing at runtime, so it cannot outrank
        // a plugin that is actually loaded — even though nothing about its
        // position says otherwise.
        winner!.Value.ModKey.Should().Be(EarlyMod);
    }

    [Fact]
    public void ReturnsNullWhenNoCandidateIsInTheLoadOrder()
    {
        var candidates = new List<(ModKey, string)>
        {
            (NotInLoadOrder, @"S:\mods\Disabled\Disabled.bsa"),
        };

        // Null = no rankable candidate. The broadcast tier (fed enabled plugins
        // only) treats this as a miss — the game would not load that archive;
        // a mod's own archives are the scope chain's job, not the broadcast's.
        NpcChooserBsaProviderAdapter.SelectByLoadOrder(candidates, ListedOrder)
            .Should().BeNull();
    }

    [Fact]
    public void SamePluginTwoArchivesKeepsTheFirstEnumerated()
    {
        // Load order cannot separate two archives owned by one plugin, so the
        // selection must be stable rather than arbitrary between runs.
        var candidates = new List<(ModKey, string)>
        {
            (LateMod, @"S:\mods\Late\Late - Textures.bsa"),
            (LateMod, @"S:\mods\Late\Late.bsa"),
        };

        (ModKey ModKey, string BsaPath, int LoadOrderIndex)? winner = NpcChooserBsaProviderAdapter.SelectByLoadOrder(candidates, ListedOrder);

        winner!.Value.BsaPath.Should().Be(@"S:\mods\Late\Late - Textures.bsa");
    }

    [Fact]
    public void EmptyInputsAreNull()
    {
        NpcChooserBsaProviderAdapter.SelectByLoadOrder(
            Array.Empty<(ModKey, string)>(), ListedOrder).Should().BeNull();

        // An unresolved environment yields an empty load order; that must read
        // as "cannot rank", not as an exception.
        NpcChooserBsaProviderAdapter.SelectByLoadOrder(
            new List<(ModKey, string)> { (EarlyMod, "x.bsa") },
            Array.Empty<ModKey>()).Should().BeNull();
    }

    // ─── LocateAllInBsas ─────────────────────────────────────────────────

    private static BsaHandler HandlerWith(
        params (ModKey Key, string BsaPath, string[] Files)[] archives)
    {
        var contents = new Dictionary<ModKey, Dictionary<string, HashSet<string>>>();
        foreach ((ModKey key, string? bsaPath, string[]? files) in archives)
        {
            if (!contents.TryGetValue(key, out Dictionary<string, HashSet<string>>? byArchive))
            {
                byArchive = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                contents[key] = byArchive;
            }
            // Mirrors the real index: OrdinalIgnoreCase, backslash separators.
            byArchive[bsaPath] = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        }

        BsaHandler handler = Reflect.Uninitialized<BsaHandler>();
        Reflect.SetField(handler, "_bsaContents", contents);
        Reflect.SetField(handler, "_bsaContentsLock", new object());
        return handler;
    }

    private static readonly string[] Arr166 = { @"meshes\armor\boots.nif", @"meshes\other.nif" };
    private static readonly string[] Arr167 = { @"meshes\unrelated.nif" };
    [Fact]
    public void LocateAllReturnsEveryArchiveHoldingThePath()
    {
        BsaHandler handler = HandlerWith(
            (Skyrim, @"C:\Game\Data\Skyrim - Meshes0.bsa", StringArray),
            (EarlyMod, @"S:\mods\Early\Early.bsa", Arr166),
            (LateMod, @"S:\mods\Late\Late.bsa", Arr167));

        IReadOnlyList<(ModKey ModKey, string BsaPath)> matches = handler.LocateAllInBsas(@"meshes\armor\boots.nif");

        // The whole point of the method: the first-hit overloads would have
        // returned one of these and hidden the conflict entirely.
        matches.Select(m => m.ModKey).Should().BeEquivalentTo(new[] { Skyrim, EarlyMod });
    }

    private static readonly string[] Arr180 = { @"MESHES\Armor\BOOTS.NIF" };
    [Fact]
    public void LocateAllMatchesCaseInsensitivelyAndNormalizesSlashes()
    {
        BsaHandler handler = HandlerWith(
            (EarlyMod, @"S:\mods\Early\Early.bsa", Arr180));

        // Callers pass renderer-style forward slashes and arbitrary casing; the
        // index stores backslashes. Both have to be reconciled here or the
        // fallback misses files that are demonstrably present.
        handler.LocateAllInBsas("meshes/armor/boots.nif").Should().HaveCount(1);
        handler.LocateAllInBsas(@"meshes\armor\boots.nif").Should().HaveCount(1);
    }

    private static readonly string[] Arr195 = { @"meshes\robe.nif" };
    private static readonly string[] Arr196 = { @"textures\robe.dds" };
    [Fact]
    public void LocateAllSurfacesBothArchivesOfOneMod()
    {
        // Divine Elegance's shape: meshes in one archive, textures in another,
        // both owned by the same plugin.
        BsaHandler handler = HandlerWith(
            (EarlyMod, @"S:\mods\Early\Early.bsa", Arr195),
            (EarlyMod, @"S:\mods\Early\Early - Textures.bsa", Arr196));

        handler.LocateAllInBsas(@"meshes\robe.nif").Single().BsaPath
            .Should().Be(@"S:\mods\Early\Early.bsa");
        handler.LocateAllInBsas(@"textures\robe.dds").Single().BsaPath
            .Should().Be(@"S:\mods\Early\Early - Textures.bsa");
    }

    private static readonly string[] Arr208 = { @"meshes\robe.nif" };
    [Fact]
    public void LocateAllReturnsEmptyForAnUnknownPath()
    {
        BsaHandler handler = HandlerWith(
            (EarlyMod, @"S:\mods\Early\Early.bsa", Arr208));

        handler.LocateAllInBsas(@"meshes\nothing.nif").Should().BeEmpty();
    }
}
