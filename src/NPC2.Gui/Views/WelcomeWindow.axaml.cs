using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class WelcomeWindow : ReactiveWindow<WelcomeViewModel>
{
    public WelcomeWindow()
    {
        InitializeComponent();
    }

    private void OnWizard(object? sender, RoutedEventArgs e) => ViewModel?.Choose(WelcomeChoice.Wizard);

    private void OnManual(object? sender, RoutedEventArgs e) => ViewModel?.Choose(WelcomeChoice.Manual);

    private void OnImport(object? sender, RoutedEventArgs e) => ViewModel?.Choose(WelcomeChoice.ImportSettings);
}
