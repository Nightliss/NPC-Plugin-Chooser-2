using System.IO;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Gui.Tests.Integration.GoldenOutput;

/// <summary>
/// Builds the golden-test environment (vanilla + USSEP + AI Overhaul from mod folders) once and reuses it
/// across the 12 combo cases. Holds a skip reason instead of throwing when the local map / Skyrim install
/// is unavailable, so the whole class skips gracefully.
/// </summary>
public sealed class GoldenEnvFixture : IDisposable
{
    internal GoldenOutputConfig? Config { get; }
    internal GoldenEnvironment? Env { get; }
    public string SkipReason { get; } = string.Empty;
    private readonly string _envOutputDir;

    public GoldenEnvFixture()
    {
        _envOutputDir = Path.Combine(Path.GetTempPath(), "NpcGoldenEnv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_envOutputDir);

        if (!GoldenOutputConfig.TryLoad(out GoldenOutputConfig? config, out string? skip)) { SkipReason = skip; return; }
        Config = config;
        if (!GoldenEnvironmentBuilder.TryBuild(config!, _envOutputDir, "NPC", out GoldenEnvironment? env, out string? envSkip))
        {
            SkipReason = envSkip;
            return;
        }
        Env = env;
    }

    public bool Available => Env != null && Config != null;

    public void Dispose()
    {
        try { if (Directory.Exists(_envOutputDir)) { Directory.Delete(_envOutputDir, true); } } catch { }
    }
}

/// <summary>
/// Golden-output comparison: runs the real patcher headlessly across all 12 setting combinations and
/// compares the output (plugin records + assets + SkyPatcher .ini) against the committed reference set.
/// Appearance is compared by resolved EditorID; assets by content hash. The two SkyPatcher+Include combos
/// (08, 11) have references captured before the ChildClothes01 fix, so they assert the fix and tolerate
/// exactly that deviation. Skips gracefully without the local map / a Skyrim SE install.
/// </summary>
[Collection(NpcChooserIntegrationCollection.Name)]
public class PatcherGoldenOutputTests : IClassFixture<GoldenEnvFixture>
{
    private readonly GoldenEnvFixture _fixture;
    private readonly ITestOutputHelper _output;

    private static readonly FormKey ChildClothes01 = FormKey.Factory("06D92C:Skyrim.esm");

