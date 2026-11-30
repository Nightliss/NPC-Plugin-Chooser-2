using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace NPC2.Gui.Services;

internal static class WindowOwner
{
    public static async Task ShowDialogAsync(Window window, Window? owner)
    {
        if (owner != null)
        {
            await window.ShowDialog(owner);
            return;
        }

        var closed = new TaskCompletionSource();
        window.Closed += (_, _) => closed.SetResult();
        window.Show();
        await closed.Task;
    }

    public static Window? Active(Window? except = null)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        return desktop.Windows.FirstOrDefault(w => w != except && w.IsActive)
            ?? desktop.MainWindow
            ?? desktop.Windows.LastOrDefault(w => w != except && w.IsVisible);
    }
}
