using Avalonia.Controls;
using NPC2.Core.Services.Ui;
using ReactiveUI;

namespace NPC2.Gui.Services;

public sealed class WindowService(IUiThread ui, Func<Window?, Window?>? findOwner = null) : IWindowService
{
    private readonly Func<Window?, Window?> _findOwner = findOwner ?? WindowOwner.Active;

    public async Task<bool?> ShowDialogAsync<TViewModel>(TViewModel viewModel)
        where TViewModel : class
    {
        if (viewModel is not IDialogViewModel dialog)
        {
            throw new InvalidOperationException($"{viewModel.GetType().Name} must implement IDialogViewModel to be shown as a dialog.");
        }

        await await ui.InvokeAsync(() => ShowDialogCoreAsync(viewModel));
        return dialog.Confirmed;
    }

    public IDisposable Show<TViewModel>(TViewModel viewModel, Action? onClosed = null, bool modal = false)
        where TViewModel : class
    {
        return ui.Invoke(() =>
        {
            Window window = CreateWindow(viewModel);
            Window? owner = _findOwner(window);
            bool closed = false;
            if (modal && owner != null)
            {
                owner.IsEnabled = false;
            }

            window.Closed += (_, _) =>
            {
                closed = true;
                if (modal && owner != null)
                {
                    owner.IsEnabled = true;
                }

                onClosed?.Invoke();
            };
            if (owner != null)
            {
                window.Show(owner);
            }
            else
            {
                window.Show();
            }

            return new CloseHandle(() => ui.Invoke(() =>
            {
                if (!closed)
                {
                    window.Close();
                }
            }));
        });
    }

    private Task ShowDialogCoreAsync(object viewModel)
    {
        Window window = CreateWindow(viewModel);
        return WindowOwner.ShowDialogAsync(window, _findOwner(window));
    }

    private static Window CreateWindow(object viewModel)
    {
        IViewFor view = ViewLocator.Current.ResolveView(viewModel)
            ?? throw new InvalidOperationException($"No IViewFor registered for {viewModel.GetType().Name}.");
        view.ViewModel = viewModel;
        Window window = view as Window ?? new Window
        {
            Content = view,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        if (viewModel is IRequestClose closable)
        {
            closable.RequestClose += window.Close;
            window.Closed += (_, _) => closable.RequestClose -= window.Close;
        }

        return window;
    }

    private sealed class CloseHandle(Action close) : IDisposable
    {
        public void Dispose() => close();
    }
}
