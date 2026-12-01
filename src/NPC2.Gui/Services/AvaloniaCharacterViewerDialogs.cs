using Avalonia.Threading;
using NPC2.Core.Services.Ui;
using NPC2.Gui.ViewModels;
using SkyRender.Character;

namespace NPC2.Gui.Services;

public sealed class AvaloniaCharacterViewerDialogs(IDialogService dialogs, IWindowService windows) : ICharacterViewerDialogs
{
    public void ShowInfo(string title, string message) =>
        RunBlocking(async () =>
        {
            await dialogs.ShowMessageAsync(message, title, DialogIcon.Information);
            return true;
        });

    public bool Confirm(string title, string message) =>
        RunBlocking(() => dialogs.ConfirmAsync(message, title));

    public string? PromptForName(string title, string message, string defaultValue) =>
        RunBlocking(async () =>
        {
            var vm = new NamePromptViewModel(title, message, defaultValue);
            bool? confirmed = await windows.ShowDialogAsync(vm);
            return confirmed == true && !string.IsNullOrWhiteSpace(vm.Text) ? vm.Text : null;
        });

    // The interface is synchronous but runs on the UI thread, so pump a nested frame instead of blocking it.
    private static T RunBlocking<T>(Func<Task<T>> start)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            return start().GetAwaiter().GetResult();
        }

        Task<T> task = start();
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), TaskScheduler.Default);
        if (!task.IsCompleted)
        {
            Dispatcher.UIThread.PushFrame(frame);
        }

        return task.GetAwaiter().GetResult();
    }
}
