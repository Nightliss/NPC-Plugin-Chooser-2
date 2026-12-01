using System.Text;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <c>OutputValidator.ClassifyLastRunCoverage</c> — the triage that decides whether the deeper
/// record/FaceGen/asset checks mean anything for a given NPC.
///
/// This exists because "Validate Output" scopes itself from the LIVE selections, while the
/// patcher only writes the ones that survived pre-run screening. Without this triage an NPC the
/// patcher deliberately never touched was graded as though it had been patched, and reported as
/// a stack of Errors naming a conflict winner that this app never competed with — i.e. blaming
/// NPC2 for output it did not produce. The rows must instead read as Info: the user already
/// acknowledged the skip in the screening dialog.
///
/// Pure and deterministic: an in-memory <see cref="NpcToken"/>, no game install, no filesystem
/// except the one round-trip test that proves the ledger survives serialization.
/// </summary>
public class OutputValidatorLastRunCoverageTests
{
    private static readonly FormKey Aera = FormKey.Factory("07D7AA:BSHeartland.esm");
    private static readonly FormKey Assur = FormKey.Factory("01C18A:Skyrim.esm");
    private static readonly ModKey Output = ModKey.FromFileName("NPC.esp");
    private static readonly ModKey Appearance = ModKey.FromFileName("RSkyrimChildren.esm");

    private static NpcToken Ledger(
        (FormKey Npc, string Mod)[]? processed = null,
        (FormKey Npc, string Reason)[]? skipped = null)
    {
        var token = new NpcToken { CreationDate = "2026-08-01T22:05:03.0000000-07:00" };
        token.CreatedPlugins.Add(Output);
        foreach ((FormKey npc, string? mod) in processed ?? [])
        {
            token.ProcessedNpcs[npc] = new NpcAppearanceData
            {
                ModName = mod,
                AppearancePlugin = Appearance,
                OutputPlugin = Output
            };
        }
        foreach ((FormKey npc, string? reason) in skipped ?? [])
        {
            token.SkippedNpcs[npc] = reason;
        }

        return token;
    }

    // ── Covered ─────────────────────────────────────────────────────────────────

    [Fact]
    public void PatchedWithTheSelectedModIsCovered()
    {
        NpcToken ledger = Ledger(processed: [(Assur, "RS Children Overhaul")]);

        OutputValidator.LastRunCoverage coverage = OutputValidator.ClassifyLastRunCoverage(Assur, "RS Children Overhaul", ledger, out string? detail);

        coverage.Should().Be(OutputValidator.LastRunCoverage.Covered);
        detail.Should().BeNull();
    }

    [Fact]
    public void ModNameComparisonIsCaseInsensitive()
    {
        // Display names round-trip through JSON and the settings UI; a case difference is not a
        // selection change and must not fire the stale-output warning.
        NpcToken ledger = Ledger(processed: [(Assur, "RS Children Overhaul")]);

        OutputValidator.ClassifyLastRunCoverage(Assur, "rs children overhaul", ledger, out _)
            .Should().Be(OutputValidator.LastRunCoverage.Covered);
    }

    // ── Not patched ─────────────────────────────────────────────────────────────

    [Fact]
    public void AbsentFromTheLedgerIsNotPatchedAndQuotesTheRecordedReason()
    {
        // The real shape of the 2026-08-01 run: screening rejected the selection, the patcher
        // never saw the NPC, and BSHeartland.esm stayed the conflict winner.
        NpcToken ledger = Ledger(
            processed: [(Assur, "RS Children Overhaul")],
            skipped: [(Aera, "Skipped before patching: Appearance references a record missing from your 'BSHeartland.esm'")]);

        OutputValidator.LastRunCoverage coverage = OutputValidator.ClassifyLastRunCoverage(Aera, "Beyond Skyrim Bruma NPC replacer", ledger, out string? detail);

        coverage.Should().Be(OutputValidator.LastRunCoverage.NotPatched);
        detail.Should().Contain("Appearance references a record missing");
    }

    [Fact]
    public void AbsentWithNoRecordedReasonIsStillNotPatched()
    {
        // Tokens written before SkippedNpcs existed carry no reasons. Absence from the processed
        // set is the load-bearing signal; a missing reason must not be read as "covered".
        NpcToken ledger = Ledger(processed: [(Assur, "RS Children Overhaul")]);

        OutputValidator.LastRunCoverage coverage = OutputValidator.ClassifyLastRunCoverage(Aera, "Beyond Skyrim Bruma NPC replacer", ledger, out string? detail);

        coverage.Should().Be(OutputValidator.LastRunCoverage.NotPatched);
        detail.Should().BeNull();
    }

