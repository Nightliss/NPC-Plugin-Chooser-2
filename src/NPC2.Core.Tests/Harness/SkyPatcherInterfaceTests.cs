using System.Collections;
using System.Text;
using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Harness;

/// <summary>
/// <see cref="SkyPatcherInterface"/> — emits a SkyPatcher .ini from in-memory NPC directives.
///
/// Two surfaces are covered:
///   1. <see cref="SkyPatcherInterface.FormatFormKeyForSkyPatcher"/> — a pure static formatter
///      ("000800:Skyrim.esm" -> "Skyrim.esm|800"). Tested directly, no instance needed.
///   2. The instance directive surface, driven through a provider whose <c>Status == Invalid</c>
///      (<see cref="MutagenFixtures.InvalidEnv"/>) plus a fresh in-memory <c>OutputMod</c>.
///      No Skyrim install is touched: directives are seeded against in-memory Mutagen records and
///      the resulting .ini is written to (and read back from) a <see cref="TempDir"/>.
///
/// Joins the integration collection so the culture-mutating <see cref="StaticStateGuard"/> test
/// runs serially (the guard also resets the process-global ReactiveUI schedulers / logger).
/// </summary>
[Collection(StaticStateGroup.Name)]
public class SkyPatcherInterfaceTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// An Invalid provider (no game) with a fresh in-memory output plugin named "NPCTest.esp".
    /// That is all the directive surface needs: WriteIni reads OutputMod.ModKey.Name for the
    /// .ini filename. Surrogate creation itself is <see cref="SurrogateNpcRegistryTests"/>.
    /// </summary>
    private static EnvironmentStateProvider InvalidEnvWithOutput()
    {
        EnvironmentStateProvider env = MutagenFixtures.InvalidEnv();
        env.OutputMod = new SkyrimMod(ModKey.FromName("NPCTest", ModType.Plugin), SkyrimRelease.SkyrimSE);
        return env;
    }

    private static SkyPatcherInterface NewInterface(out EnvironmentStateProvider env)
    {
        env = InvalidEnvWithOutput();
        return NewInterface(out env, out _);
    }

    private static SkyPatcherInterface NewInterface(out EnvironmentStateProvider env, out SurrogateNpcRegistry surrogates)
    {
        env = InvalidEnvWithOutput();
        surrogates = new SurrogateNpcRegistry(env);
        return new SkyPatcherInterface(env, surrogates);
    }

    /// <summary>
    /// The canonical output path WriteIni/Reinitialize use:
    /// {root}/SKSE/Plugins/SkyPatcher/npc/NPC Plugin Chooser/{OutputModName}.ini
    /// </summary>
    private static string IniPath(string root, string outputModName = "NPCTest") =>
        Path.Combine(root, "SKSE", "Plugins", "SkyPatcher", "npc", "NPC Plugin Chooser", outputModName + ".ini");

    // ── FormatFormKeyForSkyPatcher (public static, pure) ──────────────────────

    [Fact]
    public void FormatLeadingZerosTrimmedExtensionPreserved()
    {
        SkyPatcherInterface.FormatFormKeyForSkyPatcher(FormKey.Factory("000800:Skyrim.esm"))
            .Should().Be("Skyrim.esm|800");
    }

    [Fact]
    public void FormatNoLeadingZerosPassesThrough()
    {
        // 6 significant hex digits -> nothing to trim.
        SkyPatcherInterface.FormatFormKeyForSkyPatcher(FormKey.Factory("123456:Some.esp"))
            .Should().Be("Some.esp|123456");
    }

    [Fact]
    public void FormatUppercaseHexPreserved()
    {
        // IDString() is uppercase hex; the formatter must not lowercase it, and the single
        // leading zero is trimmed off "0ABCDE" -> "ABCDE".
        SkyPatcherInterface.FormatFormKeyForSkyPatcher(FormKey.Factory("0ABCDE:Mod.esp"))
            .Should().Be("Mod.esp|ABCDE");
    }

    [Fact]
    public void FormatIdZeroTrimsToEmptyAfterPipe()
    {
        // "000000".TrimStart('0') == "" -> trailing pipe with no id.
        SkyPatcherInterface.FormatFormKeyForSkyPatcher(FormKey.Factory("000000:Skyrim.esm"))
            .Should().Be("Skyrim.esm|");
    }

    [Fact]
    public void FormatNullFormKeyUsesNullModKeyName()
    {
        // FormKey.Null -> ModKey "Null.esp" (Mutagen's null sentinel) and id 0 -> trailing pipe.
        string result = SkyPatcherInterface.FormatFormKeyForSkyPatcher(FormKey.Null);
        result.Should().EndWith("|");
        result.Should().Be(FormKey.Null.ModKey.ToString() + "|");
    }

    [Theory]
    [InlineData("000001:A.esp", "A.esp|1")]
    [InlineData("00000F:A.esp", "A.esp|F")]
    [InlineData("0000F0:A.esp", "A.esp|F0")]
    [InlineData("00FF00:B.esm", "B.esm|FF00")]
    [InlineData("FFFFFF:C.esl", "C.esl|FFFFFF")]
    public void FormatTable(string fk, string expected)
    {
        SkyPatcherInterface.FormatFormKeyForSkyPatcher(FormKey.Factory(fk)).Should().Be(expected);
    }

    // ── Directive guards (early-return when target not seeded / null) ─────────

    [Fact]
    public void DirectivesOnUnseededTargetAreNoOps()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var unseeded = FormKey.Factory("00ABCD:Nope.esp");

        // No AddNpc for this key -> every directive must early-return harmlessly.
        spi.ApplyFace(unseeded, FormKey.Factory("000111:F.esp"));
        spi.ApplySkin(unseeded, FormKey.Factory("000222:S.esp"));
        spi.ApplyRace(unseeded, FormKey.Factory("000333:R.esp"));
        spi.ApplyHeight(unseeded, 1.0f);
        spi.ApplyWeight(unseeded, 50f);
        spi.ToggleGender(unseeded, Gender.Female);

        spi.HasSkinEntries().Should().BeFalse("no surrogate was ever created");
        spi.WriteIni(tmp.Path).Should().BeTrue();
        File.ReadAllText(IniPath(tmp.Path)).Should().BeEmpty();
    }

    // ── SetOutfitStandalone (record-mode outfit republishing) ─────────────────

    [Fact]
    public void SetOutfitStandaloneOnUnseededTargetCreatesTheLine()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("013295:Skyrim.esm");

        // Record mode: nothing ever calls AddNpc, so SetOutfit would
        // early-return. The standalone entry point has to mint the container itself.
        spi.SetOutfit(target, FormKey.Factory("000801:NPCTest.esp"));
        spi.HasEntries.Should().BeFalse("SetOutfit only decorates an existing surrogate line");

        spi.SetOutfitStandalone(target, FormKey.Factory("000801:NPCTest.esp"));

        spi.HasEntries.Should().BeTrue();
        spi.WriteIni(tmp.Path).Should().BeTrue();
        File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n')
            .Should().Be("filterByNPCs=Skyrim.esm|13295:outfitDefault=NPCTest.esp|801");
    }

    [Fact]
    public void SetOutfitStandaloneCommentIsWrittenAsItsOwnLineAboveTheDirective()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);

        // SkyPatcher has no trailing-comment syntax: its key regex captures everything
        // after '=' up to the next ':', so a note on the directive line would be parsed
        // as part of the outfit identifier.
        spi.SetOutfitStandalone(FormKey.Factory("013295:Skyrim.esm"), FormKey.Factory("000801:NPCTest.esp"),
            "Ataf — patched from SPID: kco_brd_DISTR.ini (line 7)");
        spi.WriteIni(tmp.Path);

        File.ReadAllLines(IniPath(tmp.Path)).Where(l => l.Length > 0).Should().Equal(
            "; Ataf — patched from SPID: kco_brd_DISTR.ini (line 7)",
            "filterByNPCs=Skyrim.esm|13295:outfitDefault=NPCTest.esp|801");
    }

    [Fact]
    public void ReinitializeClearAllGeneratedInisSweepsOtherOutputPluginsFiles()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        string dir = Path.Combine(tmp.Path, "SKSE", "Plugins", "SkyPatcher", "npc", "NPC Plugin Chooser");
        Directory.CreateDirectory(dir);

        // A previous run split into more plugins than this one will produce. The run's
        // directory clear spares non-asset folders, so SKSE\ is never touched by it.
        File.WriteAllText(Path.Combine(dir, "NPCTest.ini"), "x");
        File.WriteAllText(Path.Combine(dir, "NPCTest_2.ini"), "x");
        File.WriteAllText(Path.Combine(dir, "NPCTest_3.ini"), "x");

        spi.Reinitialize(tmp.Path, clearAllGeneratedInis: true);

        Directory.EnumerateFiles(dir, "*.ini").Should().BeEmpty();
    }

    [Fact]
    public void ReinitializeDefaultOnlyClearsTheCurrentOutputPluginsIni()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        string dir = Path.Combine(tmp.Path, "SKSE", "Plugins", "SkyPatcher", "npc", "NPC Plugin Chooser");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "NPCTest.ini"), "x");
        File.WriteAllText(Path.Combine(dir, "NPCTest_2.ini"), "x");

        // Split output: a later iteration must not delete what an earlier one wrote.
        spi.Reinitialize(tmp.Path);

        File.Exists(Path.Combine(dir, "NPCTest.ini")).Should().BeFalse();
        File.Exists(Path.Combine(dir, "NPCTest_2.ini")).Should().BeTrue();
    }

    [Fact]
    public void SetOutfitStandaloneNullArgumentsAreNoOps()
    {
        SkyPatcherInterface spi = NewInterface(out _);

        spi.SetOutfitStandalone(FormKey.Null, FormKey.Factory("000801:NPCTest.esp"));
        spi.SetOutfitStandalone(FormKey.Factory("013295:Skyrim.esm"), FormKey.Null);

        spi.HasEntries.Should().BeFalse();
    }

    [Fact]
    public void SetOutfitStandaloneOnASeededSurrogateAppendsToTheSameLine()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyFace(target, FormKey.Factory("000800:Skyrim.esm"));
        spi.SetOutfitStandalone(target, FormKey.Factory("000900:NPCTest.esp"));
        spi.WriteIni(tmp.Path);

        // One line per NPC; directives are written comma-joined in alphabetical order.
        File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n')
            .Should().Be("filterByNPCs=T.esp|801:copyVisualStyle=Skyrim.esm|800,outfitDefault=NPCTest.esp|900");
    }

    [Fact]
    public void SetOutfitStandaloneReinitializeClearsTheEntry()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        spi.SetOutfitStandalone(FormKey.Factory("013295:Skyrim.esm"), FormKey.Factory("000801:NPCTest.esp"));

        spi.Reinitialize(tmp.Path);

        spi.HasEntries.Should().BeFalse("each output plugin starts from a clean directive set");
    }

    [Fact]
    public void ApplyFaceNullFaceTemplateIsNoOp()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyFace(target, FormKey.Null); // null face -> guard returns before adding

        GetActionStrings(spi, target).Should().BeEmpty();
    }

    [Fact]
    public void ApplySkinNullSkinIsNoOp()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplySkin(target, FormKey.Null);

        GetActionStrings(spi, target).Should().BeEmpty();
    }

    [Fact]
    public void ApplyRaceNullRaceIsNoOp()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyRace(target, FormKey.Null);

        GetActionStrings(spi, target).Should().BeEmpty();
    }

    // ── Directive content (assert through WriteIni output) ────────────────────

    [Fact]
    public void ApplyFaceEmitsCopyVisualStyleDirective()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyFace(target, FormKey.Factory("000800:Skyrim.esm"));
        spi.WriteIni(tmp.Path);

        File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n')
            .Should().Be("filterByNPCs=T.esp|801:copyVisualStyle=Skyrim.esm|800");
    }

    [Fact]
    public void ApplySkinEmitsSkinDirective()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplySkin(target, FormKey.Factory("00AB12:Skins.esp"));
        GetActionStrings(spi, target).Should().ContainSingle()
            .Which.Should().Be("skin=Skins.esp|AB12");
    }

    [Fact]
    public void ApplyRaceEmitsRaceDirective()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyRace(target, FormKey.Factory("000FF0:Skyrim.esm"));
        GetActionStrings(spi, target).Should().ContainSingle()
            .Which.Should().Be("race=Skyrim.esm|FF0");
    }

    [Fact]
    public void ToggleGenderFemaleSetsFemaleFlag()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ToggleGender(target, Gender.Female);
        GetActionStrings(spi, target).Should().ContainSingle().Which.Should().Be("setFlags=female");
    }

    [Fact]
    public void ToggleGenderMaleRemovesFemaleFlag()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ToggleGender(target, Gender.Male);
        GetActionStrings(spi, target).Should().ContainSingle().Which.Should().Be("removeFlags=female");
    }

    // ── ApplyHeight / ApplyWeight: culture-invariant decimal separator ────────

    [Fact]
    public void ApplyHeightUsesInvariantDotUnderGermanCulture()
    {
        // de-DE uses ',' as the decimal separator. The directive must still use '.' because
        // SkyPatcher parses the .ini culture-invariantly.
        using StaticStateGuard g = new StaticStateGuard().WithCulture("de-DE");
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyHeight(target, 0.975f);

        GetActionStrings(spi, target).Should().ContainSingle().Which.Should().Be("height=0.975");
    }

    [Fact]
    public void ApplyWeightUsesInvariantDotUnderGermanCulture()
    {
        using StaticStateGuard g = new StaticStateGuard().WithCulture("de-DE");
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyWeight(target, 12.5f);

        GetActionStrings(spi, target).Should().ContainSingle().Which.Should().Be("weight=12.5");
    }

    [Fact]
    public void ApplyHeightIntegralValueFormatsWithoutDecimal()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.ApplyHeight(target, 1f);
        GetActionStrings(spi, target).Should().ContainSingle().Which.Should().Be("height=1");
    }

    // ── WriteIni: sorting, encoding, formatting ───────────────────────────────

    [Fact]
    public void WriteIniSortsActionStringsOrdinallyHeightThenSkinThenWeight()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        // Add out of order; WriteIni applies .Order() (ordinal) -> height < skin < weight.
        spi.ApplyWeight(target, 50f);
        spi.ApplySkin(target, FormKey.Factory("000222:Skins.esp"));
        spi.ApplyHeight(target, 1f);

        spi.WriteIni(tmp.Path).Should().BeTrue();

        string line = File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n');
        line.Should().Be("filterByNPCs=T.esp|801:height=1,skin=Skins.esp|222,weight=50");
    }

    // ── WriteIni: post-auto-split FormKey remap ───────────────────────────────

    [Fact]
    public void WriteIniWithRemapRewritesOutputPluginRefsLeavesDonorRefsUntouched()
    {
        // When the output plugin is auto-split, a surrogate that used to live in "NPCTest.esp"
        // moves to "NPCTest_2.esp" (same local id). The remap must rewrite the copyVisualStyle
        // target (an output-plugin ref) while leaving the donor skin ref alone.
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out EnvironmentStateProvider? env);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        var outputFace = FormKey.Factory("000800:NPCTest.esp"); // lives in the output plugin
        spi.ApplyFace(target, outputFace);
        spi.ApplySkin(target, FormKey.Factory("00AB12:Skins.esp")); // donor ref - must NOT move

        var remap = new Dictionary<FormKey, FormKey>
        {
            [outputFace] = FormKey.Factory("000800:NPCTest_2.esp"),
        };

        spi.WriteIni(tmp.Path, remap).Should().BeTrue();

        string line = File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n');
        line.Should().Contain("copyVisualStyle=NPCTest_2.esp|800");
        line.Should().NotContain("NPCTest.esp|800");
        line.Should().Contain("skin=Skins.esp|AB12");
    }

    [Fact]
    public void WriteIniNullRemapLeavesFormKeysUnchanged()
    {
        // The common (non-split) path passes a null remap; every FormKey is emitted verbatim.
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);
        spi.ApplyFace(target, FormKey.Factory("000800:NPCTest.esp"));

        spi.WriteIni(tmp.Path, null).Should().BeTrue();

        File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n')
            .Should().Be("filterByNPCs=T.esp|801:copyVisualStyle=NPCTest.esp|800");
    }

    [Fact]
    public void WriteIniRemapWithoutMatchingEntryIsNoOp()
    {
        // A remap that doesn't contain the referenced FormKey leaves it untouched (defensive: an
        // unrelated split entry must never alter a directive it doesn't apply to).
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);
        spi.ApplyFace(target, FormKey.Factory("000800:NPCTest.esp"));

        var remap = new Dictionary<FormKey, FormKey>
        {
            [FormKey.Factory("000999:NPCTest.esp")] = FormKey.Factory("000999:NPCTest_2.esp"),
        };

        spi.WriteIni(tmp.Path, remap).Should().BeTrue();

        File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n')
            .Should().Be("filterByNPCs=T.esp|801:copyVisualStyle=NPCTest.esp|800");
    }

    [Fact]
    public void WriteIniNoEntriesWritesEmptyFile()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);

        spi.HasSkinEntries().Should().BeFalse();
        spi.WriteIni(tmp.Path).Should().BeTrue();

        string path = IniPath(tmp.Path);
        File.Exists(path).Should().BeTrue();
        new FileInfo(path).Length.Should().Be(0);
    }

    [Fact]
    public void WriteIniWritesUtf8WithoutBom()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);
        spi.ApplyHeight(target, 1f);

        spi.WriteIni(tmp.Path).Should().BeTrue();

        byte[] bytes = File.ReadAllBytes(IniPath(tmp.Path));
        // No UTF-8 BOM (EF BB BF) prefix.
        bytes.Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF });
        Encoding.UTF8.GetString(bytes).Should().StartWith("filterByNPCs=");
    }

    [Fact]
    public void WriteIniOneLinePerEntryTerminatedWithEnvironmentNewLine()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);

        var t1 = FormKey.Factory("000801:T.esp");
        var t2 = FormKey.Factory("000802:T.esp");
        spi.AddNpc(t1);
        spi.AddNpc(t2);
        spi.ApplyHeight(t1, 1f);
        spi.ApplyHeight(t2, 2f);

        spi.WriteIni(tmp.Path).Should().BeTrue();

        string text = File.ReadAllText(IniPath(tmp.Path));
        // Two entries -> two NewLine terminators (one per entry, trailing included).
        string[] lines = text.Split(System.Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(2);
        lines.Should().Contain("filterByNPCs=T.esp|801:height=1");
        lines.Should().Contain("filterByNPCs=T.esp|802:height=2");
        text.Should().EndWith(System.Environment.NewLine);
    }

    [Fact]
    public void WriteIniCreatesNestedOutputDirectory()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        // Output directory does not exist yet; WriteIni must create the full SKSE/.../ path.
        string expectedDir = Path.GetDirectoryName(IniPath(tmp.Path))!;
        Directory.Exists(expectedDir).Should().BeFalse();

        spi.WriteIni(tmp.Path).Should().BeTrue();

        Directory.Exists(expectedDir).Should().BeTrue();
    }

    // ── HasSkinEntries ────────────────────────────────────────────────────────

    [Fact]
    public void HasSkinEntriesFalseBeforeSeedTrueAfter()
    {
        SkyPatcherInterface spi = NewInterface(out _);
        spi.HasSkinEntries().Should().BeFalse();
        spi.AddNpc(FormKey.Factory("000801:T.esp"));
        spi.HasSkinEntries().Should().BeTrue();
    }

    // ── Reinitialize ──────────────────────────────────────────────────────────

    [Fact]
    public void ReinitializeClearsAllMapsAndDeletesExistingIni()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);
        spi.ApplyHeight(target, 1f);
        spi.WriteIni(tmp.Path).Should().BeTrue();

        string iniPath = IniPath(tmp.Path);
        File.Exists(iniPath).Should().BeTrue();

        spi.Reinitialize(tmp.Path);

        // All bookkeeping cleared...
        spi.HasSkinEntries().Should().BeFalse();
        // ...and the previously-written .ini is deleted.
        File.Exists(iniPath).Should().BeFalse();
    }

    [Fact]
    public void ReinitializeNoExistingIniDoesNotThrow()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);

        Action act = () => spi.Reinitialize(tmp.Path);
        act.Should().NotThrow();
        spi.HasSkinEntries().Should().BeFalse();
    }

    [Fact]
    public void ReinitializeAllowsReseedingSameTargetAfterClear()
    {
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var target = FormKey.Factory("000801:T.esp");
        spi.AddNpc(target);

        spi.Reinitialize(tmp.Path);

        // Lines were cleared, so the same target key can be opened again without the duplicate-Add throw.
        Action reseed = () => spi.AddNpc(target);
        reseed.Should().NotThrow();
    }

    // ── Lines without directives (Recast Hybrid) ──────────────────────────────

    [Fact]
    public void WriteIniSkipsLinesWithNoDirective()
    {
        // Under Recast Hybrid every surrogate target gets a line opened, but only NPCs that need
        // race=, an outfit or Keywords end up with a directive. An empty "filterByNPCs=X:" line
        // must not be written, and HasEntries must not count it.
        using var tmp = new TempDir();
        SkyPatcherInterface spi = NewInterface(out _);
        var bare = FormKey.Factory("000801:T.esp");
        var raced = FormKey.Factory("000802:T.esp");
        spi.AddNpc(bare);
        spi.HasEntries.Should().BeFalse("an opened line with no directive writes nothing");

        spi.AddNpc(raced);
        spi.ApplyRace(raced, FormKey.Factory("000FF0:Skyrim.esm"));
        spi.HasEntries.Should().BeTrue();
        spi.WriteIni(tmp.Path).Should().BeTrue();

        File.ReadAllText(IniPath(tmp.Path)).TrimEnd('\r', '\n')
            .Should().Be("filterByNPCs=T.esp|802:race=Skyrim.esm|FF0");
    }

    private static readonly string[] Keywords = new[] { "KwA", " ", "KwB" };

    [Fact]
    public void ApplyKeywordsMapsTheSurrogateBackToItsTargetThroughTheRegistry()
    {
        SkyPatcherInterface spi = NewInterface(out _, out SurrogateNpcRegistry? surrogates);
        var target = FormKey.Factory("000801:T.esp");
        Npc surrogate = surrogates.CreateSurrogate(target,
            MutagenFixtures.NewNpc(MutagenFixtures.NewMod("Donor.esp"), editorId: "Donor"));
        spi.AddNpc(target);

        spi.ApplyKeywords(surrogate.FormKey, Keywords);

        GetActionStrings(spi, target).Should().ContainSingle().Which.Should().Be("keywordsToAdd=KwA,KwB");
    }

    // ── Reflection helper: read a seeded NPC's ActionStrings without WriteIni ──

    /// <summary>
    /// Reads the private Actions list for a seeded target via Reflect and renders each directive to
    /// its final ".ini" string (no remap applied), so the directive-content assertions can stay
    /// unchanged after Actions moved from pre-formatted strings to structural (Text, FormKeyRef)
    /// entries. The dictionary (_outputs), the NpcContainer, and the SkyPatcherAction nested types
    /// are all private; we reach them reflectively without naming the types.
    /// </summary>
    private static List<string> GetActionStrings(SkyPatcherInterface spi, FormKey target)
    {
        IDictionary outputs = Reflect.GetField<System.Collections.IDictionary>(spi, "_outputs");
        object? container = outputs[target];
        container.Should().NotBeNull("the target must have been opened via AddNpc");
        var actions = (System.Collections.IEnumerable)container!.GetType().GetProperty("Actions")!.GetValue(container)!;

        var rendered = new List<string>();
        foreach (object? action in actions)
        {
            string text = (string)action.GetType().GetProperty("Text")!.GetValue(action)!;
            object? formKeyRef = action.GetType().GetProperty("FormKeyRef")!.GetValue(action);
            rendered.Add(formKeyRef is FormKey fk
                ? text + "=" + SkyPatcherInterface.FormatFormKeyForSkyPatcher(fk)
                : text);
        }
        return rendered;
    }
}
