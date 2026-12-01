using FluentAssertions;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services.SetupValidation;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <see cref="SetupValidators"/>: the setup wizard's per-page checks. Each case is a setup mistake
/// reported on the Nexus page (docs/SetupWizardPlan-2026-10.md), reproduced on a temp folder.
/// </summary>
public sealed class SetupValidatorsTests : IDisposable
{
    private readonly TempDir _temp = new("setup");
    private static readonly string[] Contents = new[] { "+Other Mod", "-Disabled" };

    private string _root => _temp.Path;

    public void Dispose() => _temp.Dispose();

    private string Dir(params string[] parts)
    {
        string path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
        Directory.CreateDirectory(path);
        return path;
    }

    private string File(params string[] parts)
    {
        string path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, string.Empty);
        return path;
    }

    private static IEnumerable<SetupFinding> Errors(IEnumerable<SetupFinding> f) => f.Where(x => x.Severity == SetupSeverity.Error);
    private static IEnumerable<SetupFinding> Warnings(IEnumerable<SetupFinding> f) => f.Where(x => x.Severity == SetupSeverity.Warning);

    // ---- game data path

    [Fact]
    public void DataPathBlankIsAutoDetect() =>
        Errors(SetupValidators.DataFolderPath("")).Should().BeEmpty();

    [Fact]
    public void DataPathGameFolderInsteadOfDataPointsAtDataSubfolder()
    {
        File("Stock Game", "Data", "Skyrim.esm");
        List<SetupFinding> findings = SetupValidators.DataFolderPath(Path.Combine(_root, "Stock Game"));
        Errors(findings).Should().ContainSingle().Which.Message.Should().Contain(Path.Combine(_root, "Stock Game", "Data"));
    }

    [Fact]
    public void DataPathWithoutSkyrimEsmIsError() =>
        Errors(SetupValidators.DataFolderPath(Dir("NotAGame"))).Should().NotBeEmpty();

    [Fact]
    public void DataPathRealDataFolderHasNoErrors()
    {
        File("Game", "Data", "Skyrim.esm");
        Errors(SetupValidators.DataFolderPath(Path.Combine(_root, "Game", "Data"))).Should().BeEmpty();
    }

    // ---- game version

    [Fact]
    public void GameVersionVrFolderWithSeSelectedIsError()
    {
        File("VR", "SkyrimVR.exe");
        Errors(SetupValidators.GameVersion(SkyrimRelease.SkyrimSE, Path.Combine(_root, "VR"))).Should().NotBeEmpty();
    }

    [Fact]
    public void GameVersionMatchingExeIsFine()
    {
        File("SE", "SkyrimSE.exe");
        List<SetupFinding> findings = SetupValidators.GameVersion(SkyrimRelease.SkyrimSE, Path.Combine(_root, "SE"));
        Errors(findings).Should().BeEmpty();
        Warnings(findings).Should().BeEmpty();
    }

    // ---- mods folder

    [Fact]
    public void ModsFolderDataFolderPickedIsError()
    {
        string data = Dir("Game", "Data");
        Errors(SetupValidators.ModsFolder(data, data)).Should().NotBeEmpty();
    }

    [Fact]
    public void ModsFolderSingleModPickedPointsAtParent()
    {
        File("MO2", "mods", "Some Mod", "SomeMod.esp");
        List<SetupFinding> findings = SetupValidators.ModsFolder(Path.Combine(_root, "MO2", "mods", "Some Mod"), null);
        Errors(findings).Should().ContainSingle().Which.Message.Should().Contain(Path.Combine(_root, "MO2", "mods"));
    }

    // ---- modlist filter

    [Fact]
    public void ModlistFilterFromAnotherInstanceIsError()
    {
        Dir("mods", "Local Mod");
        string modlist = Path.Combine(_root, "modlist.txt");
        System.IO.File.WriteAllLines(modlist, Contents);
        Errors(SetupValidators.ModlistFilter(modlist, Path.Combine(_root, "mods"))).Should().NotBeEmpty();
    }

    private static readonly string[] Arr115 = { "+a", "-B" };
    [Fact]
    public void ModlistFilterCountsEnabledMatches()
    {
        Dir("mods", "A");
        Dir("mods", "B");
        string modlist = Path.Combine(_root, "modlist.txt");
        System.IO.File.WriteAllLines(modlist, Arr115);
        SetupValidators.ModlistFilter(modlist, Path.Combine(_root, "mods"))
            .Should().ContainSingle(f => f.Message.StartsWith("1 of the 2"));
    }

    // ---- mugshots

    [Fact]
    public void MugshotsUnextractedArchiveWarns()
    {
        File("Mugshots", "Pack.7z");
        File("Mugshots", "Mod A", "ModA.esp", "00000D62.png");
        Warnings(SetupValidators.MugshotsFolder(Path.Combine(_root, "Mugshots"), null))
            .Should().Contain(f => f.Message.Contains("not been extracted"));
    }

    [Fact]
    public void MugshotsExtraNestingLevelWarns()
    {
        File("Mugshots", "Pack Download", "Mod A", "ModA.esp", "00000D62.png");
        Warnings(SetupValidators.MugshotsFolder(Path.Combine(_root, "Mugshots"), null))
            .Should().Contain(f => f.Message.Contains("extra folder level"));
    }

    [Fact]
    public void MugshotsSingleModFolderPickedPointsAtParent()
    {
        File("Mugshots", "Mod A", "ModA.esp", "00000D62.png");
        Errors(SetupValidators.MugshotsFolder(Path.Combine(_root, "Mugshots", "Mod A"), null))
            .Should().ContainSingle().Which.Message.Should().Contain(Path.Combine(_root, "Mugshots"));
    }

    [Fact]
    public void MugshotsVanillaFolderSuggestsBaseGame()
    {
        File("Mugshots", "Vanilla", "Skyrim.esm", "00013BBF.png");
        SetupValidators.MugshotsFolder(Path.Combine(_root, "Mugshots"), null)
            .Should().Contain(f => f.Message.Contains("Base Game"));
    }

    [Fact]
    public void MugshotsMatchRateAgainstModsFolder()
    {
        File("Mugshots", "Mod A", "ModA.esp", "1.png");
        File("Mugshots", "Mod B", "ModB.esp", "1.png");
        Dir("mods", "mod a");
        List<SetupFinding> findings = SetupValidators.MugshotsFolder(Path.Combine(_root, "Mugshots"), Path.Combine(_root, "mods"));
        Errors(findings).Should().BeEmpty();
        findings.Should().Contain(f => f.Message.StartsWith("1 of 2"));
    }

    // ---- output

    [Fact]
    public void OutputBareNameResolvesIntoModsFolder() =>
        SetupValidators.ResolveOutputDirectory("NPC Output", "/profile/mods").Should().Be("/profile/mods/NPC Output");

    [Fact]
    public void OutputCurlyBracesIsError() =>
        Errors(SetupValidators.OutputDirectory("NPC {Output}", Dir("mods"), null)).Should().NotBeEmpty();

    [Fact]
    public void OutputIntoDataFolderIsError()
    {
        string data = Dir("Game", "Data");
        Errors(SetupValidators.OutputDirectory(Path.Combine(data, "NPC"), Dir("mods"), data))
            .Should().NotBeEmpty();
    }

    [Fact]
    public void OutputModsFolderItselfIsError()
    {
        string mods = Dir("mods");
        Errors(SetupValidators.OutputDirectory(mods, mods, null)).Should().NotBeEmpty();
    }

    [Fact]
    public void OutputBareNameWithoutModsFolderIsError() =>
        Errors(SetupValidators.OutputDirectory("NPC Output", "", null)).Should().NotBeEmpty();

    [Fact]
    public void OutputNewFolderInsideModsFolderIsFine()
    {
        string mods = Dir("mods");
        List<SetupFinding> findings = SetupValidators.OutputDirectory("NPC Output", mods, null);
        Errors(findings).Should().BeEmpty();
        Warnings(findings).Should().BeEmpty();
    }

    private static readonly string[] Arr206 = { "Skyrim.esm", "npc.esp" };
    [Fact]
    public void PluginNameSameStemAsAnEsmDoesNotWarn() =>
        Warnings(SetupValidators.OutputPluginName("Skyrim", Arr206))
            .Should().BeEmpty("Skyrim.esp is not Skyrim.esm");

    private static readonly string[] Arr211 = { "Skyrim.esm", "npc.esp" };
    [Fact]
    public void PluginNameCollidesWithLoadOrderPluginWarns() =>
        Warnings(SetupValidators.OutputPluginName("NPC.esp", Arr211)).Should().NotBeEmpty();

    [Fact]
    public void PluginNameInvalidCharactersIsError() =>
        Errors(SetupValidators.OutputPluginName("NPC/Out", null)).Should().NotBeEmpty();
}
