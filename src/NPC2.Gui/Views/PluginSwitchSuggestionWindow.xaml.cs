using System.Windows;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

/// <summary>
/// Post-scan dialog offering to re-pin NPCs whose current source plugin dark-faces
/// while a sibling plugin of the same mod grades clean. Pure view: the caller
/// (ModIssuesViewModel.OfferPluginSwitches) applies the checked proposals when
/// ShowDialog returns true.
/// </summary>
public partial class PluginSwitchSuggestionWindow : Window
{
    public PluginSwitchSuggestionWindow()
    {
        InitializeComponent();
    }

    private PluginSwitchSuggestionsViewModel? Vm => DataContext as PluginSwitchSuggestionsViewModel;

    private void CheckAll_Click(object sender, RoutedEventArgs e) => Vm?.SetAll(true);

    private void UncheckAll_Click(object sender, RoutedEventArgs e) => Vm?.SetAll(false);

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
