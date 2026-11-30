namespace NPC2.Core.Services.Ui;

/// <summary>The GUI's <c>IUserNotifier</c> is an adapter over this service, so backend warnings have no second path.</summary>
public interface IDialogService
{
    Task ShowMessageAsync(string message, string title, DialogIcon icon = DialogIcon.None);

    Task<bool> ConfirmAsync(string message, string title, DialogIcon icon = DialogIcon.Question, string? imagePath = null);

    Task<bool?> ChooseAsync(string message, string title, string firstChoice, string secondChoice, DialogIcon icon = DialogIcon.Question);
}

public static class DialogServiceExtensions
{
    public static Task ShowWarningAsync(this IDialogService dialogs, string message, string title = "Warning") =>
        dialogs.ShowMessageAsync(message, title, DialogIcon.Warning);

    public static Task ShowErrorAsync(this IDialogService dialogs, string message, string title = "Error") =>
        dialogs.ShowMessageAsync(message, title, DialogIcon.Error);

    public static Task ShowExceptionAsync(this IDialogService dialogs, string context, Exception ex, string title = "Error") =>
        dialogs.ShowErrorAsync(context + ExceptionLogger.GetExceptionStack(ex), title);
}
