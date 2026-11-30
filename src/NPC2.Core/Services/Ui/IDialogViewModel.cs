namespace NPC2.Core.Services.Ui;

public interface IRequestClose
{
    event Action? RequestClose;
}

public interface IDialogViewModel : IRequestClose
{
    bool Confirmed { get; }
}
