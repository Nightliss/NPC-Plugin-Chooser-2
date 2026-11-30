using Avalonia.Controls;
using Avalonia.Input;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public static class SearchFilterHotkey
{
    /// <summary>The target is resolved per keypress so a host whose active view model changes (the main window's tabs) clears the view on screen.</summary>
    public static IDisposable Attach(Window window, Func<ISearchFilterHost?> resolveTarget)
    {
        void Handler(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.C || e.KeyModifiers != (KeyModifiers.Control | KeyModifiers.Shift))
            {
                return;
            }

            if (resolveTarget() is { } target)
            {
                target.ClearSearchFilters();
                e.Handled = true;
            }
        }

        window.AddHandler(InputElement.KeyDownEvent, Handler, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return new Detacher(() => window.RemoveHandler(InputElement.KeyDownEvent, Handler));
    }

    private sealed class Detacher(Action detach) : IDisposable
    {
        public void Dispose() => detach();
    }
}