    [Fact]
    public void FaceGenLadderAbortIsNotPatched()
    {
        // The other skip source: NPC2 patched nothing on purpose, to avoid the dark-face bug.
        // Same verdict as a screening rejection — nothing of ours is in the game either way.
        NpcToken ledger = Ledger(
            processed: [(Assur, "RS Children Overhaul")],
            skipped: [(Aera, "Face could not be assembled safely: supplies a face tint but no face mesh")]);

        OutputValidator.ClassifyLastRunCoverage(Aera, "Beyond Skyrim - Assets", ledger, out string? detail)
            .Should().Be(OutputValidator.LastRunCoverage.NotPatched);
        detail.Should().Contain("assembled safely");
    }

    // ── Selection changed ───────────────────────────────────────────────────────

    [Fact]
    public void PatchedWithADifferentModIsSelectionChangedAndNamesTheModUsed()
    {
        NpcToken ledger = Ledger(processed: [(Assur, "RS Children Overhaul")]);

        OutputValidator.LastRunCoverage coverage = OutputValidator.ClassifyLastRunCoverage(Assur, "Children of the Hist", ledger, out string? detail);

        coverage.Should().Be(OutputValidator.LastRunCoverage.SelectionChanged);
        detail.Should().Be("RS Children Overhaul");
    }

    [Fact]
    public void ProcessedSetWinsOverAStaleSkipEntry()
    {
        // Defensive: a re-run that patches an NPC previously skipped should read as patched even
        // if a stale reason lingers, since the processed set is what the output actually contains.
        NpcToken ledger = Ledger(
            processed: [(Aera, "Beyond Skyrim Bruma NPC replacer")],
            skipped: [(Aera, "Skipped before patching: some earlier reason")]);

        OutputValidator.ClassifyLastRunCoverage(Aera, "Beyond Skyrim Bruma NPC replacer", ledger, out _)
            .Should().Be(OutputValidator.LastRunCoverage.Covered);
    }

    // ── Ledger persistence ──────────────────────────────────────────────────────

