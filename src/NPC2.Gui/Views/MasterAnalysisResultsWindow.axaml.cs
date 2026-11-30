using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class MasterAnalysisResultsWindow : ReactiveWindow<MasterAnalysisResultsWindowViewModel>
{
    public MasterAnalysisResultsWindow()
    {
        InitializeComponent();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => ViewModel?.Close();
}
