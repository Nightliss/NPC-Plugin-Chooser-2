using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>Pins the Mod Issues view models' pure rules.</summary>
public class ModIssuesViewModelRuleTests
{
    private static readonly string[] Strings1 = new[] { "Bijin AIO" };
    private static readonly string[] Strings2 = new[] { "Bijin AIO", "Bijin Warmaidens" };
    private static readonly string[] Strings3 = new[] { "A.esp", "B.esp" };
    private static readonly string[] Strings4 = new[] { "Good.esp" };
    private static readonly string[] Strings5 = new[] { "Bad.esp" };
    private static readonly string[] Strings6 = new[] { "Third.esp" };
    private static readonly string[] Strings7 = new[] { "Bad.esp", "Good.esp", "Bad.esp" };
    private static readonly string[] Strings8 = new[] { "Good.esp", "Good.esp" };
    private static readonly string[] Strings9 = new[] { "Good.esp", "AlsoGood.esp" };
    private static readonly string[] Strings10 = new[] { "Other.esp" };

    private static ModIssue SwitchableIssue(string npc = "000AAA:Test.esp",
        ModIssueSeverity severity = ModIssueSeverity.Issue,
        string[]? broken = null, string[]? clean = null)
        => new()
        {
            Type = ModIssueType.DarkFaceMismatch,
            Severity = severity,
            NpcFormKey = FormKey.Factory(npc),
            NpcDisplayName = "Test NPC",
            AffectedPath = @"meshes\actors\character\facegendata\facegeom\test.esp\000aaa.nif",
            RecordPluginName = broken == null ? null : string.Join(", ", broken),
            RecordPlugins = broken?.ToList(),
            CleanSiblingPlugins = clean?.ToList(),
        };

    // --- Scan-target resolution (toolbar searchable combo) ---
    private static readonly List<string> ScanTargetMods = new()
    {
        "Bijin AIO", "Bijin Warmaidens", "Pandorable NPCs", "The Ordinary Women",
    };

    // --- FaceGen path → subject FormKey (grouped-row template attribution) ---
    [Theory]
    [InlineData(@"meshes\actors\character\facegendata\facegeom\bsheartland.esm\000792c4.nif", "0792C4:BSHeartland.esm")]
    [InlineData(@"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BAB.nif", "013BAB:Skyrim.esm")]
    [InlineData(@"textures\actors\character\facegendata\facetint\Skyrim.esm\00013BAB.dds", "013BAB:Skyrim.esm")]
    public void TryParseFaceGenSubjectKeyDecodesPluginAndFormId(string path, string expected)
    {
        Assert.Equal(FormKey.Factory(expected), ModIssuesViewModel.TryParseFaceGenSubjectKey(path));
    }

    [Theory]
    [InlineData(@"meshes\actors\character\character assets\femalebody_1.nif")] // not FaceGen
    [InlineData(@"meshes\actors\character\facegendata\facegeom\Skyrim.esm\notahexid.nif")]
    [InlineData("")]
    [InlineData(null)]
    public void TryParseFaceGenSubjectKeyNonFaceGenPathsReturnNull(string? path)
    {
        Assert.Null(ModIssuesViewModel.TryParseFaceGenSubjectKey(path));
    }

    // --- Per-NPC aggregation (ModIssueEntryViewModel) ---
    private static ModIssue Issue(ModIssueType type, string npc = "000ABC:Test.esp",
        string path = @"textures\missing.dds", string? shape = null, string? nif = null)
    {
        return new ModIssue
        {
            Type = type,
            NpcFormKey = string.IsNullOrEmpty(npc) ? FormKey.Null : FormKey.Factory(npc),
            NpcDisplayName = "Test NPC",
            AffectedPath = path,
            ShapeName = shape,
            NifPath = nif,
        };
    }