    [Fact]
    public void SkippedNpcsSurvivesTheJsonRoundTrip()
    {
        // The whole feature is worthless if the FormKey-keyed skip map does not persist, and the
        // validator reads the file the patcher wrote — never the in-memory object.
        NpcToken ledger = Ledger(
            processed: [(Assur, "RS Children Overhaul")],
            skipped: [(Aera, "Skipped before patching: Missing required master: SomeMod.esp")]);

        using var tmp = new TempDir();
        string path = tmp.Combine("token.json");
        {
            JSONhandler.SaveJSONFile<NpcToken>(ledger, path, out bool saved, out string saveError);
            saved.Should().BeTrue(saveError);

            NpcToken? reloaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool loaded, out string loadError);
            loaded.Should().BeTrue(loadError);
            reloaded.Should().NotBeNull();

            reloaded!.ProcessedNpcs.Should().ContainKey(Assur);
            reloaded.SkippedNpcs.Should().ContainKey(Aera);
            reloaded.SkippedNpcs[Aera].Should().Contain("Missing required master");

            OutputValidator.ClassifyLastRunCoverage(Aera, "Beyond Skyrim Bruma NPC replacer", reloaded, out string? detail)
                .Should().Be(OutputValidator.LastRunCoverage.NotPatched);
            detail.Should().Contain("Missing required master");
        }
    }

    [Fact]
    public void EditedFaceGenSurvivesTheJsonRoundTrip()
    {
        // A FaceGen this run rewrote (shape rename / wig bake / hair strip) is deliberately no
        // longer byte-identical to the appearance mod's copy. That list is the only thing keeping
        // the validator from reporting our own edit as a lost conflict, so it has to persist.
        NpcToken ledger = Ledger(processed: [(Assur, "RS Children Overhaul")]);
        ledger.EditedFaceGen.Add(@"meshes\actors\character\facegendata\facegeom\skyrim.esm\0001c18a.nif");

        using var dir = new TempDir("ledger");
        JSONhandler.SaveJSONFile<NpcToken>(ledger, Path.Combine(dir.Path, "NPC_Token.json"),
            out bool saved, out string saveError);
        saved.Should().BeTrue(saveError);

        // Through the real read path, which is where the comparer is restored: Newtonsoft rebuilds
        // a HashSet with the DEFAULT comparer, so a raw deserialize is case-sensitive and the
        // lookup would depend on both ends happening to stay lowercase.
        NpcToken? reloaded = Reflect.InvokeStatic<OutputValidator, NpcToken?>(
            "LoadDeployedRunLedger", dir.Path, new StringBuilder());

        reloaded.Should().NotBeNull();
        reloaded!.EditedFaceGen.Should().ContainSingle();
        reloaded.EditedFaceGen.Contains(
            @"MESHES\ACTORS\CHARACTER\FACEGENDATA\FACEGEOM\SKYRIM.ESM\0001C18A.NIF")
            .Should().BeTrue("the validator looks this up with a path built elsewhere");
    }

    [Fact]
    public void TokenWithoutSkippedNpcsDeserializesToAnEmptyMap()
    {
        // Backwards compatibility: a token written before this field existed must load cleanly
        // rather than null-ref the triage.
        using var tmp = new TempDir();
        string path = tmp.Combine("token.json");
        {
            File.WriteAllText(path,
                """
                {
                  "CreationDate": "2026-07-01T00:00:00.0000000-07:00",
                  "CreatedPlugins": [ "NPC.esp" ],
                  "ProcessedNpcs": {
                    "01C18A:Skyrim.esm": {
                      "ModName": "RS Children Overhaul",
                      "AppearancePlugin": "RSkyrimChildren.esm",
                      "OutputPlugin": "NPC.esp"
                    }
                  }
                }
                """);

            NpcToken? reloaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool loaded, out string loadError);

            loaded.Should().BeTrue(loadError);
            reloaded!.SkippedNpcs.Should().NotBeNull().And.BeEmpty();
            OutputValidator.ClassifyLastRunCoverage(Assur, "RS Children Overhaul", reloaded, out _)
                .Should().Be(OutputValidator.LastRunCoverage.Covered);
        }
    }

    // ── Output-mode stamp ───────────────────────────────────────────────────────
    // Every check grades the deployed output against the CURRENT settings — the effective
    // wig/antler modes flip to inert in plain Create — so validating an output produced under a
    // different mode mass-reports the old mode's deliberate rewrites as mismatches. The stamp
    // lets the report say so up front instead.

    private static Settings ModeSettings(PatchingMode mode, bool skyPatcher = false) =>
        new() { PatchingMode = mode, OutputBackend = skyPatcher ? OutputBackend.SkyPatcher : OutputBackend.ESP };

    [Fact]
    public void ModeMismatchFiresWhenThePatchingModeChanged()
    {
        NpcToken ledger = Ledger();
        ledger.PatchingMode = nameof(PatchingMode.CreateAndPatch);
        ledger.UseSkyPatcherMode = false;

        string? note = OutputValidator.DescribeModeMismatch(ledger, ModeSettings(PatchingMode.Create));

        note.Should().NotBeNull("wig/antler expectations differ between the modes");
        note.Should().Contain("produced in CreateAndPatch mode")
            .And.Contain("validating with Create settings")
            .And.Contain("Re-run the patcher");
    }

    [Fact]
    public void ModeMismatchFiresWhenOnlyTheSkyPatcherFlagChanged()
    {
        NpcToken ledger = Ledger();
        ledger.PatchingMode = nameof(PatchingMode.CreateAndPatch);
        ledger.UseSkyPatcherMode = true;

        OutputValidator.DescribeModeMismatch(ledger, ModeSettings(PatchingMode.CreateAndPatch))
            .Should().NotBeNull().And.BeOfType<string>()
            .Which.Should().Contain("SkyPatcher");
    }

    [Fact]
    public void ModeMismatchFiresWhenOnlyTheRecastModeChanged()
    {
        NpcToken ledger = Ledger();
        ledger.PatchingMode = nameof(PatchingMode.CreateAndPatch);
        ledger.OutputBackend = nameof(OutputBackend.Recast);
        ledger.RecastMode = nameof(RecastMode.Hybrid);
        var settings = new Settings
        {
            PatchingMode = PatchingMode.CreateAndPatch,
            OutputBackend = OutputBackend.Recast,
            RecastMode = RecastMode.RecastOnly,
        };

        OutputValidator.DescribeModeMismatch(ledger, settings)
            .Should().NotBeNull().And.BeOfType<string>()
            .Which.Should().Contain("CreateAndPatch + Recast (Hybrid)")
            .And.Contain("CreateAndPatch + Recast (RecastOnly)");
    }

    [Fact]
    public void ModeMismatchNewBackendFieldWinsOverTheLegacyBool()
    {
        NpcToken ledger = Ledger();
        ledger.PatchingMode = nameof(PatchingMode.Create);
        ledger.OutputBackend = nameof(OutputBackend.SkyPatcher);

        OutputValidator.DescribeModeMismatch(ledger, ModeSettings(PatchingMode.Create, skyPatcher: true))
            .Should().BeNull();
    }

    [Fact]
    public void ModeMismatchIsSilentWhenTheModesMatch()
    {
        NpcToken ledger = Ledger();
        ledger.PatchingMode = nameof(PatchingMode.Create);
        ledger.UseSkyPatcherMode = false;

        OutputValidator.DescribeModeMismatch(ledger, ModeSettings(PatchingMode.Create))
            .Should().BeNull();
    }

    [Fact]
    public void ModeMismatchIsSilentForTokensThatPredateTheStamp()
    {
        // An absent stamp means "unknown", never "mismatch" — old outputs must not gain a scary
        // banner they cannot deserve.
        NpcToken ledger = Ledger(); // PatchingMode stays null

        OutputValidator.DescribeModeMismatch(ledger, ModeSettings(PatchingMode.Create))
            .Should().BeNull();
        OutputValidator.DescribeModeMismatch(null, ModeSettings(PatchingMode.Create))
            .Should().BeNull();
    }
}
