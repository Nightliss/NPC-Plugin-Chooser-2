using System.Runtime.Versioning;
using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.ModIssues;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Core.Tests;

[Collection(StaticStateGroup.Name)]
public sealed class IssuesCommandTests : IDisposable
{
    private static readonly ModKey SkyrimEsm = ModKey.FromFileName("Skyrim.esm");
    private static readonly ModKey NpcPlugin = ModKey.FromFileName("NPC2TestNpcs.esp");

    private readonly ITestOutputHelper _output;
    private readonly StringWriter _console = new();
    private readonly TextWriter _originalOut = Console.Out;
    private readonly TextWriter _originalError = Console.Error;
    private readonly string _originalAppData = AppData.Directory;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Npc2IssuesTest_" + Guid.NewGuid().ToString("N"));

    public IssuesCommandTests(ITestOutputHelper output)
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
    private string CsvFile => Path.Combine(_root, "issues.csv");

    private string _faceGenMesh = string.Empty;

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
        npc.HeadParts.Add(npcs.HeadParts.AddNew());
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

        _faceGenMesh = GamePath.Combine(ModFolder, meshSub ?? string.Empty) ?? throw new InvalidOperationException(meshSub);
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

    [Fact]
    public async Task WritesTheHeaderAndARowForAnNpcWhoseFaceGenMeshWentMissing()
    {
        FormKey npcKey = WriteGame();
        WriteSettings();
        (await ScanCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile }))
            .Should().Be(Cli.Cli.ExitOk, _console.ToString());

        File.Delete(_faceGenMesh);

        int exit = await IssuesCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile, "-o", CsvFile });

        exit.Should().Be(Cli.Cli.ExitOk, _console.ToString());
        string[] lines = File.ReadAllLines(CsvFile);
        lines[0].Should().Be(ModIssueCsvWriter.Header);
        lines.Should().Contain(l => l.StartsWith("TestMod,NPC,Missing FaceGen mesh," + npcKey, StringComparison.Ordinal));
        _console.ToString().Should().Contain("Missing FaceGen mesh: 1").And.Contain("Issues: ");
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task FailsWithoutLeavingAFileWhenTheOutputPathIsUnwritable()
    {
        WriteGame();
        WriteSettings();
        (await ScanCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile }))
            .Should().Be(Cli.Cli.ExitOk, _console.ToString());
        string lockedDir = Path.Combine(_root, "Locked");
        Directory.CreateDirectory(lockedDir);
        File.SetUnixFileMode(lockedDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        string output = Path.Combine(lockedDir, "issues.csv");

        try
        {
            int exit = await IssuesCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile, "-o", output });

            exit.Should().Be(Cli.Cli.ExitFailure, _console.ToString());
            _console.ToString().Should().Contain("cannot write");
            Directory.GetFileSystemEntries(lockedDir).Should().BeEmpty();
        }
        finally
        {
            File.SetUnixFileMode(lockedDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task TwoRunsWriteByteIdenticalCsvsAndAppStateGoesNextToTheSettingsFile()
    {
        WriteGame();
        WriteSettings();
        (await ScanCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile }))
            .Should().Be(Cli.Cli.ExitOk, _console.ToString());
        File.Delete(_faceGenMesh);
        string second = Path.Combine(_root, "issues2.csv");

        await IssuesCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile, "-o", CsvFile });
        await IssuesCommand.RunAsync(new[] { "-s", SettingsFile, "-d", DataFolder, "-l", LoadOrderFile, "-o", second });

        File.ReadAllBytes(second).Should().Equal(File.ReadAllBytes(CsvFile));
        AppData.Directory.Should().Be(_root);
    }

    [Fact]
    public async Task RequiresAnOutputFile()
    {
        int exit = await IssuesCommand.RunAsync(new[] { "-s", SettingsFile });

        exit.Should().Be(Cli.Cli.ExitUsage);
    }
}
