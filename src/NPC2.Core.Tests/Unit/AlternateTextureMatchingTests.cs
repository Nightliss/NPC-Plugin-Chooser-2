using FluentAssertions;
using SkyRender.Character;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Pins the AlternateTextures (MODS) shape-matching contract the renderer uses
/// (SkyRender.Character.AlternateTextureMatching): 3D Name first, and only
/// entries whose name matches NO shape of the mesh fall back to 3D-Index
/// matching. Name-only matching silently lost variants on BodySlide-rebuilt
/// meshes (renamed shapes → "black skirt" that renders fine in game/CK, which
/// key on the index); index-primary matching would mis-target shapes in
/// block-resorted files (an [Index == 1] entry whose named shape is the third
/// geometry in the file). The two failure modes are disjoint — renamers keep
/// order, re-sorters keep names — so name-first + dangling-only index fallback
/// covers both.
/// </summary>
public class AlternateTextureMatchingTests
{
    private static AlternateTextureSpec Spec(string name, int idx, params (int Slot, string Path)[] slots)
        => new()
        {
            ShapeName = name,
            ShapeIndex = idx,
            Textures = slots.ToDictionary(s => s.Slot, s => s.Path),
        };

    private static Dictionary<int, string>? Match(
        IReadOnlyList<AlternateTextureSpec> specs, IEnumerable<string> shapeNames,
        string shapeName, int shapeOrdinal,
        ISet<AlternateTextureSpec>? consumed = null,
        ICollection<AlternateTextureSpec>? viaIndex = null)
    {
        List<AlternateTextureSpec> pool = AlternateTextureMatching.DanglingNameEntries(specs, shapeNames);
        return AlternateTextureMatching.MatchForShape(
            specs, pool, shapeName, shapeOrdinal, consumed, viaIndex);
    }

    private static readonly string[] Arr49 = { "Skirt.001:001" };
    [Fact]
    public void NameMatchAppliesAndIgnoresIndex()
    {
        // Index deliberately points at a different ordinal — name wins.
        AlternateTextureSpec spec = Spec("Skirt.001:001", 5, (0, "textures\\white_d.dds"));
        AlternateTextureSpec[] specs = new[] { spec };
        var consumed = new HashSet<AlternateTextureSpec>();
        var viaIndex = new List<AlternateTextureSpec>();

        Dictionary<int, string>? result = Match(specs, Arr49, "Skirt.001:001", 0, consumed, viaIndex);

        result.Should().NotBeNull();
        result![0].Should().Be("textures\\white_d.dds");
        consumed.Should().ContainSingle().Which.Should().BeSameAs(spec);
        viaIndex.Should().BeEmpty();
    }

    private static readonly string[] Arr62 = { "Skirt.001:001" };
    [Fact]
    public void NameMatchIsCaseInsensitive()
    {
        AlternateTextureSpec[] specs = new[] { Spec("SKIRT.001:001", 0, (0, "textures\\white_d.dds")) };

        Dictionary<int, string>? result = Match(specs, Arr62, "Skirt.001:001", 0);

        result.Should().NotBeNull();
    }

    [Fact]
    public void BodySlideRenameAppliesByIndexFallback()
    {
        // The field case: record authored against shape "Skirt.001:001" at
        // index 0; BodySlide output renamed it "SKiRt1.001" but kept order.
        AlternateTextureSpec spec = Spec("Skirt.001:001", 0, (0, "textures\\skirtw_d.dds"), (1, "textures\\skirtw_n.dds"));
        AlternateTextureSpec[] specs = new[] { spec };
        string[] shapeNames = new[] { "SKiRt1.001", "Virtual.Body.1", "VirtualGround" };
        var consumed = new HashSet<AlternateTextureSpec>();
        var viaIndex = new List<AlternateTextureSpec>();

        Dictionary<int, string>? skirt = Match(specs, shapeNames, "SKiRt1.001", 0, consumed, viaIndex);
        Dictionary<int, string>? body = Match(specs, shapeNames, "Virtual.Body.1", 1, consumed);
        Dictionary<int, string>? ground = Match(specs, shapeNames, "VirtualGround", 2, consumed);

        skirt.Should().NotBeNull();
        skirt![0].Should().Be("textures\\skirtw_d.dds");
        skirt[1].Should().Be("textures\\skirtw_n.dds");
        body.Should().BeNull();
        ground.Should().BeNull();
        consumed.Should().ContainSingle().Which.Should().BeSameAs(spec);
        viaIndex.Should().ContainSingle().Which.Should().BeSameAs(spec);
    }

