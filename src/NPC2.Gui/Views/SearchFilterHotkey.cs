using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

public static class SearchFilterHotkey
{
    // Window-level and tunnelling because a view-level handler misses the key while focus sits in the chrome; the target is resolved per keypress.
    public static IDisposable Attach(TopLevel window, Func<ISearchFilterHost?> resolveTarget)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(resolveTarget);

        void Handler(object? sender, KeyEventArgs e)
        {
            const KeyModifiers Required = KeyModifiers.Control | KeyModifiers.Shift;
            if (e.Key != Key.C || e.KeyModifiers != Required)
            {
                return;
            }

            ISearchFilterHost? target = resolveTarget();
            if (target == null)
            {
                return;
            }

            target.ClearSearchFilters();
            e.Handled = true;
        }

        window.AddHandler(InputElement.KeyDownEvent, Handler, RoutingStrategies.Tunnel);
        return new Detacher(() => window.RemoveHandler(InputElement.KeyDownEvent, Handler));
    }

    private sealed class Detacher(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose()
        {
            _detach?.Invoke();
            _detach = null;
        }
    }
}
