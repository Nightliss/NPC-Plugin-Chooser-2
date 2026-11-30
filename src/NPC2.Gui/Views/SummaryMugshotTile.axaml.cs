using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public partial class SummaryMugshotTile : UserControl
{
    public static readonly StyledProperty<bool> ShowJumpItemsProperty =
        AvaloniaProperty.Register<SummaryMugshotTile, bool>(nameof(ShowJumpItems));

    public SummaryMugshotTile()
    {
        InitializeComponent();
        JumpToNpcItem.Bind(IsVisibleProperty, this.GetObservable(ShowJumpItemsProperty));
        JumpToModItem.Bind(IsVisibleProperty, this.GetObservable(ShowJumpItemsProperty));
    }

    public bool ShowJumpItems
    {
        get => GetValue(ShowJumpItemsProperty);
        set => SetValue(ShowJumpItemsProperty, value);
    }

    private void OnModPageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SummaryMugshotViewModel vm && e.Source is MenuItem { DataContext: SummaryMugshotViewModel.ModPageInfo page })
        {
            vm.VisitModPageCommand.TryExecute(page.Url);
        }
    }
}
