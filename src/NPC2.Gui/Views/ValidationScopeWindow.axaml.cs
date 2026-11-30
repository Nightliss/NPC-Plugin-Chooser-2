using Avalonia.Controls;
using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class ValidationScopeWindow : ReactiveWindow<ValidationScopeWindowViewModel>
{
    public ValidationScopeWindow()
    {
        InitializeComponent();
    }

    private void OnNpcCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (ViewModel != null && sender is CheckBox { IsChecked: true })
        {
            ViewModel.ScopeSubset = true;
        }
    }
}
