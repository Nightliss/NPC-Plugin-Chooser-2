using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NPC2.Gui.Services;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public static class ReorderDragDrop
{
    private const double DragThreshold = 4;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, bool>("IsEnabled", typeof(ReorderDragDrop));

    private static readonly DataFormat<string> Format = DataFormat.CreateStringApplicationFormat("npc2-reorder");

    private static PressState? _press;

    internal static object? Payload { get; set; }

    internal static object? SourceOwner { get; set; }

    static ReorderDragDrop()
    {
        IsEnabledProperty.Changed.AddClassHandler<ItemsControl>(OnEnabledChanged);
    }

    public static bool GetIsEnabled(ItemsControl control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ItemsControl control, bool value) => control.SetValue(IsEnabledProperty, value);

    private static void OnEnabledChanged(ItemsControl control, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true)
        {
            DragDrop.SetAllowDrop(control, false);
            control.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
            control.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
            control.RemoveHandler(InputElement.PointerReleasedEvent, OnReleased);
            control.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
            control.RemoveHandler(DragDrop.DropEvent, OnDrop);
            return;
        }

        DragDrop.SetAllowDrop(control, true);
        control.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        control.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        control.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        control.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        control.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var control = (ItemsControl)sender!;
        _press = null;
        if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed || e.Source is not Visual source || source.FindAncestorOfType<Button>(true) != null)
        {
            return;
        }

        Control? item = FindItem(control, source);
        if (item != null)
        {
            _press = new PressState(control, item, e.GetPosition(control));
        }
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e) => _press = null;

    private static async void OnMoved(object? sender, PointerEventArgs e)
    {
        try
        {
            var control = (ItemsControl)sender!;
            if (_press is not { } press || press.Owner != control)
            {
                return;
            }

            if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
            {
                _press = null;
                return;
            }

            Point position = e.GetPosition(control);
            if (new Vector(position.X - press.Origin.X, position.Y - press.Origin.Y).Length < DragThreshold)
            {
                return;
            }

            _press = null;
            Control container = press.Item;
            object? payload = container.DataContext is IReorderSource reorderSource
                ? reorderSource.CanStartDrag() ? reorderSource.StartDrag() : null
                : control.ItemFromContainer(container);
            if (payload == null)
            {
                return;
            }

            Payload = payload;
            SourceOwner = control.DataContext;
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(Format, "reorder"));
            try
            {
                await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
            }
            finally
            {
                Payload = null;
                SourceOwner = null;
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("ReorderDragDrop drag", ex);
        }
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        var control = (ItemsControl)sender!;
        (IReorderTarget? target, DropRequest request) = BuildRequest(control, e);
        if (Payload == null || target == null)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        target.DragOver(request);
        e.DragEffects = request.Effect switch
        {
            DropEffect.Move => DragDropEffects.Move,
            DropEffect.Copy => DragDropEffects.Copy,
            _ => DragDropEffects.None,
        };
        e.Handled = true;
    }

    private static async void OnDrop(object? sender, DragEventArgs e)
    {
        try
        {
            var control = (ItemsControl)sender!;
            (IReorderTarget? target, DropRequest request) = BuildRequest(control, e);
            if (Payload == null || target == null)
            {
                return;
            }

            e.Handled = true;
            target.DragOver(request);
            if (request.Effect == DropEffect.None)
            {
                return;
            }

            await target.Drop(request);
        }
        catch (Exception ex)
        {
            CrashLog.Write("ReorderDragDrop drop", ex);
        }
    }

    private static (IReorderTarget? Target, DropRequest Request) BuildRequest(ItemsControl control, DragEventArgs e)
    {
        Point point = e.GetPosition(control);
        bool wraps = control.ItemsPanelRoot is WrapPanel;
        int insertIndex = wraps ? -1 : control.ItemCount;
        object? targetItem = null;
        var target = control.DataContext as IReorderTarget;
        if (control.ItemsPanelRoot is Panel panel)
        {
            if (!wraps)
            {
                for (int i = 0; i < panel.Children.Count; i++)
                {
                    Rect bounds = panel.Children[i].Bounds;
                    if (point.Y < bounds.Y + bounds.Height / 2)
                    {
                        insertIndex = i;
                        break;
                    }
                }
            }

            foreach (Control child in panel.Children)
            {
                if (child.Bounds.Contains(point))
                {
                    targetItem = control.ItemFromContainer(child);
                    target ??= child.DataContext as IReorderTarget;
                    break;
                }
            }
        }

        var request = new DropRequest
        {
            Data = Payload,
            TargetItem = targetItem,
            TargetCollection = control.ItemsSource as System.Collections.IList,
            InsertIndex = insertIndex,
            SourceOwner = SourceOwner,
            TargetOwner = control.DataContext,
        };
        return (target, request);
    }

    private static Control? FindItem(ItemsControl control, Visual source)
    {
        Visual? current = source;
        while (current != null && current != control)
        {
            if (current is Control candidate && ReferenceEquals(candidate.Parent, control.ItemsPanelRoot))
            {
                return candidate;
            }

            current = current.GetVisualParent();
        }

        return null;
    }

    private sealed record PressState(ItemsControl Owner, Control Item, Point Origin);
}
