using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Core.Tests;

[Collection(StaticStateGroup.Name)]
public sealed class ScanCommandTests : IDisposable
{
    private static readonly ModKey SkyrimEsm = ModKey.FromFileName("Skyrim.esm");
    private static readonly ModKey NpcPlugin = ModKey.FromFileName("NPC2TestNpcs.esp");

    private static readonly string[] UnknownOption = { "--nope" };

    private readonly ITestOutputHelper _output;
    private readonly StringWriter _console = new();
    private readonly TextWriter _originalOut = Console.Out;
    private readonly TextWriter _originalError = Console.Error;
    private readonly string _originalAppData = AppData.Directory;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Npc2ScanTest_" + Guid.NewGuid().ToString("N"));

    public ScanCommandTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_root);
        Console.SetOut(_console);
        Console.SetError(_console);
    }

    public void Dispose()
    {
        Console.SetOut(_originalOut);
        Console.SetError(_originalError);
        AppData.Directory = _originalAppData;
        _output.WriteLine(_console.ToString());
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private string DataFolder => Path.Combine(_root, "Data");
    private string ModsFolder => Path.Combine(_root, "Mods");
    private string ModFolder => Path.Combine(ModsFolder, "TestMod");
    private string LoadOrderFile => Path.Combine(_root, "plugins.txt");
    private string SettingsFile => Path.Combine(_root, "Settings.json");

    private FormKey WriteGame()
    {
        Directory.CreateDirectory(DataFolder);
        Directory.CreateDirectory(ModFolder);
        ModKey[] writeOrder = new[] { SkyrimEsm, NpcPlugin };

        var skyrim = new SkyrimMod(SkyrimEsm, SkyrimRelease.SkyrimSE);
        skyrim.ModHeader.Flags |= SkyrimModHeader.HeaderFlag.Master;
        var nordRace = new Race(FormKey.Factory("013746:Skyrim.esm"), SkyrimRelease.SkyrimSE) { EditorID = "NordRace", Flags = Race.Flag.FaceGenHead };
        skyrim.Races.Add(nordRace);
        skyrim.BeginWrite.ToPath(Path.Combine(DataFolder, SkyrimEsm.FileName)).WithLoadOrder(writeOrder).WithNoDataFolder().Write();

        var npcs = new SkyrimMod(NpcPlugin, SkyrimRelease.SkyrimSE);
        Npc npc = npcs.Npcs.AddNew();
        npc.EditorID = "Npc2TestNpc";
        npc.Name = "Npc2 Test Npc";
        npc.Race.SetTo(nordRace);
        string npcPath = Path.Combine(ModFolder, NpcPlugin.FileName);
        npcs.BeginWrite.ToPath(npcPath).WithLoadOrder(writeOrder).WithNoDataFolder().Write();
        File.Copy(npcPath, Path.Combine(DataFolder, NpcPlugin.FileName));

        (string? meshSub, string? texSub) = Auxilliary.GetFaceGenSubPathStrings(npc.FormKey, regularized: true);
        foreach (string? sub in new[] { meshSub, texSub })
        {
            string path = GamePath.Combine(ModFolder, sub ?? string.Empty) ?? throw new InvalidOperationException(sub);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "placeholder");
        }

        File.WriteAllText(LoadOrderFile, $"*{NpcPlugin.FileName}\n");
        return npc.FormKey;
    }

    private void WriteSettings()
    {
        var settings = new Settings
        {
            SkyrimRelease = SkyrimRelease.SkyrimSE,
            SkyrimGamePath = DataFolder,
            ModsFolder = ModsFolder,
            OutputPluginName = "NPC2TestOut",
        };
        JSONhandler.SaveJSONFile(settings, SettingsFile, out bool success, out string exception);
        success.Should().BeTrue(exception);
    }

    private Task<int> Scan(params string[] extra) =>
        ScanCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile }.Concat(extra).ToArray());

    [Fact]
    public async Task ScanAddsTheModWithItsNpcsAndKeepsATimestampedBackup()
    {
        FormKey npcKey = WriteGame();
        WriteSettings();
        string before = File.ReadAllText(SettingsFile);

        int exit = await Scan();

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        string backup = NPC2.Core.Services.SettingsFile.Backups(SettingsFile).Should().ContainSingle().Subject;
        File.ReadAllText(backup).Should().Be(before);

        Settings saved = SettingsLoader.Load(SettingsFile, out _);
        ModSetting? mod = saved.ModSettings.SingleOrDefault(m => m.DisplayName == "TestMod");
        mod.Should().NotBeNull();
        mod!.NpcFormKeys.Should().Contain(npcKey);
        mod.CorrespondingModKeys.Should().Contain(NpcPlugin);
        mod.CorrespondingFolderPaths.Should().ContainSingle().Which.Should().Be(ModFolder);
        saved.ModSettings.Should().Contain(m => m.DisplayName == ReservedModNames.BaseGame && m.IsAutoGenerated);
        saved.SkyrimGamePath.Should().Be(DataFolder);
        _console.ToString().Should().Contain("Scan: ").And.Contain("NPC(s) in total");
    }

    private void WriteSettingsWithPluginsPath(string pluginsPath)
    {
        WriteSettings();
        Settings settings = SettingsLoader.Load(SettingsFile, out _);
        settings.AmethystPluginsPath = pluginsPath;
        JSONhandler.SaveJSONFile(settings, SettingsFile, out _, out _);
    }

    private Task<int> ScanWithoutLoadOrderOption(params string[] extra) =>
        ScanCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder }.Concat(extra).ToArray());

    [Fact]
    public async Task LoadOrderFallsBackToTheSettingsPluginsPath()
    {
        WriteGame();
        WriteSettingsWithPluginsPath(LoadOrderFile);

        int exit = await ScanWithoutLoadOrderOption();

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        _console.ToString().Should().Contain(LoadOrderFile);
    }

    [Fact]
    public async Task ExplicitLoadOrderWinsOverTheSettingsPluginsPath()
    {
        WriteGame();
        WriteSettingsWithPluginsPath(Path.Combine(_root, "missing", "plugins.txt"));

        int exit = await ScanWithoutLoadOrderOption("-l", LoadOrderFile);

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
    }

    private string WriteIni(string archiveLines) => SkyrimIniTestSupport.WriteIni(_root, "[Archive]\n" + archiveLines);

    private void WriteSettingsWithIni(string iniPath)
    {
        WriteSettings();
        Settings settings = SkyrimIniTestSupport.WithIni(SettingsLoader.Load(SettingsFile, out _), iniPath);
        JSONhandler.SaveJSONFile(settings, SettingsFile, out _, out _);
    }

    [Fact]
    public async Task UnsetSkyrimIniIsLoggedWithoutAWarningSoStrictPasses()
    {
        WriteGame();
        WriteSettings();

        int exit = await Scan("--strict");

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        _console.ToString().Should().Contain(ArchiveIniListings.NoIniWarning).And.NotContain("WARNING: " + ArchiveIniListings.NoIniWarning);
    }

    [Fact]
    public async Task SkyrimIniFallsBackToTheSettingsPath()
    {
        WriteGame();
        WriteSettingsWithIni(WriteIni("sResourceArchiveList=Skyrim - Misc.bsa\n"));

        int exit = await Scan();

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        _console.ToString().Should().NotContain("No Skyrim.ini set").And.NotContain("no sResourceArchiveList");
    }

    [Fact]
    public async Task ExplicitSkyrimIniWinsOverTheSettingsPath()
    {
        WriteGame();
        WriteSettingsWithIni(Path.Combine(_root, "missing", "skyrim.ini"));

        int exit = await Scan("--ini", WriteIni("sResourceArchiveList=Skyrim - Misc.bsa\n"));

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
    }

    [Fact]
    public async Task SkyrimIniWithoutArchiveKeysIsFlaggedAsAWarning()
    {
        WriteGame();
        WriteSettings();

        int exit = await Scan("--ini", WriteIni("bLoadArchiveInMemory=1\n"));

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        _console.ToString().Should().Contain("WARNING: ").And.Contain("has no sResourceArchiveList");
    }

    [Fact]
    public async Task ReleaseWithoutAVanillaListFailsUntilAnIniIsSet()
    {
        WriteGame();
        WriteSettings();

        int exit = await Scan("-r", "SkyrimLE");

        exit.Should().Be(Cli.Cli.ExitFailure);
        _console.ToString().Should().Contain("ERROR: " + ArchiveIniListings.NoBuiltInListMessage(GameRelease.SkyrimLE));
    }

    [Theory]
    [InlineData("-l", false, "plugins.txt", "(from -l)")]
    [InlineData("-l", true, "plugins.txt", "Settings.json AmethystPluginsPath")]
    [InlineData("--ini", false, "skyrim.ini", "(from --ini)")]
    [InlineData("--ini", true, "skyrim.ini", "Settings.json SkyrimIniPath")]
    public async Task MissingFileFailsNamingThePathAndItsSource(string option, bool viaSettings, string fileName, string source)
    {
        WriteGame();
        string missing = Path.Combine(_root, "missing", fileName);
        WriteSettings();
        Settings settings = SettingsLoader.Load(SettingsFile, out _);
        if (viaSettings && option == "-l")
        {
            settings.AmethystPluginsPath = missing;
        }
        else if (viaSettings)
        {
            SkyrimIniTestSupport.WithIni(settings, missing);
        }

        JSONhandler.SaveJSONFile(settings, SettingsFile, out _, out _);

        int exit = viaSettings
            ? await ScanWithoutLoadOrderOption()
            : await ScanWithoutLoadOrderOption(option, missing);

        exit.Should().Be(Cli.Cli.ExitFailure);
        _console.ToString().Should().Contain(missing).And.Contain(source);
    }

    [Fact]
    public async Task ModlistFilterHidesModsThatAreNotEnabled()
    {
        WriteGame();
        WriteSettings();
        string modlist = Path.Combine(_root, "modlist.txt");
        File.WriteAllText(modlist, "-TestMod\n");
        Settings settings = SettingsLoader.Load(SettingsFile, out _);
        settings.FilterByActiveModsMO2 = true;
        settings.MO2ModlistPath = modlist;
        JSONhandler.SaveJSONFile(settings, SettingsFile, out _, out _);

        int exit = await Scan();

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        SettingsLoader.Load(SettingsFile, out _).ModSettings.Should().NotContain(m => m.DisplayName == "TestMod");
    }

    [Fact]
    public async Task StaleSharedAppearancesAreReportedByNpcAndCount()
    {
        WriteGame();
        WriteSettings();
        var target = FormKey.Factory("000801:Skyrim.esm");
        var gone = FormKey.Factory("000ABC:TestMod.esp");
        Settings settings = SettingsLoader.Load(SettingsFile, out _);
        settings.GuestAppearances[target] = new() { ("TestMod", gone, "Ghost") };
        settings.SelectedAppearanceMods[target] = ("TestMod", gone);
        JSONhandler.SaveJSONFile(settings, SettingsFile, out _, out _);

        int exit = await Scan();

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        string output = _console.ToString();
        output.Should().Contain("shared appearance of 'Ghost'").And.Contain(target.ToString())
            .And.Contain("its selection was cleared")
            .And.Contain("pruned 1 stale GuestAppearances and cleared 1 SelectedAppearanceMods");
        Settings saved = SettingsLoader.Load(SettingsFile, out _);
        saved.GuestAppearances.Should().NotContainKey(target);
        saved.SelectedAppearanceMods.Should().NotContainKey(target);
    }

    [Fact]
    public async Task MissingSettingsFileFails()
    {
        int exit = await ScanCommand.RunAsync(new[] { "-s", SettingsFile });

        exit.Should().Be(Cli.Cli.ExitFailure);
    }

    [Fact]
    public async Task UnknownOptionIsUsageError()
    {
        int exit = await ScanCommand.RunAsync(UnknownOption);

        exit.Should().Be(Cli.Cli.ExitUsage);
    }
}
