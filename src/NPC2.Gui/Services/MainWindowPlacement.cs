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
        var position = new PixelPoint((int)settings.MainWindowLeft, (int)settings.MainWindowTop);
        var bounds = new PixelRect(position, new PixelSize((int)window.Width, (int)window.Height));
        if (window.Screens.All.Any(screen => screen.WorkingArea.Intersects(bounds)))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = position;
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
            settings.MainWindowLeft = window.Position.X;
            settings.MainWindowTop = window.Position.Y;
            settings.MainWindowWidth = window.Width;
            settings.MainWindowHeight = window.Height;
        }

        settings.MainWindowState = window.WindowState.ToPersisted();
    }
}
