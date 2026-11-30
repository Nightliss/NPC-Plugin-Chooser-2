using System.Collections.ObjectModel;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using ReactiveUI;
using ReactiveUI.Avalonia;
using Splat;

namespace NPC2.Gui.Views;

public partial class ModIssuesView : ReactiveUserControl<ModIssuesViewModel>
{
    private const double MinZoomPercentage = 1.0;
    private const double MaxZoomPercentage = 1000.0;
    private const double ZoomStepPercentage = 2.5;
    private const int ItemMargin = 5;
    private const double MinLeftPanelWidth = 150;

    private bool _userHasAdjustedSplitter;
    private ModIssuesViewModel.IssueRow? _menuRow;

    public ModIssuesView()
    {
        InitializeComponent();

        MugshotScrollViewer.AddHandler(PointerWheelChangedEvent, OnScrollViewerWheel, RoutingStrategies.Tunnel);
        ZoomPercentageTextBox.AddHandler(PointerWheelChangedEvent, OnZoomTextWheel, RoutingStrategies.Tunnel);
        MugshotsItemsControl.AddHandler(PointerReleasedEvent, OnMugshotReleased, RoutingStrategies.Tunnel);
        IssueGrid.AddHandler(ContextRequestedEvent, OnIssueContextRequested, RoutingStrategies.Tunnel);
        ColumnSplitter.DragCompleted += OnSplitterDragCompleted;
        ScanTargetComboBox.GetObservable(ComboBox.TextProperty).Subscribe(OnScanTargetTextChanged);
        AttachedToVisualTree += (_, _) => ApplyLeftColumnWidth();

        this.WhenActivated(d =>
        {
            if (ViewModel is not { } vm)
            {
                return;
            }

            this.GetObservable(BoundsProperty)
                .Select(_ => MugshotScrollViewer.Bounds.Size)
                .DistinctUntilChanged()
                .Throttle(TimeSpan.FromMilliseconds(250), RxApp.MainThreadScheduler)
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ =>
                {
                    if (!vm.IsZoomLocked)
                    {
                        vm.HasUserManuallyZoomed = false;
                    }

                    RefreshMugshotImageSizes();
                })
                .DisposeWith(d);

            vm.RefreshMugshotSizesObservable
                .ObserveOn(RxApp.MainThreadScheduler)
                .Subscribe(_ => RefreshMugshotImageSizes())
                .DisposeWith(d);

            if (vm.CurrentModNpcMugshots.Count > 0)
            {
                RefreshMugshotImageSizes();
            }
        });
    }

    private void OnScanTargetTextChanged(string? text)
    {
        if (ViewModel is not { } vm || ScanTargetComboBox.IsDropDownOpen || !ScanTargetComboBox.IsKeyboardFocusWithin)
        {
            return;
        }

        string trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length > 0 && !vm.IsResolvedScanTarget(trimmed))
        {
            ScanTargetComboBox.IsDropDownOpen = true;
        }
    }

    private void OnScanTargetDropDownOpened(object? sender, EventArgs e) => ViewModel?.RefreshScanTargetOptions();

    private void ApplyLeftColumnWidth()
    {
        ColumnDefinition left = MainContentGrid.ColumnDefinitions[0];
        double available = MainContentGrid.Bounds.Width;
        if (_userHasAdjustedSplitter || available <= 0)
        {
            return;
        }

        double saved = ViewModel?.LeftPanelWidth ?? 0;
        double maxWidth = available - MainContentGrid.ColumnDefinitions[2].MinWidth - ColumnSplitter.Bounds.Width;
        left.Width = new GridLength(Math.Clamp(saved > 0 ? saved : available * 0.3, MinLeftPanelWidth, Math.Max(MinLeftPanelWidth, maxWidth)));
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Dispatcher.UIThread.Post(ApplyLeftColumnWidth, DispatcherPriority.Loaded);
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        _userHasAdjustedSplitter = true;
        if (ViewModel is { } vm)
        {
            vm.LeftPanelWidth = MainContentGrid.ColumnDefinitions[0].ActualWidth;
        }

        Dispatcher.UIThread.Post(RefreshMugshotImageSizes, DispatcherPriority.Background);
    }

    private void OnScrollViewerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is { CurrentModNpcMugshots.Count: > 0 } vm && e.KeyModifiers == KeyModifiers.Control)
        {
            StepZoom(vm, e.Delta.Y);
            e.Handled = true;
        }
    }

    private void OnZoomTextWheel(object? sender, PointerWheelEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            StepZoom(vm, e.Delta.Y);
            e.Handled = true;
        }
    }

    private static void StepZoom(ModIssuesViewModel vm, double delta)
    {
        vm.HasUserManuallyZoomed = true;
        vm.ZoomLevel = Math.Clamp(vm.ZoomLevel + (delta > 0 ? ZoomStepPercentage : -ZoomStepPercentage), MinZoomPercentage, MaxZoomPercentage);
    }

    private void OnMugshotReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (ViewModel is not { } vm || (e.Source as StyledElement)?.DataContext is not ModsMenuMugshotViewModel tile)
        {
            return;
        }

        if (e.InitialPressMouseButton == MouseButton.Left && e.KeyModifiers == KeyModifiers.None)
        {
            vm.ToggleTableNpcFilter(tile.NpcFormKey);
            e.Handled = true;
        }
        else if (e.InitialPressMouseButton == MouseButton.Right)
        {
            ICommand? command = e.KeyModifiers switch
            {
                KeyModifiers.Control | KeyModifiers.Shift => tile.Show3DPreviewCommand,
                KeyModifiers.Control => tile.ToggleFullScreenCommand,
                _ => null,
            };
            if (command != null)
            {
                command.TryExecute();
                e.Handled = true;
            }
        }
    }

    private void OnRescanMod(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm && (sender as StyledElement)?.DataContext is ModIssueEntryViewModel entry)
        {
            vm.RescanModCommand.TryExecute(entry);
        }
    }

    private void OnToggleIssueType(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm && (sender as StyledElement)?.DataContext is ModIssueEntryViewModel.IssueTypeCount chip)
        {
            vm.ToggleIssueTypeFilterCommand.TryExecute(chip.Type);
        }
    }

    private void OnScanSingleMod(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm && (sender as StyledElement)?.DataContext is string modName)
        {
            vm.ScanSingleModCommand.TryExecute(modName);
        }
    }

    private void OnIssueContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        _menuRow = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>(true)?.DataContext as ModIssuesViewModel.IssueRow;
        e.Handled = _menuRow == null;
    }

    private void OnIssueMenuClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || sender is not MenuItem { Tag: string action })
        {
            return;
        }

        if (action == "CopyCells")
        {
            IssueGrid.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.C, KeyModifiers = KeyModifiers.Control });
            return;
        }

        if (_menuRow is not { } row)
        {
            return;
        }

        ICommand? command = action switch
        {
            "IgnoreFile" => vm.IgnoreFileCommand,
            "IgnoreFileAllMods" => vm.IgnoreFileAllModsCommand,
            "IgnoreExact" => vm.IgnoreExactCommand,
            "Unignore" => vm.UnignoreCommand,
            "CopyNpcName" => vm.CopyNpcNameCommand,
            "CopyNpcEditorId" => vm.CopyNpcEditorIdCommand,
            "CopyNpcFormId" => vm.CopyNpcFormIdCommand,
            "CopyNpcFormKey" => vm.CopyNpcFormKeyCommand,
            _ => null,
        };
        command?.TryExecute(row);
    }

    private void RefreshMugshotImageSizes()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        Size viewport = MugshotScrollViewer.Viewport;
        ObservableCollection<ModsMenuMugshotViewModel> images = vm.CurrentModNpcMugshots;

        if (vm.IsZoomLocked || vm.HasUserManuallyZoomed)
        {
            var visible = images.Where(img => img.IsVisible && img.OriginalDipDiagonal > 0).ToList();
            if (visible.Count == 0)
            {
                ZeroSizes(images);
                return;
            }

            double averageDiagonal = visible.Average(img => img.OriginalDipDiagonal);
            double userZoom = vm.ZoomLevel / 100.0;
            foreach (ModsMenuMugshotViewModel img in images)
            {
                if (visible.Contains(img))
                {
                    double scale = averageDiagonal / img.OriginalDipDiagonal * userZoom;
                    img.ImageWidth = img.OriginalDipWidth * scale;
                    img.ImageHeight = img.OriginalDipHeight * scale;
                }
                else
                {
                    img.ImageWidth = 0;
                    img.ImageHeight = 0;
                }
            }

            return;
        }

        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            ZeroSizes(images);
            return;
        }

        ImagePacker packer = Locator.Current.GetService<ImagePacker>()
            ?? throw new InvalidOperationException("ImagePacker is not registered.");
        var packed = new ObservableCollection<IHasMugshotImage>(images.Cast<IHasMugshotImage>());
        try
        {
            vm.ZoomLevel = packer.FitOriginalImagesToContainer(packed, viewport.Height, viewport.Width, ItemMargin,
                vm.NormalizeImageDimensions, vm.MaxMugshotsToFit, vm.GetCurrentMugshotLoadToken()) * 100.0;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static void ZeroSizes(IEnumerable<ModsMenuMugshotViewModel> images)
    {
        foreach (ModsMenuMugshotViewModel img in images)
        {
            img.ImageWidth = 0;
            img.ImageHeight = 0;
        }
    }
}
