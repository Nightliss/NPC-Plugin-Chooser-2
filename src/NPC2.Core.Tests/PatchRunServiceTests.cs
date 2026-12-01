using Autofac;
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

/// <summary>
/// Runs <see cref="PatchRunService"/> through the CLI's composition root against a synthetic game:
/// a Data folder holding a one-record Skyrim.esm and one NPC plugin, a plugins.txt, no registry
/// and no Skyrim install. Pins the -d / -l / -o seams and that a headless patch writes a plugin.
/// </summary>
[Collection(StaticStateGroup.Name)]
public sealed class PatchRunServiceTests : IDisposable
{
    private static readonly ModKey SkyrimEsm = ModKey.FromFileName("Skyrim.esm");
    private static readonly ModKey NpcPlugin = ModKey.FromFileName("NPC2TestNpcs.esp");

    private readonly ITestOutputHelper _output;
    private readonly StringWriter _console = new();
    private readonly TextWriter _originalOut = Console.Out;
    private readonly TextWriter _originalError = Console.Error;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Npc2CliTest_" + Guid.NewGuid().ToString("N"));

    public PatchRunServiceTests(ITestOutputHelper output)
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
        _output.WriteLine(_console.ToString());
        try { Directory.Delete(_root, true); }
        catch { /* a binary overlay may still hold a memory map */ }
    }

    private string DataFolder => Path.Combine(_root, "Data");
    private string ModFolder => Path.Combine(_root, "Mods", "TestMod");
    private string OutputFolder => Path.Combine(_root, "Output");
    private string LoadOrderFile => Path.Combine(_root, "plugins.txt");

    private FormKey WriteGame()
    {
        Directory.CreateDirectory(DataFolder);
        Directory.CreateDirectory(ModFolder);
        ModKey[] writeOrder = new[] { SkyrimEsm, NpcPlugin };

        var skyrim = new SkyrimMod(SkyrimEsm, SkyrimRelease.SkyrimSE);
        skyrim.ModHeader.Flags |= SkyrimModHeader.HeaderFlag.Master;
        var nordRace = new Race(FormKey.Factory("013746:Skyrim.esm"), SkyrimRelease.SkyrimSE) { EditorID = "NordRace" };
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

    private Settings NewSettings() => new()
    {
        SkyrimRelease = SkyrimRelease.SkyrimSE,
        SkyrimGamePath = DataFolder,
        OutputPluginName = "NPC2TestOut",
        OutputDirectory = OutputFolder,
        ModsFolder = string.Empty,
        PatchingMode = PatchingMode.Create,
        OutputBackend = OutputBackend.ESP,
        DefaultRecordOverrideHandlingMode = RecordOverrideHandlingMode.Ignore,
        DefaultMaxNestedIntervalDepth = 2,
        LocalizationLanguage = null,
        BatFilePreCommands = string.Empty,
        BatFilePostCommands = string.Empty,
    };

    private EnvironmentStateProvider NewEnvironment(Settings settings)
    {
        var env = new EnvironmentStateProvider { LoadOrderFileOverride = LoadOrderFile };
        env.SetEnvironmentTarget(settings.SkyrimRelease, settings.SkyrimGamePath, settings.OutputPluginName, OutputFolder);
        env.UpdateEnvironment();
        return env;
    }

    private Settings SelfSelectedSettings(FormKey npcKey)
    {
        Settings settings = NewSettings();
        settings.ModSettings = new List<ModSetting>
        {
            new()
            {
                DisplayName = "TestMod",
                CorrespondingModKeys = new List<ModKey> { NpcPlugin },
                CorrespondingFolderPaths = new List<string> { ModFolder },
                MergeInDependencyRecords = false,
                IncludeOutfits = false,
                CopyAssets = true,
                ModRecordOverrideHandlingMode = RecordOverrideHandlingMode.Ignore,
            }
        };
        settings.SelectedAppearanceMods = new Dictionary<FormKey, (string, FormKey)> { [npcKey] = ("TestMod", npcKey) };
        return settings;
    }

    [Fact]
    public async Task NoModSettingsReportsErrorAndWritesNothing()
    {
        WriteGame();
        Settings settings = NewSettings();
        EnvironmentStateProvider env = NewEnvironment(settings);
        env.Status.Should().Be(EnvironmentStateProvider.EnvironmentStatus.Valid, env.EnvironmentBuilderError);

        var host = new ConsolePatchHost(verbose: true, strict: false);
        using Autofac.IContainer container = CliComposition.Build(settings, env, host);

        PatchRunOutcome outcome = await container.Resolve<PatchRunService>().RunAsync(Patcher.AllNpcsGroup, host, CancellationToken.None);

        outcome.Should().Be(PatchRunOutcome.NoModSettings);
        host.ErrorCount.Should().Be(1);
        Directory.Exists(OutputFolder).Should().BeFalse();
    }

    [Fact]
    public async Task UnusableArchiveListStopsThePatchBeforeAnythingIsWritten()
    {
        WriteGame();
        Settings settings = NewSettings();
        string ini = SkyrimIniTestSupport.WriteIni(_root, "[General]\nsLanguage=ENGLISH\n");
        var env = new EnvironmentStateProvider { LoadOrderFileOverride = LoadOrderFile, SkyrimIniOverride = ini };
        env.SetEnvironmentTarget(settings.SkyrimRelease, settings.SkyrimGamePath, settings.OutputPluginName, OutputFolder);
        env.UpdateEnvironment();
        env.Status.Should().Be(EnvironmentStateProvider.EnvironmentStatus.Valid, env.EnvironmentBuilderError);

        var host = new ConsolePatchHost(verbose: true, strict: false);
        using Autofac.IContainer container = CliComposition.Build(settings, env, host);

        PatchRunOutcome outcome = await container.Resolve<PatchRunService>().RunAsync(Patcher.AllNpcsGroup, host, CancellationToken.None);

        outcome.Should().Be(PatchRunOutcome.ArchiveListUnusable);
        host.ErrorCount.Should().Be(1);
        _console.ToString().Should().Contain(ArchiveIniListings.NoArchiveKeysWarning(ini));
        Directory.Exists(OutputFolder).Should().BeFalse();
    }

    [Fact]
    public async Task SelfSelectionWritesOutputPluginFromTheGivenDataFolderAndLoadOrder()
    {
        FormKey npcKey = WriteGame();
        Settings settings = SelfSelectedSettings(npcKey);

        EnvironmentStateProvider env = NewEnvironment(settings);
        env.Status.Should().Be(EnvironmentStateProvider.EnvironmentStatus.Valid, env.EnvironmentBuilderError);
        env.LoadOrderModKeys.Should().Contain(NpcPlugin, "plugins.txt names it");
        env.LoadOrderFilePath.Should().Be(LoadOrderFile);

        var host = new ConsolePatchHost(verbose: true, strict: false);
        using Autofac.IContainer container = CliComposition.Build(settings, env, host);
        PatchRunOutcome outcome = await container.Resolve<PatchRunService>().RunAsync(Patcher.AllNpcsGroup, host, CancellationToken.None);

        _output.WriteLine($"outcome={outcome} errors={host.ErrorCount} warnings={host.WarningCount}");
        outcome.Should().Be(PatchRunOutcome.Completed);
        host.ErrorCount.Should().Be(0);

        string outPlugin = Path.Combine(OutputFolder, "NPC2TestOut.esp");
        File.Exists(outPlugin).Should().BeTrue();
        using ISkyrimModDisposableGetter output = SkyrimMod.CreateFromBinaryOverlay(outPlugin, SkyrimRelease.SkyrimSE);
        output.Npcs.Select(n => n.EditorID).Should().Contain("Npc2TestNpc");
    }

    [Fact]
    public async Task DisposingTheContainerLeavesTheCallersEnvironmentUsable()
    {
        FormKey npcKey = WriteGame();
        Settings settings = SelfSelectedSettings(npcKey);
        EnvironmentStateProvider env = NewEnvironment(settings);
        var host = new ConsolePatchHost(verbose: false, strict: false);

        using (Autofac.IContainer first = CliComposition.Build(settings, env, host))
        {
            (await first.Resolve<PatchRunService>().RunAsync(Patcher.AllNpcsGroup, host, CancellationToken.None)).Should().Be(PatchRunOutcome.Completed);
        }

        using Autofac.IContainer second = CliComposition.Build(settings, env, host);
        second.Resolve<Auxilliary>();
        Action subscribe = () => env.OnEnvironmentUpdated.Subscribe(_ => { }).Dispose();
        subscribe.Should().NotThrow();
        env.UpdateEnvironment();
        await Task.Delay(200);
    }
}
