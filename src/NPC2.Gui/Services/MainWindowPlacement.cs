using Avalonia;
using Avalonia.Controls;
using NPC2.Core.Models;

namespace NPC2.Gui.Services;

internal static class MainWindowPlacement
{
    public static void Apply(Window window, Settings settings)
    {
        window.Width = settings.MainWindowWidth;
        window.Height = settings.MainWindowHeight;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        if ((window.Screens.Primary ?? (window.Screens.All.Count > 0 ? window.Screens.All[0] : null)) is { } primary)
        {
            PixelRect area = primary.WorkingArea;
            window.Position = new PixelPoint(
                area.X + Math.Max(0, (area.Width - (int)window.Width) / 2),
                area.Y + Math.Max(0, (area.Height - (int)window.Height) / 2));
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.WindowState = settings.MainWindowState == PersistedWindowState.Minimized
            ? WindowState.Normal
            : settings.MainWindowState.ToAvalonia();
    }

    public static void Save(Window window, Settings settings)
    {
        if (window.WindowState == WindowState.Normal)
        {
            settings.MainWindowWidth = window.Width;
            settings.MainWindowHeight = window.Height;
        }

        settings.MainWindowState = window.WindowState.ToPersisted();
    }
}
