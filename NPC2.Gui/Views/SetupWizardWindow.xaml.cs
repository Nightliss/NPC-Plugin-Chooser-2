using System.Windows;
using NPC2.ViewModels.SetupWizard;

namespace NPC2.Views;

public partial class SetupWizardWindow : Window
{
    public SetupWizardWindow(VM_SetupWizard viewModel)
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