    [Fact]
    public void EntryAggregationCountsAndGroups()
    {
        var result = new ModIssueScanResult
        {
            ScanCompleted = true,
            Issues = new List<ModIssue>
            {
                Issue(ModIssueType.MissingNifTexture, npc: "000AAA:Test.esp"),
                Issue(ModIssueType.MissingNifTexture, npc: "000BBB:Test.esp"),
                Issue(ModIssueType.MissingFaceGenMesh, npc: "000BBB:Test.esp",
                    path: @"meshes\actors\character\facegendata\facegeom\Test.esp\000BBB.nif"),
                Issue(ModIssueType.ModNotInstalled, npc: ""),
            },
        };

        // modsViewModel is only used by the command; null is acceptable for
        // aggregation assertions as long as the command isn't executed.
        var entry = new ModIssueEntryViewModel("Test Mod", null!, result, result.Issues, null!);

        Assert.Equal(4, entry.TotalIssueCount);
        Assert.Equal(2, entry.AffectedNpcCount);
        Assert.Equal(2, entry.CountsByType[ModIssueType.MissingNifTexture]);
        Assert.Equal(1, entry.CountsByType[ModIssueType.MissingFaceGenMesh]);
        Assert.Single(entry.ModLevelIssues);
        Assert.Equal(2, entry.IssuesByNpc[FormKey.Factory("000BBB:Test.esp")].Count);
    }

