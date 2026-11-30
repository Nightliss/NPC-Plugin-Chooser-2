using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class InvalidSelectionsWindow : ReactiveWindow<InvalidSelectionsWindowViewModel>
{
    public InvalidSelectionsWindow()
    {
        InitializeComponent();
    }

    private void OnContinue(object? sender, RoutedEventArgs e) => ViewModel?.Confirm();

    private void OnCancel(object? sender, RoutedEventArgs e) => ViewModel?.Cancel();
}