    [Fact]
    public void EntryNamedElsewhereNeverIndexHijacksAnotherShape()
    {
        // Block-resorted file: the entry's index (0) no longer lines up with
        // its named shape "B" (now ordinal 2). The name still binds to B; the
        // stale index must NOT drag the texture onto shape "A" at ordinal 0.
        AlternateTextureSpec spec = Spec("B", 0, (0, "textures\\b_d.dds"));
        AlternateTextureSpec[] specs = new[] { spec };
        string[] shapeNames = new[] { "A", "B" };

        Dictionary<int, string>? a = Match(specs, shapeNames, "A", 0);
        Dictionary<int, string>? b = Match(specs, shapeNames, "B", 2);

        a.Should().BeNull();
        b.Should().NotBeNull();
        b![0].Should().Be("textures\\b_d.dds");
    }

    [Fact]
    public void UnmatchedEntryStaysUnconsumed()
    {
        // Neither the name nor the index binds to any shape — the caller reads
        // this back from `consumed` to log the dangling entry.
        AlternateTextureSpec spec = Spec("Ghost", 9, (0, "textures\\ghost_d.dds"));
        AlternateTextureSpec[] specs = new[] { spec };
        string[] shapeNames = new[] { "A", "B" };
        var consumed = new HashSet<AlternateTextureSpec>();

        Match(specs, shapeNames, "A", 0, consumed).Should().BeNull();
        Match(specs, shapeNames, "B", 1, consumed).Should().BeNull();
        consumed.Should().BeEmpty();
    }

    private static readonly string[] Arr132 = { "Coat" };
    [Fact]
    public void LaterEntryWinsPerSlotOnTheSameShape()
    {
        AlternateTextureSpec first = Spec("Coat", 0, (0, "textures\\blue_d.dds"), (1, "textures\\coat_n.dds"));
        AlternateTextureSpec second = Spec("Coat", 0, (0, "textures\\red_d.dds"));
        AlternateTextureSpec[] specs = new[] { first, second };
        var consumed = new HashSet<AlternateTextureSpec>();

        Dictionary<int, string>? result = Match(specs, Arr132, "Coat", 0, consumed);

        result.Should().NotBeNull();
        result![0].Should().Be("textures\\red_d.dds", "the later duplicate entry wins per slot");
        result[1].Should().Be("textures\\coat_n.dds", "slots the later entry doesn't set survive");
        consumed.Should().HaveCount(2);
    }

    [Fact]
    public void UnnamedEntryMatchesByIndexOnly()
    {
        AlternateTextureSpec[] specs = new[] { Spec("", 1, (0, "textures\\x_d.dds")) };
        string[] shapeNames = new[] { "A", "B" };

        Match(specs, shapeNames, "A", 0).Should().BeNull();
        Match(specs, shapeNames, "B", 1).Should().NotBeNull();
    }

    private static readonly string[] Arr157 = { "A" };
    private static readonly string[] Arr158 = { "A" };
    [Fact]
    public void UnknownOrdinalOrIndexNeverMatchesByIndex()
    {
        // ShapeOrdinal -1 = shape built outside the indexed path; index -1 =
        // record didn't carry one. Neither side may index-match.
        AlternateTextureSpec[] specs = new[] { Spec("Ghost", -1, (0, "textures\\x_d.dds")) };

        Match(specs, Arr157, "A", -1).Should().BeNull();
        Match(specs, Arr158, "A", 0).Should().BeNull();
    }

    // ---- Duplicate shape names (AUD-7) ------------------------------------------------------
    //
    // A name match is one-to-many when a mesh has two shapes with the same name, and the engine
    // gives the entry to exactly one of them — it keys on the 3D Index. (Evidence for "the engine
    // keys on the index" is the BodySlide rename A/B in the class doc: a renamed shape still
    // rendered its variant in game and the CK with the name matching nothing. That an entry
    // therefore lands on ONE of several namesakes is an inference from it, not a separate
    // measurement — no NIF with duplicate names plus AlternateTextures has been tested in game.)
    //
    // So the index only breaks the tie when it actually picks out one of the same-named shapes.
    // When it matches none of them, every namesake keeps the entry: that is the block-re-sort
    // desync, where the index is the unreliable field, and an entry bound to nothing would be a
    // worse outcome than one bound twice.

