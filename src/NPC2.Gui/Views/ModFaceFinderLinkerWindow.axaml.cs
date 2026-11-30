using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class ModFaceFinderLinkerWindow : ReactiveWindow<ModFaceFinderLinkerViewModel>
{
    private const double DragThreshold = 6;

    private FaceFinderModItemViewModel? _pressed;
    private FaceFinderModItemViewModel? _dragged;
    private Point _pressPoint;

    public ModFaceFinderLinkerWindow()
    {
        InitializeComponent();
        FaceFinderList.AddHandler(PointerPressedEvent, OnPointerPressed, handledEventsToo: true);
        FaceFinderList.AddHandler(PointerMovedEvent, OnPointerMoved, handledEventsToo: true);
        LocalModsList.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        LocalModsList.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressed = (e.Source as Control)?.DataContext as FaceFinderModItemViewModel;
        _pressPoint = e.GetPosition(this);
    }

    private async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Point position = e.GetPosition(this);
        if (Math.Abs(position.X - _pressPoint.X) < DragThreshold && Math.Abs(position.Y - _pressPoint.Y) < DragThreshold)
        {
            return;
        }

        _dragged = _pressed;
        _pressed = null;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.CreateText(_dragged.Name));
        try
        {
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Copy);
        }
        finally
        {
            _dragged = null;
        }
    }

    private DropRequest? BuildRequest(DragEventArgs e) => _dragged == null
        ? null
        : new DropRequest
        {
            Data = _dragged,
            TargetItem = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
                .Select(c => c.DataContext).OfType<LocalModItemViewModel>().FirstOrDefault(),
        };

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        DropRequest? request = BuildRequest(e);
        if (request != null)
        {
            ViewModel?.DragOver(request);
        }

        e.DragEffects = request?.Effect == DropEffect.Copy ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropRequest? request = BuildRequest(e);
        if (request != null && ViewModel != null)
        {
            await ViewModel.Drop(request);
        }
    }
}
