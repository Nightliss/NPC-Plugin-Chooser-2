using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class RunView : ReactiveUserControl<RunViewModel>
{
    private bool _autoScrollLog = true;
    private int _dragAnchorIndex = -1;
    private int _dragTargetIndex = -1;
    private int _selectedRangeFrom = -1;
    private int _selectedRangeTo = -1;
    private bool _isDragSelecting;
    private int _dragEdgeStep;
    private DispatcherTimer? _dragEdgeScrollTimer;

    public RunView()
    {
        InitializeComponent();
        LogListBox.AddHandler(PointerPressedEvent, OnLogPointerPressed, RoutingStrategies.Tunnel);
        LogListBox.AddHandler(PointerMovedEvent, OnLogPointerMoved, RoutingStrategies.Tunnel);
        LogListBox.AddHandler(PointerReleasedEvent, OnLogPointerReleased, RoutingStrategies.Tunnel);
        LogListBox.PointerCaptureLost += (_, _) => ResetDragSelection();
        LogListBox.KeyDown += OnLogKeyDown;

        this.WhenActivated(d =>
        {
            LogListBox.AddHandler(ScrollViewer.ScrollChangedEvent, OnLogScrolled);
            Disposable.Create(() => LogListBox.RemoveHandler(ScrollViewer.ScrollChangedEvent, OnLogScrolled)).DisposeWith(d);

            if (ViewModel?.LogLines is INotifyCollectionChanged logLines)
            {
                void OnLogChanged(object? s, NotifyCollectionChangedEventArgs e)
                {
                    if (e.Action == NotifyCollectionChangedAction.Reset)
                    {
                        _autoScrollLog = true;
                    }

                    ScrollLogToEndIfPinned();
                }
                logLines.CollectionChanged += OnLogChanged;
                Disposable.Create(() => logLines.CollectionChanged -= OnLogChanged).DisposeWith(d);
            }

            Disposable.Create(StopEdgeScroll).DisposeWith(d);
        });
    }

    private void OnLogScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y != 0 || e.Source is not ScrollViewer sv)
        {
            return;
        }

        _autoScrollLog = sv.Offset.Y + sv.Viewport.Height >= sv.Extent.Height - 0.5;
    }

    private void ScrollLogToEndIfPinned()
    {
        if (_autoScrollLog && ViewModel?.LogLines is { Count: > 0 } lines)
        {
            LogListBox.ScrollIntoView(lines.Count - 1);
        }
    }

    private void OnLogPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        ResetDragSelection();
        PointerPointProperties props = e.GetCurrentPoint(LogListBox).Properties;
        if (!props.IsLeftButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            return;
        }

        if (e.Source is not Visual hit || hit.FindAncestorOfType<ScrollBar>(true) != null)
        {
            return;
        }

        int index = IndexOfContainingItem(hit);
        if (index >= 0)
        {
            _dragAnchorIndex = index;
            _dragTargetIndex = index;
        }
    }

    private void OnLogPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragAnchorIndex < 0)
        {
            return;
        }

        if (!e.GetCurrentPoint(LogListBox).Properties.IsLeftButtonPressed)
        {
            ResetDragSelection();
            return;
        }

        if (!_isDragSelecting)
        {
            _isDragSelecting = true;
            e.Pointer.Capture(LogListBox);
        }

        UpdateDragSelection(e.GetPosition(LogListBox));
        e.Handled = true;
    }

    private void OnLogPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragSelecting)
        {
            ResetDragSelection();
            return;
        }

        e.Handled = true;
        e.Pointer.Capture(null);
        ResetDragSelection();
    }

    private void UpdateDragSelection(Point position)
    {
        if (position.Y < 0)
        {
            _dragEdgeStep = -EdgeStepFor(-position.Y);
        }
        else if (position.Y > LogListBox.Bounds.Height)
        {
            _dragEdgeStep = EdgeStepFor(position.Y - LogListBox.Bounds.Height);
        }
        else
        {
            _dragEdgeStep = 0;
            if (LogListBox.InputHitTest(position) is Visual hit && IndexOfContainingItem(hit) is var index and >= 0)
            {
                _dragTargetIndex = index;
            }
        }

        if (_dragEdgeStep == 0)
        {
            StopEdgeScroll();
        }
        else
        {
            StartEdgeScroll();
        }

        ApplyDragSelection();
    }

    private static int EdgeStepFor(double distanceOutside) => Math.Clamp(1 + (int)(distanceOutside / 20), 1, 10);

    private void StartEdgeScroll()
    {
        if (_dragEdgeScrollTimer == null)
        {
            _dragEdgeScrollTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
            _dragEdgeScrollTimer.Tick += DragEdgeScrollTick;
        }

        _dragEdgeScrollTimer.Start();
    }

    private void StopEdgeScroll() => _dragEdgeScrollTimer?.Stop();

    private void DragEdgeScrollTick(object? sender, EventArgs e)
    {
        if (!_isDragSelecting || _dragEdgeStep == 0 || ViewModel?.LogLines is not { Count: > 0 } lines)
        {
            StopEdgeScroll();
            return;
        }

        int next = Math.Clamp(_dragTargetIndex + _dragEdgeStep, 0, lines.Count - 1);
        if (next == _dragTargetIndex)
        {
            StopEdgeScroll();
            return;
        }

        _dragTargetIndex = next;
        ApplyDragSelection();
        LogListBox.ScrollIntoView(next);
    }

    private void ApplyDragSelection()
    {
        if (ViewModel?.LogLines is not { } lines || _dragAnchorIndex < 0 || _dragTargetIndex < 0)
        {
            return;
        }

        int from = Math.Min(_dragAnchorIndex, _dragTargetIndex);
        int to = Math.Max(_dragAnchorIndex, _dragTargetIndex);
        if (to >= lines.Count || (from == _selectedRangeFrom && to == _selectedRangeTo))
        {
            return;
        }

        _selectedRangeFrom = from;
        _selectedRangeTo = to;
        LogListBox.Selection.Clear();
        LogListBox.Selection.SelectRange(from, to);
    }

    private void ResetDragSelection()
    {
        StopEdgeScroll();
        _isDragSelecting = false;
        _dragAnchorIndex = -1;
        _dragTargetIndex = -1;
        _selectedRangeFrom = -1;
        _selectedRangeTo = -1;
        _dragEdgeStep = 0;
    }

    private int IndexOfContainingItem(Visual hit)
    {
        ListBoxItem? container = hit as ListBoxItem ?? hit.FindAncestorOfType<ListBoxItem>();
        return container == null ? -1 : LogListBox.IndexFromContainer(container);
    }

    private void OnLogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control)
        {
            _ = CopySelectedLogLinesAsync();
            e.Handled = true;
        }
    }

    private void OnCopySelected(object? sender, RoutedEventArgs e) => _ = CopySelectedLogLinesAsync();

    private void OnCopyAll(object? sender, RoutedEventArgs e) => _ = CopyLogLinesAsync(ViewModel?.LogLines);

    private Task CopySelectedLogLinesAsync()
    {
        ObservableCollection<RunLogEntry>? lines = ViewModel?.LogLines;
        if (LogListBox.SelectedItems is not { Count: > 0 } selectedItems)
        {
            return CopyLogLinesAsync(lines);
        }

        var selected = new HashSet<RunLogEntry>(selectedItems.Cast<RunLogEntry>());
        return CopyLogLinesAsync(lines?.Where(selected.Contains) ?? selected);
    }

    private async Task CopyLogLinesAsync(IEnumerable<RunLogEntry>? lines)
    {
        if (lines == null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        var sb = new StringBuilder();
        foreach (RunLogEntry line in lines)
        {
            sb.AppendLine(line.Text);
        }

        if (sb.Length > 0)
        {
            try
            {
                await clipboard.SetTextAsync(sb.ToString());
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"RunView: failed to copy the log to the clipboard: {ex.Message}");
            }
        }
    }
}
