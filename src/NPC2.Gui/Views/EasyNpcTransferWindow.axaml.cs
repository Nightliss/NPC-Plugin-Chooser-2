using Avalonia.Controls;
using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class EasyNpcTransferWindow : ReactiveWindow<EasyNpcTransferWindowViewModel>
{
    private const int CurrentColumnIndex = 3;
    private const int NewColumnIndex = 4;

    public EasyNpcTransferWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is not { } vm)
        {
            return;
        }

        ResultsGrid.Columns[NewColumnIndex].Header = vm.NewHeader;
        DataGridColumn current = ResultsGrid.Columns[CurrentColumnIndex];
        current.IsVisible = vm.CurrentHeader != null;
        if (vm.CurrentHeader != null)
        {
            current.Header = vm.CurrentHeader;
        }
    }

    private void OnConfirm(object? sender, RoutedEventArgs e) => ViewModel?.Confirm();

    private void OnCancel(object? sender, RoutedEventArgs e) => ViewModel?.Cancel();
}
