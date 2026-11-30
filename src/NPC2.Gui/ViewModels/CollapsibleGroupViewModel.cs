using System.Reactive;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

/// <summary>
/// Header state for one collapsible GroupBox in the NPCs view's settings bar.
///
/// This is bound straight to the group header, whose template reaches <see cref="ToggleCommand"/>
/// through this object as its DataContext, so no extra plumbing is needed.
/// </summary>
public sealed class CollapsibleGroupViewModel : ReactiveObject
{
    /// <param name="title">Caption text; doubles as the persistence key.</param>
    /// <param name="isExpanded">Initial state, restored from Settings.</param>
    /// <param name="onChanged">Invoked with (title, isExpanded) after a user toggle so the
    /// owner can write the new state back to Settings.</param>
    public CollapsibleGroupViewModel(string title, bool isExpanded, Action<string, bool>? onChanged = null)
    {
        Title = title;
        IsExpanded = isExpanded;

        // Toggling through the command is the only way IsExpanded changes, so persistence
        // hangs off it directly rather than off a WhenAnyValue subscription that would need
        // disposing and a Skip(1) to ignore the initial value.
        ToggleCommand = ReactiveCommand.Create(() =>
        {
            IsExpanded = !IsExpanded;
            onChanged?.Invoke(Title, IsExpanded);
        });
    }

    public string Title { get; }

    [Reactive] public bool IsExpanded { get; set; }

    public ReactiveCommand<Unit, Unit> ToggleCommand { get; }
}
