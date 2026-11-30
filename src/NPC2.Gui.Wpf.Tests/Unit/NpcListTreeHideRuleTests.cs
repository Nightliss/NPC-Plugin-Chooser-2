using FluentAssertions;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class NpcListTreeHideRuleTests
{
    [Fact]
    public void HideOnlyWhenTheFaceIsAlreadyDecided()
    {
        NpcSelectionBarViewModel.ShouldHideInheritingNpc(terminusOwnsFace: true, terminusHasSelection: true,
            chainWillBeFlattened: false).Should().BeTrue();

        NpcSelectionBarViewModel.ShouldHideInheritingNpc(true, terminusHasSelection: false, false)
            .Should().BeFalse("the template NPC has no appearance assigned yet");
        NpcSelectionBarViewModel.ShouldHideInheritingNpc(true, true, chainWillBeFlattened: true)
            .Should().BeFalse("under 'Give each NPC its own copy' this NPC's own pick matters");
        NpcSelectionBarViewModel.ShouldHideInheritingNpc(terminusOwnsFace: false, true, false)
            .Should().BeFalse("a chain topping out in a levelled list has no fixed face");
    }
}
