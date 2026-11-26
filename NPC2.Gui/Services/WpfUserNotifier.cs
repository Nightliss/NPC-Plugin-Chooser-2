using System.Windows;
using NPC2.Views;

namespace NPC2.Services;

public sealed class WpfUserNotifier : IUserNotifier
{
    public void ShowWarning(string message, string title) => Show(() => ScrollableMessageBox.ShowWarning(message, title));
    public void ShowError(string message, string title) => Show(() => ScrollableMessageBox.ShowError(message, title));

    private static void Show(Action show)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        dispatcher.BeginInvoke(show);
    }
}
