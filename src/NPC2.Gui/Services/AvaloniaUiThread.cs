using Avalonia.Threading;
using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Services;

public sealed class AvaloniaUiThread : IUiThread
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action, UiPriority priority = UiPriority.Normal) =>
        Dispatcher.UIThread.Post(action, ToAvalonia(priority));

    public void Invoke(Action action)
    {
        if (CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.UIThread.Invoke(action);
    }

    public T Invoke<T>(Func<T> func) => CheckAccess() ? func() : Dispatcher.UIThread.Invoke(func);

    public Task InvokeAsync(Action action, UiPriority priority = UiPriority.Normal) =>
        Dispatcher.UIThread.InvokeAsync(action, ToAvalonia(priority)).GetTask();

    public Task<T> InvokeAsync<T>(Func<T> func, UiPriority priority = UiPriority.Normal) =>
        Dispatcher.UIThread.InvokeAsync(func, ToAvalonia(priority)).GetTask();

    private static DispatcherPriority ToAvalonia(UiPriority priority) => priority switch
    {
        UiPriority.Background => DispatcherPriority.Background,
        UiPriority.Send => DispatcherPriority.Send,
        _ => DispatcherPriority.Normal,
    };
}