    [Fact]
    public void EntrySummaryModNotInstalledWinsOverCounts()
    {
        var result = new ModIssueScanResult
        {
            ScanCompleted = true,
            Issues = new List<ModIssue> { Issue(ModIssueType.ModNotInstalled, npc: "") },
        };
        var entry = new ModIssueEntryViewModel("Test Mod", null!, result, result.Issues, null!);
        Assert.Equal("Mod not installed", entry.SummaryText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ALL")]
    [InlineData("all")] // the sentinel is case-insensitive
    public void ResolveScanTargetAllOrEmptyMeansEveryMod(string? text)
    {
        Assert.Null(ModIssuesViewModel.ResolveScanTarget(text, ScanTargetMods));
    }

    [Fact]
    public void ResolveScanTargetExactNameWinsOverSubstringMatches()
    {
        // "Bijin AIO" is also a substring... of itself only, but "Bijin" appears
        // in two mods — an exact name must resolve to just that mod.
        IReadOnlyCollection<string>? resolved = ModIssuesViewModel.ResolveScanTarget("bijin aio", ScanTargetMods);
        Assert.NotNull(resolved);
        Assert.Equal(Strings1, resolved);
    }

    [Fact]
    public void ResolveScanTargetPartialTextReturnsEverySubstringMatch()
    {
        IReadOnlyCollection<string>? resolved = ModIssuesViewModel.ResolveScanTarget(" bijin ", ScanTargetMods);
        Assert.NotNull(resolved);
        Assert.Equal(Strings2, resolved);
    }

    [Fact]
    public void ResolveScanTargetNoMatchReturnsEmptyNotAll()
    {
        // The caller must be able to tell "nothing matches" (skip the scan, tell
        // the user) apart from "scan everything" (null).
        IReadOnlyCollection<string>? resolved = ModIssuesViewModel.ResolveScanTarget("does not exist", ScanTargetMods);
        Assert.NotNull(resolved);
        Assert.Empty(resolved);
    }

    // --- Repin remedy + post-scan switch proposals (cache v12) ---
    [Fact]
    public void RepinRemedyTextComposedFromCleanSiblings()
    {
        Assert.Equal(string.Empty, ModIssueEntryViewModel.BuildRepinRemedyText(null));
        Assert.Equal(string.Empty, ModIssueEntryViewModel.BuildRepinRemedyText(new List<string>()));

        string text = ModIssueEntryViewModel.BuildRepinRemedyText(Strings3);
        Assert.Contains("'A.esp', 'B.esp'", text);
        Assert.Contains("does not have this problem", text);
    }

    [Fact]
    public void PinAwareRemedyBrokenPinKeepsActionableSentence()
    {
        string text = ModIssueEntryViewModel.BuildPinAwareRepinRemedyText(
            Strings4, Strings5, Strings5);
        Assert.Contains("selecting it as the NPC's source plugin", text);
        Assert.DoesNotContain("Not affecting", text);
    }

    [Fact]
    public void PinAwareRemedyPinAlreadyCleanBecomesReassurance()
    {
        // The Hert confusion (2026-08-18): her row kept advising the switch she had
        // already made. With the pin on a clean sibling the line must reassure, not advise.
        string text = ModIssueEntryViewModel.BuildPinAwareRepinRemedyText(
            Strings4, Strings5, Strings4);
        Assert.Contains("Not affecting your current setup", text);
        Assert.Contains("Good.esp", text);
        Assert.DoesNotContain("selecting it as the NPC's source plugin", text);
    }

    [Fact]
    public void PinAwareRemedyUnknownOrForeignPinsFallBackToBaseSentence()
    {
        string[] clean = new[] { "Good.esp" };
        string[] broken = new[] { "Bad.esp" };
        Assert.DoesNotContain("Not affecting",
            ModIssueEntryViewModel.BuildPinAwareRepinRemedyText(clean, broken, System.Array.Empty<string>()));
        // A pin on a third plugin that is neither broken nor clean stays pin-blind.
        Assert.DoesNotContain("Not affecting",
            ModIssueEntryViewModel.BuildPinAwareRepinRemedyText(clean, broken, Strings6));
    }

    [Fact]
    public void PinAwareRemedyGroupedRowsCountTailAndAllCleanReassurance()
    {
        string[] clean = new[] { "Good.esp" };
        string[] broken = new[] { "Bad.esp" };
        string mixed = ModIssueEntryViewModel.BuildPinAwareRepinRemedyText(clean, broken,
            Strings7);
        Assert.Contains("2 of the 3 NPCs", mixed);
        string allClean = ModIssueEntryViewModel.BuildPinAwareRepinRemedyText(clean, broken,
            Strings8);
        Assert.Contains("every NPC on this row", allClean);
    }

    [Fact]
    public void SwitchProposalsPinAmongBrokenCarriersProposesFirstClean()
    {
        var result = new ModIssueScanResult
        {
            ScanCompleted = true,
            Issues = new List<ModIssue>
            {
                SwitchableIssue(broken: Strings5, clean: Strings9),
            },
        };

        List<ModIssuesViewModel.PluginSwitchProposal> proposals = ModIssuesViewModel.BuildPluginSwitchProposals(
            new Dictionary<string, ModIssueScanResult> { ["Mod"] = result },
            (_, _) => MutagenFixtures.Mk("Bad.esp"));

        ModIssuesViewModel.PluginSwitchProposal p = Assert.Single(proposals);
        Assert.Equal("Bad.esp", p.CurrentPluginFileName);
        Assert.Equal("Good.esp", p.TargetPluginFileName); // first clean in the mod's plugin order
        Assert.Equal("Mod", p.ModDisplayName);
    }

    [Fact]
    public void SwitchProposalsSkipConditions()
    {
        // Demoted rows don't nag — Notes (traits/resource-only) and Warnings
        // (ghost-masked) alike; nothing-clean and pin-not-broken don't fire.
        var result = new ModIssueScanResult
        {
            ScanCompleted = true,
            Issues = new List<ModIssue>
            {
                SwitchableIssue(severity: ModIssueSeverity.Note,
                    broken: Strings5, clean: Strings4),
                SwitchableIssue(npc: "000DDD:Test.esp", severity: ModIssueSeverity.Warning,
                    broken: Strings5, clean: Strings4),
                SwitchableIssue(npc: "000BBB:Test.esp", broken: Strings5, clean: null),
                SwitchableIssue(npc: "000CCC:Test.esp", broken: Strings10, clean: Strings4),
            },
        };

        Assert.Empty(ModIssuesViewModel.BuildPluginSwitchProposals(
            new Dictionary<string, ModIssueScanResult> { ["Mod"] = result },
            (_, _) => MutagenFixtures.Mk("Bad.esp")));

        // Unknown pin (mod not analyzed yet) skips rather than guessing a default.
        var happy = new ModIssueScanResult
        {
            ScanCompleted = true,
            Issues = new List<ModIssue>
                { SwitchableIssue(broken: Strings5, clean: Strings4) },
        };
        Assert.Empty(ModIssuesViewModel.BuildPluginSwitchProposals(
            new Dictionary<string, ModIssueScanResult> { ["Mod"] = happy }, (_, _) => null));
    }

    [Fact]
    public void EffectiveSourcePluginPinWinsSoleSourceStandsInNeverGuesses()
    {
        var soleSource = FormKey.Factory("000D63:018Auri.esp");
        var pinned = FormKey.Factory("000BBB:Test.esp");
        var pins = new Dictionary<FormKey, ModKey>
        {
            [pinned] = MutagenFixtures.Mk("Pinned.esp"),
        };
        var available = new Dictionary<FormKey, List<ModKey>>
        {
            // The Auri resource-only case (2026-08-18): one available source and no
            // pin — pins are only materialized for multi-source NPCs, so the sole
            // source IS the NPC's plugin and must stand in as the effective pin.
            [soleSource] = new() { MutagenFixtures.Mk("Patch.esp") },
            [pinned] = new()
            {
                MutagenFixtures.Mk("Pinned.esp"),
                MutagenFixtures.Mk("B.esp"),
            },
        };

        Assert.Equal("Patch.esp",
            ModIssueEntryViewModel.GetEffectiveSourcePluginFileName(pins, available, soleSource));
        Assert.Equal("Pinned.esp",
            ModIssueEntryViewModel.GetEffectiveSourcePluginFileName(pins, available, pinned));

        // Ambiguous without a pin, or unknown to the mod entirely -> null (never guess).
        Assert.Null(ModIssueEntryViewModel.GetEffectiveSourcePluginFileName(
            new Dictionary<FormKey, ModKey>(), available, pinned));
        Assert.Null(ModIssueEntryViewModel.GetEffectiveSourcePluginFileName(
            pins, available, FormKey.Factory("000CCC:None.esp")));
    }

    [Fact]
    public void BuildNpcIssueTextGroupsByTypeAndNamesShape()
    {
        var issues = new List<ModIssue>
        {
            Issue(ModIssueType.MissingNifTexture, path: @"textures\a.dds", shape: "Cuirass",
                nif: @"meshes\armor\cuirass_1.nif"),
            Issue(ModIssueType.MissingNifTexture, path: @"textures\b.dds", shape: "Cuirass",
                nif: @"meshes\armor\cuirass_1.nif"),
            Issue(ModIssueType.MissingArmaMesh, path: @"meshes\armor\gone.nif"),
        };

        string text = ModIssueEntryViewModel.BuildNpcIssueText(issues);

        Assert.Contains("Missing texture:", text);
        Assert.Contains("Missing mesh:", text);
        Assert.Contains(@"textures\a.dds", text);
        Assert.Contains(@"textures\b.dds", text);
        Assert.Contains("shape 'Cuirass'", text);
        Assert.Contains("cuirass_1.nif", text);
        Assert.Contains(@"meshes\armor\gone.nif", text);
    }

    [Fact]
    public void BuildNpcIssueTextExcludesOutOfScopeRowsBlueBadgeOwnsThatClass()
    {
        // The mugshot tiles' blue data-folder badge already reports out-of-scope
        // assets per render; the scan overlay repeating them double-flagged every
        // affected tile. Only out-of-scope findings → empty text, which the
        // overlay setters treat as "no badge".
        var onlyOutOfScope = new List<ModIssue>
        {
            Issue(ModIssueType.OutOfScopeAsset, path: @"textures\ks hairdo's\scalp.dds"),
        };
        Assert.Equal(string.Empty, ModIssueEntryViewModel.BuildNpcIssueText(onlyOutOfScope));

        var mixed = new List<ModIssue>
        {
            Issue(ModIssueType.OutOfScopeAsset, path: @"textures\ks hairdo's\scalp.dds"),
            Issue(ModIssueType.MissingArmaMesh, path: @"meshes\armor\gone.nif"),
        };
        string text = ModIssueEntryViewModel.BuildNpcIssueText(mixed);
        Assert.Contains(@"meshes\armor\gone.nif", text);
        Assert.DoesNotContain(@"textures\ks hairdo's\scalp.dds", text);
        Assert.DoesNotContain("Out-of-scope", text);
    }

    [Fact]
    public void ResolveToggledFilterSelectsClickedTypeClearsOnSecondClick()
    {
        var all = new ModIssuesViewModel.IssueTypeFilterOption("All issue types", null);
        var oos = new ModIssuesViewModel.IssueTypeFilterOption("Out-of-scope asset", ModIssueType.OutOfScopeAsset);
        var tex = new ModIssuesViewModel.IssueTypeFilterOption("Missing texture", ModIssueType.MissingNifTexture);
        var available = new List<ModIssuesViewModel.IssueTypeFilterOption> { all, oos, tex };

        // Same INSTANCE from the available list every time — the ComboBox matches
        // SelectedItem by reference, so a minted equal option would blank it.
        Assert.Same(oos, ModIssuesViewModel.ResolveToggledFilter(available, all, ModIssueType.OutOfScopeAsset));
        // Clicking the active chip again clears back to "All".
        Assert.Same(all, ModIssuesViewModel.ResolveToggledFilter(available, oos, ModIssueType.OutOfScopeAsset));
        // Clicking another chip while one is active switches directly.
        Assert.Same(tex, ModIssuesViewModel.ResolveToggledFilter(available, oos, ModIssueType.MissingNifTexture));
        // Defensive: a type with no matching option falls back to "All".
        Assert.Same(all, ModIssuesViewModel.ResolveToggledFilter(available, null, ModIssueType.DarkFaceMismatch));
    }

    [Fact]
    public void ComposeMissingAssetBadgeDropsMetadataLinesTheScanAlreadyLists()
    {
        var covered = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
        {
            @"textures\ks hairdo's\joshua_s.dds",
        };

        // The Gunther field case (2026-08-21): the render's stamped missing-texture
        // line and the scan's rows named the same file in one tooltip. The covered
        // path drops out of the metadata section; the unrelated one stays; headers
        // vanish with their emptied section. Separators must not defeat the match.
        string text = ModsMenuMugshotViewModel.ComposeMissingAssetBadgeText(
            metaMissingMeshes: new List<string>(),
            metaMissingTextures: new List<string>
            {
                @"textures/ks hairdo's/joshua_s.dds",
                @"textures\unrelated\decodefail.dds",
            },
            metaFaceGenMismatch: null,
            showMetadataSections: true,
            scanText: "Issues found by the mod scan:\nMissing texture:\n - textures\\ks hairdo's\\joshua_s.dds (note)",
            scanCoveredPaths: covered,
            scanCoversDarkFace: false);

        Assert.Contains(@"textures\unrelated\decodefail.dds", text);
        Assert.Contains("Issues found by the mod scan:", text);
        // The file appears exactly once — in the scan section.
        int first = text.IndexOf("joshua_s.dds", System.StringComparison.OrdinalIgnoreCase);
        int last = text.LastIndexOf("joshua_s.dds", System.StringComparison.OrdinalIgnoreCase);
        Assert.True(first >= 0 && first == last, "the covered path must be listed once, by the scan text only");

        // With every metadata texture covered, the whole header disappears.
        string allCovered = ModsMenuMugshotViewModel.ComposeMissingAssetBadgeText(
            new List<string>(), new List<string> { @"textures\ks hairdo's\joshua_s.dds" },
            null, true, "Issues found by the mod scan:\n...", covered, false);
        Assert.DoesNotContain("could not be found", allCovered);
        Assert.StartsWith("Issues found by the mod scan:", allCovered);
    }

    [Fact]
    public void ComposeMissingAssetBadgeFaceGenParagraphYieldsToScanDarkFaceRows()
    {
        string withScanDarkFace = ModsMenuMugshotViewModel.ComposeMissingAssetBadgeText(
            new List<string>(), new List<string>(),
            metaFaceGenMismatch: "Head part 'X' has no baked shape (causes dark-face bug)",
            showMetadataSections: true,
            scanText: "Issues found by the mod scan:\nDark-face mismatch:\n - ...",
            scanCoveredPaths: null,
            scanCoversDarkFace: true);
        Assert.DoesNotContain("no baked shape", withScanDarkFace);

        string withoutScanDarkFace = ModsMenuMugshotViewModel.ComposeMissingAssetBadgeText(
            new List<string>(), new List<string>(),
            metaFaceGenMismatch: "Head part 'X' has no baked shape (causes dark-face bug)",
            showMetadataSections: true,
            scanText: "Issues found by the mod scan:\nMissing texture:\n - ...",
            scanCoveredPaths: null,
            scanCoversDarkFace: false);
        Assert.Contains("no baked shape", withoutScanDarkFace);
    }

    [Fact]
    public void ComposeOutfitAssetBadgeDropsCoveredProseLinesKeepsPhysicsNotices()
    {
        var covered = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
        {
            @"meshes\armor\gone.nif",
        };

        string text = ModsMenuMugshotViewModel.ComposeOutfitAssetBadgeText(
            metaMissingOutfitAssets: new List<string>
            {
                @"Override mesh did not resolve: meshes\armor\gone.nif",
                @"Outfit texture not found: textures\armor\other.dds",
            },
            metaPhysicsNotices: new List<string> { @"SMP config missing: physics\x.xml" },
            showMetadataSections: true,
            scanText: "Issues found by the mod scan:\nMissing mesh:\n - meshes\\armor\\gone.nif",
            scanCoveredPaths: covered);

        // Prose lines dedupe by containment; scan-blind signals survive.
        Assert.DoesNotContain("Override mesh did not resolve", text);
        Assert.Contains(@"textures\armor\other.dds", text);
        Assert.Contains(@"physics\x.xml", text, System.StringComparison.Ordinal);
        Assert.Contains("Issues found by the mod scan:", text);
    }
}
