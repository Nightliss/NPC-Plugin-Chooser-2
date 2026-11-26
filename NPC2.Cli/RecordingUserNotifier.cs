using NPC_Plugin_Chooser_2.BackEnd;

namespace NPC2.Cli;

/// <summary>Writes the dialogs the GUI would show to stderr and counts them, so the caller can fail on one.</summary>
public sealed class RecordingUserNotifier : IUserNotifier
{
    public int Count { get; private set; }

    public void ShowWarning(string message, string title) => Write("WARNING", message, title);
    public void ShowError(string message, string title) => Write("ERROR", message, title);

    private void Write(string level, string message, string title)
    {
        Count++;
        Console.Error.WriteLine($"{level}: {title}: {message}");
    }
}
