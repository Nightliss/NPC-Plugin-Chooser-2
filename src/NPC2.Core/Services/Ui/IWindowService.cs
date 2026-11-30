namespace NPC2.Core.Services.Ui;

public interface IWindowService
{
    Task<bool?> ShowDialogAsync<TViewModel>(TViewModel viewModel) where TViewModel : class;

    /// <param name="modal">Disables the owner window until the returned handle is disposed or the window closes.</param>
    IDisposable Show<TViewModel>(TViewModel viewModel, Action? onClosed = null, bool modal = false) where TViewModel : class;
}
