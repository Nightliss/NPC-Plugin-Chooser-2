using FluentAssertions;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class NpcSelectionBarViewModelOptionVisibilityTests
{
    [Theory]
    [InlineData(false, true, false, false, true)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, true)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, false, true, true)]
    [InlineData(true, false, true, false, false)]
    public void OptionVisibility_MatchesNpcTabToggles(
        bool hidden,
        bool hasInstalledData,
        bool showHiddenMods,
        bool showUninstalledMods,
        bool expected)
    {
        const string modName = "Appearance Mod";
        IReadOnlySet<string> globallyHidden = hidden
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { modName }
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        NpcSelectionBarViewModel.IsAppearanceOptionVisible(
                modName,
                hasInstalledData,
                showHiddenMods,
                showUninstalledMods,
                globallyHidden,
                npcHiddenMods: null)
            .Should().Be(expected);
    }

    [Fact]
    public void PerNpcHiddenOption_IsExcludedWhenHiddenModsAreNotShown()
    {
        const string modName = "Appearance Mod";

        NpcSelectionBarViewModel.IsAppearanceOptionVisible(
                modName,
                hasInstalledData: true,
                showHiddenMods: false,
                showUninstalledMods: true,
                globallyHiddenMods: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                npcHiddenMods: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { modName })
            .Should().BeFalse();
    }
}