    public PatcherGoldenOutputTests(GoldenEnvFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    public static IEnumerable<object[]> ComboIndices => GoldenCombos.All.Select(c => new object[] { c.Index });

    /// <summary>
    /// The reference plugin/token/ini/sel for a combo: prefer the committed, version-controlled copy under
    /// src/NPC2.Gui.Tests/TestData/GoldenReference; fall back to the (gitignored) external reference root. Assets are
    /// never committed (licensing) and always come from the external root.
    /// </summary>
    private static string ReferenceArtifactDir(GoldenOutputConfig config, string folder)
    {
        string? committed = GoldenPaths.CommittedReferenceDir;
        if (committed != null)
        {
            string dir = Path.Combine(committed, folder);
            if (File.Exists(Path.Combine(dir, "NPC.esp")))
            {
                return dir;
            }
        }
        return config.ReferenceComboDir(folder);
    }

    [Theory]
    [MemberData(nameof(ComboIndices))]
    public async Task Combo_MatchesReference(int comboIndex)
    {
        if (!_fixture.Available) { _output.WriteLine("SKIPPED: " + _fixture.SkipReason); return; }
        GoldenOutputConfig config = _fixture.Config!;
        GoldenCombo combo = GoldenCombos.All.First(c => c.Index == comboIndex);

        string refDir = ReferenceArtifactDir(config, combo.FolderName);     // plugin / token / ini / sel
        string assetRefDir = config.ReferenceComboDir(combo.FolderName);    // assets (external only)
        string refPlugin = Path.Combine(refDir, "NPC.esp");
        if (!File.Exists(refPlugin)) { _output.WriteLine($"SKIPPED: reference plugin missing for '{combo.FolderName}'."); return; }

        string outDir = Path.Combine(Path.GetTempPath(), "NpcGolden_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);
        try
        {
            Settings settings = GoldenComboSettingsBuilder.Build(config, combo, outDir);
            GoldenPatchResult run = await GoldenPatchRunner.RunAsync(_fixture.Env!.Provider, settings);
            _output.WriteLine($"[{combo.FolderName}] patched {run.PatchedTargets.Count}, invalid {run.InvalidSelections.Count}.");

            using ISkyrimModDisposableGetter freshHandle = SkyrimMod.CreateFromBinaryOverlay(Path.Combine(outDir, "NPC.esp"), SkyrimRelease.SkyrimSE);
            using ISkyrimModDisposableGetter refHandle = SkyrimMod.CreateFromBinaryOverlay(refPlugin, SkyrimRelease.SkyrimSE);
            ISkyrimModGetter fresh = freshHandle;
            ISkyrimModGetter reference = refHandle;

            IReadOnlySet<FormKey> expectedTargets = ReferenceToken.ProcessedTargets(refDir);
            expectedTargets.Should().NotBeEmpty("the reference token lists the NPCs that combo processed");

            bool stale = GoldenCombos.IsStaleForChildClothesFix(combo);
            var failures = new List<string>();

            // --- Assets: content-hash comparison (SkyPatcher facegen matched by content). Assets are not
            // committed, so they are only compared when the external reference root holds them. ---
            if (Directory.Exists(Path.Combine(assetRefDir, "meshes")) || Directory.Exists(Path.Combine(assetRefDir, "textures")))
            {
                AssetComparer.Result assets = AssetComparer.Compare(outDir, assetRefDir, combo.UseSkyPatcher);
                var assetMissing = assets.MissingFromFresh.ToList();
                var assetExtra = assets.ExtraInFresh.ToList();

                if (combo.OverrideMode == NPC2.Core.Models.RecordOverrideHandlingMode.IncludeAsNew)
                {
                    // The Include-As-New asset isolation (2026-08) relocates every mod-shipped
                    // asset a duplicated record references to <root>/NPC2/<mod>/<rest>; the
                    // references predate it. Tolerate exactly that relocation — a missing file
                    // whose isolated counterpart exists in fresh, and extras under the isolation
                    // root — until the reference assets are regenerated.
                    bool IsolatedCounterpartExists(string rel)
                    {
                        int slash = rel.IndexOf('/');
                        if (slash <= 0)
                        {
                            return false;
                        }

                        string isoRoot = Path.Combine(outDir, rel.Substring(0, slash),
                            AssetHandler.IsolationRootFolderName);
                        if (!Directory.Exists(isoRoot))
                        {
                            return false;
                        }

                        string rest = rel.Substring(slash + 1).Replace('/', Path.DirectorySeparatorChar);
                        return Directory.EnumerateDirectories(isoRoot)
                            .Any(tagDir => File.Exists(Path.Combine(tagDir, rest)));
                    }

                    int relocated = assetMissing.RemoveAll(IsolatedCounterpartExists);
                    int isolatedExtra = assetExtra.RemoveAll(rel => rel.Contains(
                        "/" + AssetHandler.IsolationRootFolderName + "/",
                        StringComparison.OrdinalIgnoreCase));
                    if (relocated > 0 || isolatedExtra > 0)
                    {
                        _output.WriteLine($"NOTE: '{combo.FolderName}' reference predates asset isolation; " +
                                          $"tolerated {relocated} relocated + {isolatedExtra} isolated-extra file(s).");
                    }
                }

                if (GoldenCombos.IsStaleForSharedTintRewriteFix(combo))
                {
                    // Byte-verifying: each tolerated file must equal the reference with ONLY the
                    // tint rewrite applied — anything else that drifted still fails below.
                    int tinted = combo.UseSkyPatcher
                        ? TintRewriteTolerance.ApplySkyPatcher(outDir, assetRefDir, assetMissing, assetExtra)
                        : TintRewriteTolerance.ApplyPathStable(outDir, assetRefDir, assets.HashMismatches);
                    if (tinted > 0)
                    {
                        _output.WriteLine($"NOTE: '{combo.FolderName}' reference predates the shared-FaceGen " +
                                          $"tint rewrite; verified + tolerated {tinted} re-pointed NIF(s).");
                    }
                }

                // --- Face tints against their SOURCE files, read now (FaceTintSourceOracle). A tint
                // is forwarded verbatim, so the source decides its content: a delivered tint that
                // differs from its source fails, and one that equals its source supersedes a stored
                // reference copy that no longer does (a game or mod update moved the source). ---
                IReadOnlyDictionary<FormKey, FormKey>? freshSurrogates = null;
                IReadOnlyDictionary<FormKey, FormKey>? refSurrogates = null;
                if (combo.UseSkyPatcher)
                {
                    string freshIniPath = Path.Combine(outDir, SkyPatcherIniComparer.DefaultIniRelativePath);
                    string refIniPath = Path.Combine(refDir, SkyPatcherIniComparer.DefaultIniRelativePath);
                    freshSurrogates = File.Exists(freshIniPath)
                        ? SkyPatcherIniComparer.SurrogateByTarget(freshIniPath)
                        : new Dictionary<FormKey, FormKey>();
                    if (File.Exists(refIniPath))
                    {
                        refSurrogates = SkyPatcherIniComparer.SurrogateByTarget(refIniPath);
                    }
                }

                List<FaceTintSourceOracle.Verdict> tintVerdicts = FaceTintSourceOracle.Check(
                    config, _fixture.Env!.Provider.DataFolderPath.Path, outDir, freshSurrogates);
                var superseded = new List<string>();
                foreach (FaceTintSourceOracle.Verdict v in tintVerdicts)
                {
                    if (v.Outcome == FaceTintSourceOracle.Outcome.Mismatch)
                    {
                        failures.Add($"FACE TINT vs SOURCE: {v.Target} ({v.Mod}, face of {v.Donor}): delivered " +
                                     $"'{v.FreshRel}' differs from its source [{v.Detail}] " +
                                     $"(fresh {v.FreshHash![..12]}, source {v.SourceHash![..12]}).");
                        continue;
                    }
                    if (v.Outcome != FaceTintSourceOracle.Outcome.Verified)
                    {
                        continue;
                    }

                    if (!combo.UseSkyPatcher)
                    {
                        if (assets.HashMismatches.RemoveAll(row =>
                                row.StartsWith(v.FreshRel + "  ->", StringComparison.OrdinalIgnoreCase)) > 0)
                        {
                            superseded.Add($"{v.FreshRel} = {v.Detail}");
                        }
                    }
                    else if (refSurrogates != null && refSurrogates.TryGetValue(v.Target, out FormKey refSurrogate))
                    {
                        // FaceGen is matched by content here, so a stale reference tint shows as one
                        // hash missing (the reference's) and one extra (the fresh, verified one).
                        string refTint = Path.Combine(assetRefDir, FaceTintSourceOracle.TintRelPath(refSurrogate)
                            .Replace('/', Path.DirectorySeparatorChar));
                        if (!File.Exists(refTint))
                        {
                            continue;
                        }

                        string refHash = FaceTintSourceOracle.HashFile(refTint);
                        if (refHash == v.FreshHash)
                        {
                            continue;
                        }

                        int gone = assetMissing.RemoveAll(row => row.StartsWith($"(facegen content {refHash[..12]}, x1 ", StringComparison.Ordinal))
                                 + assetExtra.RemoveAll(row => row.StartsWith($"(facegen content {v.FreshHash![..12]}, x1 ", StringComparison.Ordinal));
                        if (gone > 0)
                        {
                            superseded.Add($"{v.FreshRel} = {v.Detail}");
                        }
                    }
                }

                int tintsVerified = tintVerdicts.Count(v => v.Outcome == FaceTintSourceOracle.Outcome.Verified);
                _output.WriteLine($"NOTE: '{combo.FolderName}' face tints verified against their source files: " +
                                  $"{tintsVerified} of {tintVerdicts.Count(v => v.Outcome != FaceTintSourceOracle.Outcome.NotDelivered)} delivered.");
                foreach (string s in superseded)
                {
                    _output.WriteLine($"NOTE: stored reference copy is stale and was superseded by the source: {s}");
                }

                foreach (FaceTintSourceOracle.Verdict? v in tintVerdicts.Where(v => v.Outcome == FaceTintSourceOracle.Outcome.SourceUnresolved))
                {
                    _output.WriteLine($"NOTE: no single source for {v.Target} ({v.Mod}, face of {v.Donor}): {v.Detail}; left to the reference comparison.");
                }

                if (assetMissing.Count > 0 || assets.HashMismatches.Count > 0
                    || (!stale && assetExtra.Count > 0))
                {
                    // For the stale combos, the fix legitimately adds the ChildClothes01 override's assets, so
                    // EXTRA-in-fresh is tolerated there; missing/hash-mismatch is always a failure.
                    failures.Add("ASSETS:\n" +
                        $"Missing={assetMissing.Count}, Extra={assetExtra.Count}, HashMismatch={assets.HashMismatches.Count}.\n  " +
                        string.Join("\n  ",
                            assetMissing.Take(20).Select(m => "MISSING from fresh: " + m)
                                .Concat(assetExtra.Take(20).Select(e => "EXTRA in fresh:     " + e))
                                .Concat(assets.HashMismatches.Take(20).Select(h => "HASH MISMATCH:      " + h))));
                }
            }
            else
            {
                _output.WriteLine("NOTE: external reference assets unavailable; skipping asset comparison.");
            }

            // --- Appearance / SkyPatcher directives (unaffected by the ChildClothes01 fix). ---
            Dictionary<FormKey, string?> refEids = NpcAppearanceComparer.BuildEditorIdMap(reference);
            Dictionary<FormKey, string?> freshEids = NpcAppearanceComparer.BuildEditorIdMap(fresh);

            if (!combo.UseSkyPatcher)
            {
                foreach (FormKey target in expectedTargets)
                {
                    INpcGetter? r = reference.Npcs.FirstOrDefault(n => n.FormKey == target);
                    INpcGetter? f = fresh.Npcs.FirstOrDefault(n => n.FormKey == target);
                    if (r == null || f == null)
                    {
                        failures.Add($"NPC {target}: reference={(r == null ? "MISSING" : "ok")} fresh={(f == null ? "MISSING" : "ok")}");
                        continue;
                    }
                    List<string> diffs = NpcAppearanceComparer.Compare(r, refEids, f, freshEids);
                    if (diffs.Count > 0)
                    {
                        failures.Add($"NPC {target} '{r.EditorID}':\n  " + string.Join("\n  ", diffs));
                    }
                }
            }
            else
            {
                string refIni = Path.Combine(refDir, SkyPatcherIniComparer.DefaultIniRelativePath);
                string freshIni = Path.Combine(outDir, SkyPatcherIniComparer.DefaultIniRelativePath);
                File.Exists(freshIni).Should().BeTrue("SkyPatcher mode must emit the .ini");

                SkyPatcherIniComparer.Result ini = SkyPatcherIniComparer.Compare(refIni, freshIni, "NPC.esp");
                var iniDiffs = ini.Diffs.ToList();

                // References for the IncludeAsNew+SkyPatcher combos predate the root-delivery fix
                // and are missing the race= directive the first NPC of the batch now correctly
                // gets (the Kayd bug) plus the outfitDefault=/outfitSleep= directives that point
                // Include-As-New NPCs at their private outfit-chain copies. Assert the fix instead
                // of comparing, and tolerate exactly those deviations until the references are
                // regenerated.
                if (GoldenCombos.IsStaleForRootDeliveryFix(combo))
                {
                    Dictionary<FormKey, IReadOnlyDictionary<string, string>> freshDirs = SkyPatcherIniComparer.DirectivesByTarget(freshIni);

                    int toleratedRace = iniDiffs.RemoveAll(d =>
                        d.Contains("directive 'race' present ref=False fresh=True"));
                    if (toleratedRace > 0)
                    {
                        bool delivered = freshDirs.Values.Any(d => d.TryGetValue("race", out string? v)
                            && v.StartsWith("NPC.esp|", StringComparison.OrdinalIgnoreCase));
                        if (!delivered)
                        {
                            iniDiffs.Add("stale-delivery tolerance: no fresh race= directive points at the output plugin.");
                        }
                    }

                    int toleratedOutfit = iniDiffs.RemoveAll(d =>
                        d.Contains("directive 'outfitDefault' present ref=False fresh=True") ||
                        d.Contains("directive 'outfitSleep' present ref=False fresh=True"));
                    if (toleratedOutfit > 0)
                    {
                        bool delivered = freshDirs.Values.Any(d => d.TryGetValue("outfitDefault", out string? v)
                            && v.StartsWith("NPC.esp|", StringComparison.OrdinalIgnoreCase));
                        if (!delivered)
                        {
                            iniDiffs.Add("stale-delivery tolerance: no fresh outfitDefault= directive points at the output plugin.");
                        }
                    }

                    if (toleratedRace > 0 || toleratedOutfit > 0)
                    {
                        _output.WriteLine($"NOTE: '{combo.FolderName}' reference predates the root-delivery fix; " +
                                          $"tolerated {toleratedRace} race + {toleratedOutfit} outfit directive-presence " +
                                          "diff(s) after asserting the fresh ini delivers them into the output plugin.");
                    }
                }

                if (iniDiffs.Count > 0)
                {
                    failures.Add($"INI:\nSkyPatcher targets compared: {ini.TargetsCompared}. Diffs={iniDiffs.Count}.\n  " +
                                 string.Join("\n  ", iniDiffs));
                }

                Dictionary<FormKey, FormKey> refSurr = SkyPatcherIniComparer.SurrogateByTarget(refIni);
                Dictionary<FormKey, FormKey> freshSurr = SkyPatcherIniComparer.SurrogateByTarget(freshIni);
                foreach (FormKey target in expectedTargets)
                {
                    if (!refSurr.TryGetValue(target, out FormKey rSur) || !freshSurr.TryGetValue(target, out FormKey fSur))
                    {
                        continue;
                    }

                    INpcGetter? r = reference.Npcs.FirstOrDefault(n => n.FormKey == rSur);
                    INpcGetter? f = fresh.Npcs.FirstOrDefault(n => n.FormKey == fSur);
                    if (r == null || f == null)
                    {
                        failures.Add($"Surrogate for {target}: reference={(r == null ? "MISSING" : "ok")} fresh={(f == null ? "MISSING" : "ok")}");
                        continue;
                    }
                    List<string> diffs = NpcAppearanceComparer.Compare(r, refEids, f, freshEids);
                    if (diffs.Count > 0)
                    {
                        failures.Add($"Surrogate {target} '{r.EditorID}':\n  " + string.Join("\n  ", diffs));
                    }
                }
            }

            // --- Specifically-edited form: ChildClothes01 (0006D92C). ---
            bool ccFresh = fresh.EnumerateMajorRecords().Any(x => x.FormKey == ChildClothes01);
            bool ccRef = reference.EnumerateMajorRecords().Any(x => x.FormKey == ChildClothes01);
            if (combo.OverrideMode == NPC2.Core.Models.RecordOverrideHandlingMode.Include)
            {
                if (!ccFresh)
                {
                    failures.Add("ChildClothes01 (0006D92C) override MISSING from fresh Include output (the bug).");
                }

                if (stale)
                {
                    _output.WriteLine($"NOTE: '{combo.FolderName}' reference is pre-fix/stale (ccRef={ccRef}); " +
                                      "asserting the fix writes ChildClothes01 and tolerating extra-asset deviations.");
                }
                else if (!ccRef)
                {
                    failures.Add("ChildClothes01 missing from the (non-stale) reference - unexpected.");
                }
            }

            if (failures.Count > 0)
            {
                _output.WriteLine($"[{combo.FolderName}] FAILURES:\n" + string.Join("\n", failures));
            }

            failures.Should().BeEmpty($"combo '{combo.FolderName}' output should match the reference");
        }
        finally
        {
            try { if (Directory.Exists(outDir)) { Directory.Delete(outDir, true); } } catch { }
        }
    }

    [Fact]
    public void SpawnBatch_SelGroup_MatchesReferencePlaceAtMeLines()
    {
        if (!_fixture.Available) { _output.WriteLine("SKIPPED: " + _fixture.SkipReason); return; }
        GoldenOutputConfig config = _fixture.Config!;

        // A reference sel.txt (combo 02 has one). Compare the deterministic player.placeatme block.
        string refSel = Path.Combine(ReferenceArtifactDir(config, "NPC 02 - CreateAndPatch - Include"), "sel.txt");
        if (!File.Exists(refSel)) { _output.WriteLine("SKIPPED: reference sel.txt missing."); return; }

        string outDir = Path.Combine(Path.GetTempPath(), "NpcGoldenSel_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);
        try
        {
            Settings settings = GoldenComboSettingsBuilder.Build(config, GoldenCombos.All.First(c => c.Index == 2), outDir);
            using var harness = new NpcChooserHarness(_fixture.Env!.Provider, settings);
            Auxilliary aux = Autofac.ResolutionExtensions.Resolve<Auxilliary>(harness.Container);

            // The "sel" group is all 8 targets (NpcGroupAssignments), mirroring the spawn-batch flow.
            var selNpcs = GoldenComboSettingsBuilder.Selections.Select(s => FormKey.Factory(s.Target)).ToList();
            string content = aux.BuildSpawnBatchContent(selNpcs, settings.BatFilePreCommands, settings.BatFilePostCommands,
                out int _, out List<FormKey>? unresolved);
            unresolved.Should().BeEmpty("all 8 vanilla NPCs resolve to FormIDs");

            HashSet<string> freshLines = PlaceAtMeLines(content);
            HashSet<string> refLines = PlaceAtMeLines(File.ReadAllText(refSel));
            _output.WriteLine($"placeatme lines: fresh={freshLines.Count} ref={refLines.Count}");
            freshLines.Should().BeEquivalentTo(refLines, "the spawn-batch placeatme block must match the reference group");
        }
        finally
        {
            try { if (Directory.Exists(outDir)) { Directory.Delete(outDir, true); } } catch { }
        }
    }

    private static HashSet<string> PlaceAtMeLines(string content) =>
        content.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("player.placeatme", StringComparison.OrdinalIgnoreCase))
            .Select(l => l.ToLowerInvariant())
            .ToHashSet();
}
