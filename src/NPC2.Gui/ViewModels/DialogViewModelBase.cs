using NPC2.Core.Services.Ui;
using ReactiveUI;

namespace NPC2.Gui.ViewModels;

public abstract class DialogViewModelBase : ReactiveObject, IDialogViewModel
{
    public event Action? RequestClose;

    public virtual bool Confirmed { get; protected set; }

    protected void Close(bool confirmed)
    {
        Confirmed = confirmed;
        RaiseClose();
    }

    public void Close() => RaiseClose();

    protected void RaiseClose() => RequestClose?.Invoke();
}
