using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views;

/// <summary>
/// The pre-run screening result: everything the validator rejected, as a sortable/filterable
/// table (one row per rejected NPC), with the same go/no-go answer the message box and the
/// tree dialog it replaced returned.
/// </summary>
public partial class InvalidSelectionsWindow : Window
{
    public InvalidSelectionsWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Shows the dialog modally. Returns true to skip the rejected selections and patch the rest,
    /// false to abort the run — closing the window with Esc or the title bar counts as abort,
    /// matching the No answer of the message box this replaced.
    /// </summary>
    public static bool Confirm(IReadOnlyList<Validator.InvalidSelection> entries)
    {
        var vm = new InvalidSelectionsWindowViewModel(entries);
        var window = new InvalidSelectionsWindow { DataContext = vm };
        TrySetOwner(window);

        bool? result = window.ShowDialog();
        vm.Dispose();
        return result == true;
    }

    private static void TrySetOwner(Window window)
    {
        try
        {
            var owner = Application.Current?.MainWindow
                        ?? Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
            if (owner != null && owner != window && owner.IsLoaded)
            {
                window.Owner = owner;
            }
        }
        catch (System.Exception ex)
        {
            Debug.WriteLine($"Could not set window owner: {ex.Message}");
        }
    }

    private void ContinueButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