    /// <summary>The mesh as the renderer sees it after building: name plus the shape's NIF-space
    /// ordinal. Every shape survives here, so position == ordinal — see
    /// <see cref="MatchWithBuiltShapes"/> for the case where they diverge.</summary>
    private static Dictionary<int, string>? MatchWithDuplicates(
        IReadOnlyList<AlternateTextureSpec> specs, IReadOnlyList<string> shapeNames,
        string shapeName, int shapeOrdinal,
        ICollection<AlternateTextureSpec>? skippedByAmbiguity = null)
        => MatchWithBuiltShapes(specs, shapeNames.Select((n, i) => (n, i)).ToList(),
            shapeName, shapeOrdinal, skippedByAmbiguity);

    /// <summary>As above, but the caller states each built shape's ordinal explicitly — which is
    /// what the renderer does, because the built list is not the NIF's shape list.</summary>
    private static Dictionary<int, string>? MatchWithBuiltShapes(
        IReadOnlyList<AlternateTextureSpec> specs, IReadOnlyList<(string Name, int Ordinal)> built,
        string shapeName, int shapeOrdinal,
        ICollection<AlternateTextureSpec>? skippedByAmbiguity = null)
    {
        List<AlternateTextureSpec> pool = AlternateTextureMatching.DanglingNameEntries(specs, built.Select(b => b.Name));
        Dictionary<string, List<int>>? byName = AlternateTextureMatching.BuildShapeOrdinalsByName(built);
        return AlternateTextureMatching.MatchForShape(
            specs, pool, shapeName, shapeOrdinal, null, null, byName, skippedByAmbiguity);
    }

    [Fact]
    public void BuildShapeOrdinalsByNameIsNullWhenNothingIsDuplicated()
    {
        // Null is the "no ambiguity" signal, so a normal mesh provably cannot reach the
        // disambiguation branch at all.
        AlternateTextureMatching.BuildShapeOrdinalsByName(
            new[] { ("A", 0), ("B", 1), ("C", 2) }).Should().BeNull();
        AlternateTextureMatching.BuildShapeOrdinalsByName(
            System.Array.Empty<(string, int)>()).Should().BeNull();
    }

    [Fact]
    public void BuildShapeOrdinalsByNameKeepsOnlyTheDuplicatedNames()
    {
        Dictionary<string, List<int>>? byName = AlternateTextureMatching.BuildShapeOrdinalsByName(
            new[] { ("A", 0), ("B", 1), ("A", 2), ("C", 3) });

        byName.Should().NotBeNull();
        byName!.Keys.Should().Equal("A");
        byName["A"].Should().Equal(0, 2);
    }

    private static readonly int[] Arr229 = { 1, 2 };
    [Fact]
    public void BuildShapeOrdinalsByNameRecordsTheGivenOrdinalsNotListPositions()
    {
        // The built list is not the NIF's shape list: the biped-slot filter drops shapes and a
        // shape can fail to build, so position 0 here is NIF ordinal 1. The map has to carry the
        // NIF ordinals, because that is the space the record's 3D Index lives in.
        Dictionary<string, List<int>>? byName = AlternateTextureMatching.BuildShapeOrdinalsByName(
            new[] { ("Skirt", 1), ("Skirt", 2) });

        byName!["Skirt"].Should().Equal(Arr229,
            "shape 0 was skipped before the build, which does not renumber the shapes after it");
    }

    [Fact]
    public void DuplicateNamesIndexPicksTheOneShape()
    {
        // Two shapes called "Skirt"; the entry's index names the second. Only that one changes —
        // before this, both did, and one of them was wrong.
        AlternateTextureSpec[] specs = new[] { Spec("Skirt", 2, (0, "textures\\variant_d.dds")) };
        string[] shapeNames = new[] { "Body", "Skirt", "Skirt" };

        MatchWithDuplicates(specs, shapeNames, "Skirt", 1).Should().BeNull();
        MatchWithDuplicates(specs, shapeNames, "Skirt", 2).Should().NotBeNull();
    }

    [Fact]
    public void DuplicateNamesReportsTheShapeItStoodDownFor()
    {
        // A shape quietly losing a TXST it used to get is indistinguishable from a regression in a
        // log, so the decline is recorded rather than silent.
        AlternateTextureSpec[] specs = new[] { Spec("Skirt", 2, (0, "textures\\variant_d.dds")) };
        string[] shapeNames = new[] { "Body", "Skirt", "Skirt" };
        var skipped = new List<AlternateTextureSpec>();

        MatchWithDuplicates(specs, shapeNames, "Skirt", 1, skipped).Should().BeNull();
        skipped.Should().ContainSingle().Which.ShapeIndex.Should().Be(2);
    }

