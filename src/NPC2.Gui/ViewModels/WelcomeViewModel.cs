namespace NPC2.Gui.ViewModels;

public enum WelcomeChoice
{
    Manual,
    Wizard,
    ImportSettings,
}

public sealed class WelcomeViewModel : DialogViewModelBase
{
    public WelcomeChoice Choice { get; private set; } = WelcomeChoice.Manual;

    public void Choose(WelcomeChoice choice)
    {
        Choice = choice;
        Close(true);
    }
}
