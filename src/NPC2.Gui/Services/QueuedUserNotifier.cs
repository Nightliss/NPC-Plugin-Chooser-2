using System.Collections.Concurrent;
using NPC2.Core.Services;

namespace NPC2.Gui.Services;

/// <summary>Holds warnings raised before the view locator exists, so the dialogs can open once the container is built.</summary>
public sealed class QueuedUserNotifier : IUserNotifier
{
    private readonly ConcurrentQueue<(bool IsError, string Message, string Title)> _pending = new();

    public void ShowWarning(string message, string title) => _pending.Enqueue((false, message, title));

    public void ShowError(string message, string title) => _pending.Enqueue((true, message, title));

    public void Replay(IUserNotifier target)
    {
        while (_pending.TryDequeue(out (bool IsError, string Message, string Title) item))
        {
            if (item.IsError)
            {
                target.ShowError(item.Message, item.Title);
            }
            else
            {
                target.ShowWarning(item.Message, item.Title);
            }
        }
    }
}
