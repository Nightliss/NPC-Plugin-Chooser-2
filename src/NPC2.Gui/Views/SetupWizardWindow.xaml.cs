using System.Windows;
using NPC2.Gui.ViewModels.SetupWizard;

namespace NPC2.Gui.Views;

public partial class SetupWizardWindow : Window
{
    public SetupWizardWindow(SetupWizardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        // Finish → DialogResult true; Cancel and the title-bar X both leave it false.
        viewModel.CloseRequested += finished =>
        {
            DialogResult = finished;
            Close();
        };
    }
}
