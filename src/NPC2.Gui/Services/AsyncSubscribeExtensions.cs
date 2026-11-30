using System.Reactive.Linq;

namespace NPC2.Gui.Services;

internal static class AsyncSubscribeExtensions
{
    /// <summary>Runs <paramref name="onNext"/> for one item at a time; a throw goes to <paramref name="onError"/> so the stream stays alive.</summary>
    public static IDisposable SubscribeSerialAsync<T>(this IObservable<T> source, Func<T, Task> onNext, Func<Exception, Task>? onError = null) =>
        source.Select(item => Observable.FromAsync(async () =>
        {
            try
            {
                await onNext(item);
            }
            catch (Exception ex) when (onError != null)
            {
                await onError(ex);
            }
        })).Concat().Subscribe();
}
