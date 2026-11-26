using NPC2.Core.Services;

namespace NPC2.Cli;

/// <summary>Writes the dialogs the GUI would show to stderr and counts them, so the caller can fail on one. Path warnings are printed but not counted: the caller judges those.</summary>
public sealed class RecordingUserNotifier : IUserNotifier
{
    public int Count { get; private set; }

    public void ShowWarning(string message, string title) => Write("WARNING", message, title);
    public void ShowError(string message, string title) => Write("ERROR", message, title);

    private void Write(string level, string message, string title)
    {
        if (title != SettingsPathCheck.WarningTitle)
        {
            Count++;
        }

        Console.Error.WriteLine($"{level}: {title}: {message}");
    }
}
