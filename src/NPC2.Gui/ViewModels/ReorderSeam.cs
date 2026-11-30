using System.Collections;
using System.Reflection;

namespace NPC2.Gui.ViewModels;

public enum DropEffect
{
    None,
    Copy,
    Move,
}

public enum DropAdorner
{
    None,
    Insert,
    Highlight,
}

/// <summary>What a view's drag-drop handler tells a view model about a drop in progress; the view model answers through <see cref="Effect"/> and <see cref="Adorner"/>.</summary>
public sealed class DropRequest
{
    public object? Data { get; init; }

    public object? TargetItem { get; init; }

    public IList? TargetCollection { get; init; }

    public int InsertIndex { get; init; } = -1;

    /// <summary>DataContext of the element the drag started in.</summary>
    public object? SourceOwner { get; init; }

    /// <summary>DataContext of the element under the pointer.</summary>
    public object? TargetOwner { get; init; }

    public DropEffect Effect { get; set; }

    public DropAdorner Adorner { get; set; }

    /// <summary>Moves <see cref="Data"/> inside <see cref="TargetCollection"/> to <see cref="InsertIndex"/>.</summary>
    public void MoveWithinTargetCollection()
    {
        if (TargetCollection == null || Data == null)
        {
            return;
        }

        int from = TargetCollection.IndexOf(Data);
        if (from < 0)
        {
            return;
        }

        int to = InsertIndex < 0 ? TargetCollection.Count : InsertIndex;
        if (from < to)
        {
            to--;
        }

        if (to == from)
        {
            return;
        }

        MethodInfo? move = TargetCollection.GetType().GetMethod("Move", new[] { typeof(int), typeof(int) });
        if (move != null)
        {
            move.Invoke(TargetCollection, new object[] { from, to });
            return;
        }

        TargetCollection.RemoveAt(from);
        TargetCollection.Insert(to, Data);
    }
}

public interface IReorderTarget
{
    void DragOver(DropRequest request);

    Task Drop(DropRequest request);
}

public interface IReorderSource
{
    bool CanStartDrag();

    /// <summary>The payload the drag carries.</summary>
    object StartDrag();
}
