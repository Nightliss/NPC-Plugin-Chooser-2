using FluentAssertions;
using NPC2.Core.Services;
using NPC2.Core.Services.SetupValidation;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class AmethystLayoutTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Npc2Amethyst_" + Guid.NewGuid().ToString("N"));
    private readonly string? _previousConfigHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");

    public AmethystLayoutTests()
    {
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(_root, "config"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", _previousConfigHome);
        Directory.Delete(_root, true);
    }

    private void WriteGlobalVfsSetting(string json)
    {
        string dir = Path.Combine(_root, "config", "AmethystModManager", "games", "Skyrim Special Edition");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "game_settings.json"), json);
    }

    private static string PublishView(string profile)
    {
        string viewData = Path.Combine(profile, ".amethyst-vfs", "view", "Data");
        Directory.CreateDirectory(viewData);
        File.WriteAllText(Path.Combine(profile, ".amethyst-vfs", "manifest.json"), "{}");
        return viewData;
    }

    private string MakeProfile(string instance, string name, string modsTarget)
    {
        string profile = Path.Combine(_root, instance, "profiles", name);
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Some Mod\n");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), "*Some.esp\n");
        Directory.CreateSymbolicLink(Path.Combine(profile, "mods"), modsTarget);
        return profile;
    }

    private string MakeWabbajackMods()
    {
        string mods = Path.Combine(_root, "wabbajack", "root", "mods");
        Directory.CreateDirectory(Path.Combine(mods, "Some Mod"));
        File.WriteAllText(Path.Combine(mods, "Some Mod", "Some.esp"), string.Empty);
        return mods;
    }

    [Fact]
    public void PlainProfileWithSymlinkedModsIsRecognised()
    {
        string profile = MakeProfile("inst", "Default", MakeWabbajackMods());

        AmethystProfile? read = AmethystLayout.TryReadProfile(profile);

        read.Should().NotBeNull();
        read!.ModlistPath.Should().Be(Path.Combine(profile, "modlist.txt"));
        read.PluginsPath.Should().Be(Path.Combine(profile, "plugins.txt"));
        read.VfsDataFolder.Should().BeNull();
    }

    [Fact]
    public void GroupProfileWithASymlinkFarmIsRecognised()
    {
        string farm = Path.Combine(_root, "group", "mods");
        Directory.CreateDirectory(farm);
        Directory.CreateSymbolicLink(Path.Combine(farm, "Some Mod"), Directory.CreateDirectory(Path.Combine(_root, "elsewhere", "Some Mod")).FullName);
        string profile = Path.Combine(_root, "inst", "profiles", "Group");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile, "modlist.txt"), "+Some Mod\n");
        File.WriteAllText(Path.Combine(profile, "plugins.txt"), string.Empty);
        Directory.CreateSymbolicLink(Path.Combine(profile, "mods"), farm);

        AmethystLayout.TryReadProfile(profile).Should().NotBeNull();
        SetupValidators.ModsFolder(Path.Combine(profile, "mods"), null).Should().Contain(f => f.Message.Contains("Amethyst profile"));
    }

    [Fact]
    public void ProfileWithVfsOnAndAPublishedViewReportsItsDataFolderAndTheValidatorSaysToUseIt()
    {
        string profile = MakeProfile("inst", "Default", MakeWabbajackMods());
        WriteGlobalVfsSetting("""{"vfs_enabled": true}""");
        string viewData = PublishView(profile);
        AmethystProfile read = AmethystLayout.TryReadProfile(profile)!;

        read.VfsDataFolder.Should().Be(viewData);
        SetupValidators.ModsFolder(Path.Combine(profile, "mods"), "/some/vanilla/Data").Should()
            .Contain(f => f.Severity == SetupSeverity.Warning && f.Message.Contains(viewData));
        SetupValidators.ModsFolder(Path.Combine(profile, "mods"), viewData).Should()
            .NotContain(f => f.Severity == SetupSeverity.Warning);
    }

    [Fact]
    public void StaleViewIsIgnoredWhenVfsIsOffOrUnset()
    {
        string profile = MakeProfile("inst", "Default", MakeWabbajackMods());
        PublishView(profile);

        AmethystLayout.TryReadProfile(profile)!.VfsDataFolder.Should().BeNull();

        WriteGlobalVfsSetting("""{"vfs_enabled": false}""");
        AmethystLayout.TryReadProfile(profile)!.VfsDataFolder.Should().BeNull();
    }

    [Fact]
    public void VfsOnWithoutAManifestIsNotUsed()
    {
        string profile = MakeProfile("inst", "Default", MakeWabbajackMods());
        WriteGlobalVfsSetting("""{"vfs_enabled": true}""");
        PublishView(profile);
        File.Delete(Path.Combine(profile, ".amethyst-vfs", "manifest.json"));

        AmethystLayout.TryReadProfile(profile)!.VfsDataFolder.Should().BeNull();
    }

    [Fact]
    public void ProfileSettingOverridesTheGlobalFlagForANonDefaultProfileOnly()
    {
        string profile = MakeProfile("inst", "Other", MakeWabbajackMods());
        WriteGlobalVfsSetting("""{"vfs_enabled": true}""");
        string viewData = PublishView(profile);
        AmethystLayout.TryReadProfile(profile)!.VfsDataFolder.Should().Be(viewData);

        File.WriteAllText(Path.Combine(profile, "profile_state.json"), """{"profile_settings": {"vfs_enabled": false}}""");
        AmethystLayout.TryReadProfile(profile)!.VfsDataFolder.Should().BeNull();

        string defaultProfile = MakeProfile("inst", "default", MakeWabbajackMods());
        PublishView(defaultProfile);
        File.WriteAllText(Path.Combine(defaultProfile, "profile_state.json"), """{"profile_settings": {"vfs_enabled": false}}""");
        AmethystLayout.TryReadProfile(defaultProfile)!.VfsDataFolder.Should().NotBeNull();
    }

    [Fact]
    public void DirectoryMissingPluginsTxtIsNotAProfile()
    {
        string profile = MakeProfile("inst", "Default", MakeWabbajackMods());
        File.Delete(Path.Combine(profile, "plugins.txt"));

        AmethystLayout.TryReadProfile(profile).Should().BeNull();
    }

    [Fact]
    public void InstanceNeedsProfilesModsAndOverwrite()
    {
        string instance = Path.Combine(_root, "inst");
        Directory.CreateDirectory(Path.Combine(instance, "profiles"));
        Directory.CreateDirectory(Path.Combine(instance, "mods"));
        AmethystLayout.IsInstance(instance).Should().BeFalse();

        Directory.CreateDirectory(Path.Combine(instance, "overwrite"));
        AmethystLayout.IsInstance(instance).Should().BeTrue();
    }

    [Fact]
    public void ResolveLoadOrderFileUsesExplicitThenSettingThenNull()
    {
        var settings = new NPC2.Core.Models.Settings { AmethystPluginsPath = " /from/settings/plugins.txt " };

        EnvironmentStateProvider.ResolveLoadOrderFile("/explicit/plugins.txt", settings).Should().Be("/explicit/plugins.txt");
        EnvironmentStateProvider.ResolveLoadOrderFile(null, settings).Should().Be("/from/settings/plugins.txt");
        EnvironmentStateProvider.ResolveLoadOrderFile("  ", settings).Should().Be("/from/settings/plugins.txt");
        EnvironmentStateProvider.ResolveLoadOrderFile(null, new NPC2.Core.Models.Settings()).Should().BeNull();
        EnvironmentStateProvider.ResolveLoadOrderFile("", null).Should().BeNull();
    }

    [Fact]
    public void PluginsFileTrimsItsInput()
    {
        string file = Path.Combine(_root, "plugins.txt");
        File.WriteAllText(file, "");

        SetupValidators.PluginsFile(file + " ").Should().ContainSingle(f => f.Severity == SetupSeverity.Info);
    }

    [Fact]
    public void PluginsFileBlankIsInfoAndMissingIsError()
    {
        SetupValidators.PluginsFile("").Should().ContainSingle(f => f.Severity == SetupSeverity.Info);
        SetupValidators.PluginsFile(Path.Combine(_root, "none", "plugins.txt")).Should().ContainSingle(f => f.Severity == SetupSeverity.Error);

        string file = Path.Combine(_root, "plugins.txt");
        File.WriteAllText(file, "");
        SetupValidators.PluginsFile(file).Should().ContainSingle(f => f.Severity == SetupSeverity.Info);
    }

    [Fact]
    public void ProfileModlistsOfAnInstanceAreFound()
    {
        string mods = MakeWabbajackMods();
        MakeProfile("inst", "A", mods);
        MakeProfile("inst", "B", mods);
        Directory.CreateDirectory(Path.Combine(_root, "inst", "mods"));

        SetupValidators.FindProfileModlists(Path.Combine(_root, "inst", "mods")).Should().HaveCount(2);
    }
}
