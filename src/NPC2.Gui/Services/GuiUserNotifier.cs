using NPC2.Core.Services;
using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Services;

public sealed class GuiUserNotifier(IDialogService dialogs) : IUserNotifier
{
    public void ShowWarning(string message, string title) => Show(message, title, DialogIcon.Warning);

    public void ShowError(string message, string title) => Show(message, title, DialogIcon.Error);

    private void Show(string message, string title, DialogIcon icon) =>
        dialogs.ShowMessageAsync(message, title, icon).ContinueWith(
            task =>
            {
                StartupLogger.Log($"Could not show notification '{title}': {task.Exception!.GetBaseException().Message}", "ERROR");
                CrashLog.Write("GuiUserNotifier", task.Exception);
            },
            TaskContinuationOptions.OnlyOnFaulted);
}
