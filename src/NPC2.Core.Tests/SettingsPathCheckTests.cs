using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

[Collection("CaseInsensitivePath")]
public sealed class SettingsPathCheckTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"Npc2SettingsPaths_{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    private sealed class CapturingNotifier : IUserNotifier
    {
        public List<string> PathWarnings { get; } = new();

        public void ShowWarning(string message, string title)
        {
            if (title == SettingsPathCheck.WarningTitle)
            {
                lock (PathWarnings)
                {
                    PathWarnings.Add(message);
                }
            }
        }

        public void ShowError(string message, string title) { }
    }

    [Fact]
    public void DriveLetterPathIsReportedWithSettingAndValue()
    {
        var settings = new Settings { ModsFolder = @"C:\Modding\mods" };

        SettingsPathCheck.Find(settings).Should().ContainSingle()
            .Which.Should().Be(new UnusablePath("ModsFolder", @"C:\Modding\mods", "a drive-letter path"));
    }

    [Fact]
    public void UncPathIsReported()
    {
        var settings = new Settings { MugshotsFolder = @"\\nas\share\mugshots" };

        SettingsPathCheck.Find(settings).Should().ContainSingle().Which.Reason.Should().Be("a UNC path");
    }

    [Fact]
    public void BackslashInARelativePathIsReported()
    {
        var settings = new Settings { OutputDirectory = @"NPC\Output" };

        SettingsPathCheck.Find(settings).Should().ContainSingle().Which.Reason.Should().Be("a path containing a backslash");
    }

    [Fact]
    public void MissingDriveLetterPathFailsAndMissingBackslashPathIsOnlyAHint()
    {
        var settings = new Settings { ModsFolder = @"C:\mods", OutputDirectory = @"NPC\Output" };

        SettingsPathCheck.Find(settings).Should().BeEquivalentTo(new[]
        {
            new UnusablePath("ModsFolder", @"C:\mods", "a drive-letter path"),
            new UnusablePath("OutputDirectory", @"NPC\Output", "a path containing a backslash", Hint: true),
        });
    }

    [Fact]
    public void ExistingPathsAreNeverFlagged()
    {
        string driveLike = $@"C:\Npc2Exists_{Guid.NewGuid():N}";
        string backslashed = Path.Combine(Path.GetTempPath(), $@"Npc2Back_{Guid.NewGuid():N}\mods");
        Directory.CreateDirectory(driveLike);
        Directory.CreateDirectory(backslashed);
        try
        {
            SettingsPathCheck.Find(new Settings { ModsFolder = driveLike, OutputDirectory = backslashed }).Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(driveLike);
            Directory.Delete(backslashed);
        }
    }

    [Fact]
    public void ModFolderPathsAreReportedUnderTheModName()
    {
        var settings = new Settings
        {
            ModSettings = new List<ModSetting>
            {
                new() { DisplayName = "Some Mod", CorrespondingFolderPaths = new List<string> { "/mods/Some Mod", @"D:\mods\Some Mod" } },
            },
        };

        SettingsPathCheck.Find(settings).Should().ContainSingle()
            .Which.Setting.Should().Be("ModSettings[Some Mod].CorrespondingFolderPaths");
    }

    [Fact]
    public void CleanLinuxPathsAreNotReported()
    {
        var settings = new Settings
        {
            ModsFolder = "/home/u/amethyst/mods",
            SkyrimGamePath = "/home/u/.local/share/Steam/steamapps/common/Skyrim Special Edition/Data",
            OutputDirectory = "NPC Output",
        };

        SettingsPathCheck.Find(settings).Should().BeEmpty();
    }

    [Fact]
    public void LoadingSettingsWarnsPerPathAndCountsThem()
    {
        FormKeyTypeConverter.Register();
        var saved = new Settings { ModsFolder = @"C:\mods", SkyrimGamePath = @"C:\Skyrim\Data", OutputDirectory = "/out" };
        JSONhandler.SaveJSONFile<Settings>(saved, _path, out bool ok, out string? error);
        ok.Should().BeTrue(error);
        var notifier = new CapturingNotifier();
        IUserNotifier previous = UserNotification.Current;
        UserNotification.Current = notifier;
        try
        {
            Settings loaded = SettingsLoader.Load(_path, out _);

            loaded.ModsFolder.Should().Be(@"C:\mods");
            loaded.SkyrimGamePath.Should().Be(@"C:\Skyrim\Data");
        }
        finally
        {
            UserNotification.Current = previous;
        }

        notifier.PathWarnings.Should().HaveCount(3);
        notifier.PathWarnings.Should().Contain(m => m.Contains("ModsFolder") && m.Contains(@"C:\mods"));
        notifier.PathWarnings.Should().Contain(m => m.Contains("SkyrimGamePath") && m.Contains(@"C:\Skyrim\Data"));
        notifier.PathWarnings.Last().Should().StartWith("2 stored path(s)");
    }
}
