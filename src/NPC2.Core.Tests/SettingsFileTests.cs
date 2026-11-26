using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class SettingsFileTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string SettingsPath => Path.Combine(_dir.Path, "Settings.json");

    [Fact]
    public void SaveKeepsTheReplacedFileAsATimestampedBackup()
    {
        File.WriteAllText(SettingsPath, "{\"ProgramVersion\":\"before\"}");

        SettingsFile.Save(new Settings { ProgramVersion = "after" }, SettingsPath, out bool ok, out string error);

        ok.Should().BeTrue(error);
        string backup = SettingsFile.Backups(SettingsPath).Should().ContainSingle().Subject;
        Path.GetFileName(backup).Should().MatchRegex(@"^Settings\.json\.\d{8}-\d{6}\.bak$");
        File.ReadAllText(backup).Should().Contain("before");
        File.Exists(SettingsPath + ".bak").Should().BeFalse();
    }

    [Fact]
    public void SaveWithoutAnExistingFileMakesNoBackup()
    {
        SettingsFile.Save(new Settings(), SettingsPath, out bool ok, out string error);

        ok.Should().BeTrue(error);
        SettingsFile.Backups(SettingsPath).Should().BeEmpty();
    }

    [Fact]
    public void SaveKeepsOnlyTheNewestBackups()
    {
        File.WriteAllText(SettingsPath, "{}");
        for (int i = 1; i <= 7; i++)
        {
            File.WriteAllText($"{SettingsPath}.2020010{i}-000000.bak", "old");
        }

        SettingsFile.Save(new Settings(), SettingsPath, out bool ok, out string error);

        ok.Should().BeTrue(error);
        List<string> kept = SettingsFile.Backups(SettingsPath).Select(Path.GetFileName).ToList()!;
        kept.Should().HaveCount(SettingsFile.KeptBackups);
        kept[0].Should().NotContain("2020");
        kept.Should().Contain("Settings.json.20200107-000000.bak").And.NotContain("Settings.json.20200101-000000.bak");
    }

    [Fact]
    public void UnknownFieldsSurviveALoadAndSave()
    {
        File.WriteAllText(SettingsPath, """
            {
              "FromNewerBuild": {"a": [1, 2]},
              "ModSettings": [{"DisplayName": "M", "AlsoFromNewerBuild": "x"}]
            }
            """);

        Settings loaded = SettingsLoader.Load(SettingsPath, out _);
        SettingsFile.Save(loaded, SettingsPath, out bool ok, out string error);

        ok.Should().BeTrue(error);
        string json = File.ReadAllText(SettingsPath);
        json.Should().Contain("\"FromNewerBuild\"").And.Contain("\"AlsoFromNewerBuild\": \"x\"");
        Settings reloaded = SettingsLoader.Load(SettingsPath, out _);
        reloaded.ExtensionData.Should().ContainKey("FromNewerBuild");
        reloaded.ModSettings.Single().ExtensionData.Should().ContainKey("AlsoFromNewerBuild");
    }

    [Fact]
    public void RetiredModSettingFieldsAreNotCarriedForward()
    {
        File.WriteAllText(SettingsPath, """{"ModSettings": [{"DisplayName": "M", "MugShotFolderPath": "/m"}]}""");

        ModSetting mod = SettingsLoader.Load(SettingsPath, out _).ModSettings.Single();

        mod.MugShotFolderPaths.Should().Equal("/m");
        mod.ExtensionData.Should().BeNullOrEmpty();
    }
}
