using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class MeshSurveyDialog : ReactiveWindow<MeshSurveyViewModel>
{
    public MeshSurveyDialog()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            if (ViewModel != null)
            {
                await ViewModel.RunAsync();
            }
        };
        Closed += (_, _) => ViewModel?.Dispose();
    }
}
