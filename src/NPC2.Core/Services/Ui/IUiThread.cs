namespace NPC2.Core.Services.Ui;

public enum UiPriority
{
    Background,
    Normal,
    Send,
}

public interface IUiThread
{
    bool CheckAccess();

    void Post(Action action, UiPriority priority = UiPriority.Normal);

    /// <summary>Runs inline when <see cref="CheckAccess"/> is true.</summary>
    void Invoke(Action action);

    T Invoke<T>(Func<T> func);

    Task InvokeAsync(Action action, UiPriority priority = UiPriority.Normal);

    Task<T> InvokeAsync<T>(Func<T> func, UiPriority priority = UiPriority.Normal);
}
