using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class SettingsView : ReactiveUserControl<SettingsViewModel>
{
    public SettingsView()
    {
        InitializeComponent();
        MugshotGenerationModBox.DropDownOpened += (_, _) => ViewModel?.RefreshMugshotGenerationModOptions();
    }
}
