namespace NPC_Plugin_Chooser_2.BackEnd;

public interface IUserNotifier
{
    void ShowWarning(string message, string title);
    void ShowError(string message, string title);
}

/// <summary>Where backend code reports a problem the user must see. The WPF app swaps in a dialog implementation at startup.</summary>
public static class UserNotification
{
    public static IUserNotifier Current { get; set; } = new ConsoleUserNotifier();
}

public sealed class ConsoleUserNotifier : IUserNotifier
{
    public void ShowWarning(string message, string title) => Console.Error.WriteLine($"WARNING: {title}: {message}");
    public void ShowError(string message, string title) => Console.Error.WriteLine($"ERROR: {title}: {message}");
}
