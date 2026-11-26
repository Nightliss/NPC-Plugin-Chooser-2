using System.Windows;
using System.Windows.Threading;
using NPC2.Core.Services;
using NPC2.Gui.Views;

namespace NPC2.Gui.Services;

public sealed class WpfUserNotifier : IUserNotifier
{
    public void ShowWarning(string message, string title) => Show(() => ScrollableMessageBox.ShowWarning(message, title));
    public void ShowError(string message, string title) => Show(() => ScrollableMessageBox.ShowError(message, title));

    private static void Show(Action show)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            return;
        }

        dispatcher.BeginInvoke(show);
    }
}
