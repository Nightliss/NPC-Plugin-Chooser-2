using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FluentAssertions;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class ReorderSeamTests
{
    [Theory]
    [InlineData("a", 3, "b,c,a,d")]
    [InlineData("a", 4, "b,c,d,a")]
    [InlineData("d", 0, "d,a,b,c")]
    [InlineData("b", 2, "a,b,c,d")]
    [InlineData("c", -1, "a,b,d,c")]
    public void MoveInsertsBeforeTheIndexAccountingForTheRemovedItem(string item, int insertIndex, string expected)
    {
        var items = new ObservableCollection<string> { "a", "b", "c", "d" };

        new DropRequest { Data = item, TargetCollection = items, InsertIndex = insertIndex }.MoveWithinTargetCollection();

        string.Join(',', items).Should().Be(expected);
    }

    [Fact]
    public void MoveRaisesOneMoveNotificationOnObservableCollections()
    {
        var items = new ObservableCollection<string> { "a", "b", "c" };
        var actions = new List<NotifyCollectionChangedAction>();
        items.CollectionChanged += (_, e) => actions.Add(e.Action);

        new DropRequest { Data = "a", TargetCollection = items, InsertIndex = 3 }.MoveWithinTargetCollection();

        actions.Should().Equal(NotifyCollectionChangedAction.Move);
    }

    [Fact]
    public void MoveFallsBackToRemoveAndInsertOnPlainLists()
    {
        var items = new List<string> { "a", "b", "c" };

        new DropRequest { Data = "a", TargetCollection = items, InsertIndex = 3 }.MoveWithinTargetCollection();

        items.Should().Equal("b", "c", "a");
    }
}