    [Fact]
    public void DuplicateNamesIndexMatchingNoNamesakeStillAppliesToAll()
    {
        // Block-re-sort desync: the entry names "Skirt" but its index points at the body. The index
        // is the untrustworthy field here, so neither namesake stands down — matching the behaviour
        // that shipped before this rule existed.
        AlternateTextureSpec[] specs = new[] { Spec("Skirt", 0, (0, "textures\\variant_d.dds")) };
        string[] shapeNames = new[] { "Body", "Skirt", "Skirt" };

        MatchWithDuplicates(specs, shapeNames, "Skirt", 1).Should().NotBeNull();
        MatchWithDuplicates(specs, shapeNames, "Skirt", 2).Should().NotBeNull();
    }

    [Fact]
    public void DuplicateNamesEntryWithNoIndexStillAppliesToAll()
    {
        // Nothing to disambiguate with. Dropping the entry would lose a texture the engine does
        // apply to one of them.
        AlternateTextureSpec[] specs = new[] { Spec("Skirt", -1, (0, "textures\\variant_d.dds")) };
        string[] shapeNames = new[] { "Body", "Skirt", "Skirt" };

        MatchWithDuplicates(specs, shapeNames, "Skirt", 1).Should().NotBeNull();
        MatchWithDuplicates(specs, shapeNames, "Skirt", 2).Should().NotBeNull();
    }

    [Fact]
    public void DuplicateNamesDoNotDisturbAnUnrelatedUniqueName()
    {
        // The map carries only the duplicated names, so a unique shape in the same mesh matches by
        // name exactly as before even though its index disagrees.
        AlternateTextureSpec[] specs = new[] { Spec("Body", 99, (0, "textures\\body_d.dds")) };
        string[] shapeNames = new[] { "Body", "Skirt", "Skirt" };

        MatchWithDuplicates(specs, shapeNames, "Body", 0).Should().NotBeNull();
    }

    [Fact]
    public void DuplicateNamesDanglingEntryStillReachesTheIndexFallback()
    {
        // The two rules compose: this entry names nothing in the mesh, so it is still eligible for
        // the plain index fallback, and duplicate names elsewhere must not block it.
        AlternateTextureSpec[] specs = new[] { Spec("OldName", 1, (0, "textures\\variant_d.dds")) };
        string[] shapeNames = new[] { "Body", "Skirt", "Skirt" };

        MatchWithDuplicates(specs, shapeNames, "Skirt", 1).Should().NotBeNull();
    }

    // ---- Skipped shapes: built-list position is NOT the NIF ordinal --------------------------
    //
    // The biped-slot filter skips shapes and BuildShape can return null, so the list the renderer
    // hands to the matcher has holes in it while each entry keeps its NIF ordinal. A record's 3D
    // Index is NIF-space too. Inferring ordinals by counting positions therefore compared two
    // different numbering spaces, and both directions of that mismatch are wrong — the first
    // fatally so, because it defeats the fail-open rule. BodySlide outfits under biped filtering
    // are exactly where duplicate names and skipped shapes co-occur.

    [Fact]
    public void SkippedShapeDesyncedIndexDoesNotStandEveryNamesakeDown()
    {
        // NIF: [0]=Body (skipped by the biped filter), [1]=Skirt, [2]=Skirt. The entry's index (0)
        // is a block-re-sort desync — it names no surviving namesake, so by the fail-open rule
        // BOTH namesakes keep it. Counting positions made the map {0,1}, the desynced index 0
        // aliased a namesake that is not there, and the entry bound to NOTHING.
        AlternateTextureSpec[] specs = new[] { Spec("Skirt", 0, (0, "textures\\variant_d.dds")) };
        (string, int)[] built = new[] { ("Skirt", 1), ("Skirt", 2) };

        MatchWithBuiltShapes(specs, built, "Skirt", 1).Should().NotBeNull();
        MatchWithBuiltShapes(specs, built, "Skirt", 2).Should().NotBeNull();
    }

    [Fact]
    public void SkippedShapeRealIndexStillPicksTheOneShape()
    {
        // Same mesh, and now the index really does name the second namesake (NIF ordinal 2). The
        // tie-break must still fire: counting positions made the map {0,1}, which contains no 2,
        // so neither shape stood down and the entry over-applied to both.
        AlternateTextureSpec[] specs = new[] { Spec("Skirt", 2, (0, "textures\\variant_d.dds")) };
        (string, int)[] built = new[] { ("Skirt", 1), ("Skirt", 2) };
        var skipped = new List<AlternateTextureSpec>();

        MatchWithBuiltShapes(specs, built, "Skirt", 1, skipped).Should().BeNull();
        MatchWithBuiltShapes(specs, built, "Skirt", 2).Should().NotBeNull();
        skipped.Should().ContainSingle().Which.ShapeIndex.Should().Be(2);
    }
}
