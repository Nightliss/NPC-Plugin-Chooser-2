using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// The NPCs view's settings-bar group boxes collapse to just their caption so users on
/// narrower displays can reclaim the row. Two things here are easy to break silently and
/// invisible until someone relaunches: the toggle -> Settings write-back, and the rule that
/// only collapsed groups are stored (so a group added later defaults to expanded rather
/// than needing an UpdateHandler migration).
/// </summary>
public class CollapsibleGroupTests
{
    private static (CollapsibleGroupViewModel group, HashSet<string> store) Make(
        string title, HashSet<string>? collapsed = null)
    {
        HashSet<string> store = collapsed ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var group = new CollapsibleGroupViewModel(
            title,
            isExpanded: !store.Contains(title),
            onChanged: (key, expanded) =>
            {
                if (expanded)
                {
                    store.Remove(key);
                }
                else
                {
                    store.Add(key);
                }
            });
        return (group, store);
    }

    [Fact]
    public void AbsentFromStoreStartsExpanded()
    {
        (CollapsibleGroupViewModel? group, HashSet<string> _) = Make("Show");
        group.IsExpanded.Should().BeTrue();
    }

    [Fact]
    public void PresentInStoreStartsCollapsed()
    {
        (CollapsibleGroupViewModel? group, HashSet<string> _) = Make("Show", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Show" });
        group.IsExpanded.Should().BeFalse();
    }

    [Fact]
    public void ToggleWritesOnlyCollapsedGroupsToStore()
    {
        (CollapsibleGroupViewModel? group, HashSet<string>? store) = Make("Show");

        group.ToggleCommand.Execute().Subscribe();
        group.IsExpanded.Should().BeFalse();
        store.Should().Contain("Show");

        group.ToggleCommand.Execute().Subscribe();
        group.IsExpanded.Should().BeTrue();
        store.Should().BeEmpty("expanded is the default state and must not be persisted");
    }

    [Fact]
    public void StoreIsCaseInsensitiveSoCaptionCasingDriftDoesNotResetState()
    {
        (CollapsibleGroupViewModel? group, HashSet<string> _) = Make("show", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Show" });
        group.IsExpanded.Should().BeFalse();
    }

    [Fact]
    public void RoundTripsThroughSettings()
    {
        var settings = new Settings();
        settings.NpcsViewCollapsedGroups.Should().BeEmpty("nothing is collapsed on a fresh install");

        (CollapsibleGroupViewModel? group, HashSet<string> _) = Make("Selected Mugshots", settings.NpcsViewCollapsedGroups);
        group.ToggleCommand.Execute().Subscribe();

        settings.NpcsViewCollapsedGroups.Should().BeEquivalentTo(["Selected Mugshots"]);

        // A later session rebuilds from the persisted set.
        (CollapsibleGroupViewModel? reloaded, HashSet<string> _) = Make("Selected Mugshots", settings.NpcsViewCollapsedGroups);
        reloaded.IsExpanded.Should().BeFalse();
    }
}
