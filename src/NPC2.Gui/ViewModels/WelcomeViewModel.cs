using NPC2.Core.Services.Ui;
using ReactiveUI;

namespace NPC2.Gui.ViewModels;

public enum WelcomeChoice
{
    Manual,
    Wizard,
    ImportSettings,
}

public sealed class WelcomeViewModel : ReactiveObject, IDialogViewModel
{
    public WelcomeChoice Choice { get; private set; } = WelcomeChoice.Manual;

    public bool Confirmed { get; private set; }

    public event Action? RequestClose;

    public void Choose(WelcomeChoice choice)
    {
        Choice = choice;
        Confirmed = true;
        RequestClose?.Invoke();
    }
}
