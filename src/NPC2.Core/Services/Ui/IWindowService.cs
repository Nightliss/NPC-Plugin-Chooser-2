namespace NPC2.Core.Services.Ui;

public interface IWindowService
{
    Task<bool?> ShowDialogAsync<TViewModel>(TViewModel viewModel) where TViewModel : class;

    IDisposable Show<TViewModel>(TViewModel viewModel, Action? onClosed = null) where TViewModel : class;
}
