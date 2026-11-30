using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class ScrollableMessageBox : ReactiveWindow<ScrollableMessageBoxViewModel>
{
    private const double ScreenMargin = 100;

    public ScrollableMessageBox()
    {
        InitializeComponent();
        Screen? screen = Screens.Primary;
        if (screen != null)
        {
            MaxHeight = (screen.WorkingArea.Height / screen.Scaling) - ScreenMargin;
        }
    }

    private void OnPrimary(object? sender, RoutedEventArgs e) => ViewModel?.Choose(true);

    private void OnSecondary(object? sender, RoutedEventArgs e) => ViewModel?.Choose(false);

    private void OnCancel(object? sender, RoutedEventArgs e) => ViewModel?.Choose(null);
}
