using System.Windows.Input;

namespace NPC2.Gui.Views;

internal static class CommandExtensions
{
    public static void TryExecute(this ICommand command, object? parameter = null)
    {
        if (command.CanExecute(parameter))
        {
            command.Execute(parameter);
        }
    }
}
