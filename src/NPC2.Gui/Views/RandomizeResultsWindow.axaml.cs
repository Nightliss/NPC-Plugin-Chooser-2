using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class RandomizeResultsWindow : ReactiveWindow<RandomizeResultsWindowViewModel>
{
    private bool _candidateColumnsAdded;

    public RandomizeResultsWindow()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ViewModel is not { } vm || _candidateColumnsAdded)
        {
            return;
        }

        _candidateColumnsAdded = true;
        for (int i = 0; i < vm.MaxCandidateFailures; i++)
        {
            ResultsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = $"Candidate {i + 1}",
                Binding = new Binding($"CandidateFailures[{i}]"),
                Width = new DataGridLength(300),
            });
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => ViewModel?.Close();
}
