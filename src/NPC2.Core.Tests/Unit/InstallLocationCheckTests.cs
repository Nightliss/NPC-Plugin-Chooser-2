using FluentAssertions;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <see cref="InstallLocationCheck"/>: a data directory inside the game's Data folder or the profile's mods folder.
/// </summary>
public class InstallLocationCheckTests
{
    private const string Data = "/games/Skyrim Special Edition/Data";
    private const string Mods = "/profile/mods";

    [Fact]
    public void ExeInVirtualDataFolderWarns() =>
        InstallLocationCheck.GetWarning(Data + "/", Data, Mods).Should().Contain("Data folder");

    [Fact]
    public void ExeInModFolderWarns() =>
        InstallLocationCheck.GetWarning("/profile/mods/NPC Plugin Chooser 2/", Data, Mods).Should().Contain("Mods folder");

    [Fact]
    public void ExeOutsideDoesNotWarn() =>
        InstallLocationCheck.GetWarning("/modding/NPC2/", Data, Mods).Should().BeNull();

    [Fact]
    public void SiblingWithSharedPrefixIsNotInside() =>
        InstallLocationCheck.IsInside("/profile/mods2/NPC2", Mods).Should().BeFalse();

    [Fact]
    public void BlankFoldersAreIgnored() =>
        InstallLocationCheck.GetWarning("/modding/NPC2/", "", null).Should().BeNull();
}
