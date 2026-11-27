using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;
using CliApp = NPC2.Cli.Cli;

namespace NPC2.Core.Tests;

[Collection("CaseInsensitivePath")]
public sealed class SettingsCommandTests : IDisposable
{
    private static readonly FormKey Existing = FormKey.Factory("000800:Some.esp");
    private static readonly FormKey Added = FormKey.Factory("000801:Some.esp");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "Npc2SettingsCmd_" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _console = new();
    private readonly TextWriter _originalOut = Console.Out;
    private readonly TextWriter _originalError = Console.Error;
    private readonly string _originalAppData = AppData.Directory;
    private readonly string _settingsPath;
    private readonly string _choicesPath;

    public SettingsCommandTests()
    {
        Directory.CreateDirectory(_root);
        _settingsPath = Path.Combine(_root, "Settings.json");
        _choicesPath = Path.Combine(_root, "choices.json");
        Console.SetOut(_console);
        Console.SetError(_console);
        FormKeyTypeConverter.Register();
        var settings = new Settings
        {
            ModsFolder = _root,
            OutputDirectory = _root,
            ModSettings = new() { new ModSetting { DisplayName = "Known Mod" } },
            SelectedAppearanceMods = new() { [Existing] = ("Known Mod", Existing) },
        };
        JSONhandler.SaveJSONFile<Settings>(settings, _settingsPath, out bool ok, out string error);
        ok.Should().BeTrue(error);
    }

    public void Dispose()
    {
        Console.SetOut(_originalOut);
        Console.SetError(_originalError);
        AppData.Directory = _originalAppData;
        Directory.Delete(_root, recursive: true);
    }

    private void WriteChoices(string mod) => File.WriteAllText(_choicesPath,
        $$$"""{"{{{Added}}}": {"ModName": "{{{mod}}}", "SourceNpcFormKey": "{{{Added}}}"}}""");

    [Fact]
    public void ShowPrintsTheSummary()
    {
        int exit = SettingsCommand.Run(["show", "-s", _settingsPath]);

        exit.Should().Be(CliApp.ExitOk);
        string output = _console.ToString();
        output.Should().Contain("Mods folder:     " + _root).And.Contain("Patching mode:   CreateAndPatch");
        output.Should().Contain("Mods:            1").And.Contain("Selections:      1");
    }

    [Fact]
    public void ShowFailsOnAMissingFile()
    {
        SettingsCommand.Run(["show", "-s", Path.Combine(_root, "nope.json")]).Should().Be(CliApp.ExitFailure);
    }

    [Fact]
    public void ImportAddsTheSelectionAndKeepsATimestampedBackup()
    {
        WriteChoices("Known Mod");

        int exit = SettingsCommand.Run(["import", "-s", _settingsPath, _choicesPath]);

        exit.Should().Be(CliApp.ExitOk, _console.ToString());
        Settings saved = SettingsLoader.Load(_settingsPath, out _);
        saved.SelectedAppearanceMods.Should().ContainKey(Added).WhoseValue.Should().Be(("Known Mod", Added));
        saved.SelectedAppearanceMods.Should().ContainKey(Existing);
        NPC2.Core.Services.SettingsFile.Backups(_settingsPath).Should().ContainSingle();
    }

    [Fact]
    public void ImportRefusesAnUnknownModAndWritesNothing()
    {
        WriteChoices("Missing Mod");
        string before = File.ReadAllText(_settingsPath);

        int exit = SettingsCommand.Run(["import", "-s", _settingsPath, _choicesPath]);

        exit.Should().Be(CliApp.ExitFailure);
        _console.ToString().Should().Contain($"{Added}: mod 'Missing Mod' is not in ModSettings");
        File.ReadAllText(_settingsPath).Should().Be(before);
        NPC2.Core.Services.SettingsFile.Backups(_settingsPath).Should().BeEmpty();
    }

    [Fact]
    public void ImportStoresTheModsOwnSpellingAndRegistersTheSharedAppearance()
    {
        var target = FormKey.Factory("000802:Some.esp");
        File.WriteAllText(_choicesPath,
            $$$"""{"{{{target}}}": {"ModName": "known MOD", "SourceNpcFormKey": "{{{Added}}}"}}""");

        int exit = SettingsCommand.Run(["import", "-s", _settingsPath, _choicesPath]);

        exit.Should().Be(CliApp.ExitOk, _console.ToString());
        Settings saved = SettingsLoader.Load(_settingsPath, out _);
        saved.SelectedAppearanceMods[target].Should().Be(("Known Mod", Added));
        saved.GuestAppearances[target].Should().ContainSingle().Which.Should().Be(("Known Mod", Added, Added.ToString()));
    }

    [Fact]
    public void ImportDoesNotRegisterAnNpcAsItsOwnGuest()
    {
        WriteChoices("Known Mod");

        SettingsCommand.Run(["import", "-s", _settingsPath, _choicesPath]).Should().Be(CliApp.ExitOk, _console.ToString());

        SettingsLoader.Load(_settingsPath, out _).GuestAppearances.Should().NotContainKey(Added);
    }

    [Fact]
    public void ImportWarnsWhenTwoSpellingsNameTheSameNpc()
    {
        File.WriteAllText(_choicesPath, $$$"""
            {"{{{Added}}}": {"ModName": "Known Mod", "SourceNpcFormKey": "{{{Added}}}"},
             "{{{Added.ID:X6}}}:{{{Added.ModKey.FileName.ToString().ToLowerInvariant()}}}": {"ModName": "Known Mod", "SourceNpcFormKey": "{{{Added}}}"}}
            """);

        int exit = SettingsCommand.Run(["import", "-s", _settingsPath, _choicesPath]);

        exit.Should().Be(CliApp.ExitOk, _console.ToString());
        _console.ToString().Should().Contain("are the same NPC");
    }
}
