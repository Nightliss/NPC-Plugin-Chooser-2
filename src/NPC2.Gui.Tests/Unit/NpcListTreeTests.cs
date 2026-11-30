using FluentAssertions;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// The NPCs tab's template tree (<see cref="NpcListTree"/>, Settings.GroupTemplatedNpcsInList).
/// The parent relation is supplied by the caller, so these pin the layout rules alone.
/// </summary>
public class NpcListTreeTests
{
    private sealed class Node
    {
        public Node(string name, Node? parent = null) { Name = name; Parent = parent; }
        public string Name { get; }
        public Node? Parent { get; set; }
        public bool Expanded { get; set; } = true;
        public override string ToString() => Name;
    }

    private static List<string> Layout(IReadOnlyList<Node> sortedMatches) =>
        NpcListTree.Build(sortedMatches, n => n.Parent, n => n.Expanded)
            .Select(r => new string(' ', r.Depth * 2) + r.Node.Name + (r.IsContext ? " (context)" : ""))
            .ToList();

    [Fact]
    public void TemplatedNpcsSitUnderTheirTemplateNestedForChainsInSortOrder()
    {
        var guard = new Node("Guard");
        var b = new Node("B", guard);
        var a = new Node("A", guard);
        var a1 = new Node("A1", a);
        var lone = new Node("Lone");

        // Incoming order is the user's sort; siblings and roots keep it.
        Layout(new[] { a, a1, b, guard, lone }).Should().Equal(
            "Guard",
            "  A",
            "    A1",
            "  B",
            "Lone");
    }

    [Fact]
    public void GuidesMarkWhichAncestorLanesRunOnBelowEachRow()
    {
        var guard = new Node("Guard");
        var a = new Node("A", guard);
        var a1 = new Node("A1", a);
        var b = new Node("B", guard);

        List<NpcListTree.Row<Node>> rows = NpcListTree.Build(new[] { guard, a, a1, b }, n => n.Parent, n => n.Expanded);

        // Guard's lane runs past A and A1 down to B, its last child; A's lane ends at A1.
        rows.Select(r => (r.Node.Name, string.Join(",", r.Guides))).Should().Equal(
            ("Guard", ""),
            ("A", "True"),
            ("A1", "True,False"),
            ("B", "False"));
    }

    [Fact]
    public void AMatchWhoseTemplateDidNotMatchKeepsItsPlaceUnderADimmedContextRow()
    {
        var guard = new Node("Guard");
        var bandit = new Node("Bandit", guard);

        List<NpcListTree.Row<Node>> rows = NpcListTree.Build(new[] { bandit }, n => n.Parent, n => n.Expanded);

        rows.Select(r => (r.Node.Name, r.Depth, r.IsContext)).Should().Equal(
            ("Guard", 0, true),
            ("Bandit", 1, false));
        rows[0].HasChildren.Should().BeTrue();
    }

    [Fact]
    public void AContextRowSortsWhereItsEarliestDescendantWould()
    {
        var late = new Node("LateTemplate");
        var child = new Node("Child", late);
        var other = new Node("Other");

        Layout(new[] { child, other }).Should().Equal(
            "LateTemplate (context)",
            "  Child",
            "Other");
    }

    [Fact]
    public void ACollapsedNodeHidesItsDescendantsButKeepsItsChildrenFlag()
    {
        var guard = new Node("Guard") { Expanded = false };
        var bandit = new Node("Bandit", guard);

        List<NpcListTree.Row<Node>> rows = NpcListTree.Build(new[] { guard, bandit }, n => n.Parent, n => n.Expanded);

        rows.Should().ContainSingle().Which.HasChildren.Should().BeTrue("the arrow must stay to re-expand it");
    }

    [Fact]
    public void ATemplateLoopDoesNotHangAndEveryNodeStillAppears()
    {
        var x = new Node("X");
        var y = new Node("Y", x);
        x.Parent = y;
        var z = new Node("Z", y);

        List<NpcListTree.Row<Node>> rows = NpcListTree.Build(new[] { x, y, z }, n => n.Parent, n => n.Expanded);

        rows.Select(r => r.Node.Name).Should().BeEquivalentTo(["X", "Y", "Z"]);
        NpcListTree.FindChainTerminus(z, n => n.Parent).Should().BeNull("a looping chain has no face owner");
    }

    [Fact]
    public void ChainTerminusIsTheTopOfTheChainOrNullWithoutATemplate()
    {
        var top = new Node("Top");
        var mid = new Node("Mid", top);
        var leaf = new Node("Leaf", mid);

        NpcListTree.FindChainTerminus(leaf, n => n.Parent).Should().BeSameAs(top);
        NpcListTree.FindChainTerminus(top, n => n.Parent).Should().BeNull();
    }

    // ---- Same-name grouping ----------------------------------------------------------------

    [Fact]
    public void NameGroupsAreLedByTheFirstInSortOrderCaseInsensitivelySkippingNullKeys()
    {
        var b1 = new Node("Bandit");
        var lydia = new Node("Lydia");
        var b2 = new Node("bandit");
        var templated = new Node("Bandit (templated)");

        Dictionary<string, Node> leaders = NpcListTree.PickNameGroupLeaders(new[] { b1, lydia, b2, templated },
            n => n == templated ? null : n.Name);

        leaders.Should().HaveCount(2);
        leaders["BANDIT"].Should().BeSameAs(b1);
        leaders["Lydia"].Should().BeSameAs(lydia);
    }

    [Fact]
    public void NameGroupsGatherScatteredMembersWhereTheLeaderSorts()
    {
        var b1 = new Node("Bandit 1");
        var lydia = new Node("Lydia");
        var b2 = new Node("Bandit 2", b1);   // parent = group leader, as NpcSelectionBarViewModel wires it
        var b3 = new Node("Bandit 3", b1);

        Layout(new[] { b1, lydia, b2, b3 }).Should().Equal(
            "Bandit 1",
            "  Bandit 2",
            "  Bandit 3",
            "Lydia");
    }
}
