using System.Collections.Concurrent;
using FluentAssertions;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public sealed class RunPatchHostTests
{
    [Fact]
    public async Task PromptsDoNotBlockTheUiThreadWhileTheDialogIsOpen()
    {
        using var pump = new SingleThreadPump();
        object host = NewHost(new YieldingDialogService());

        Task<bool> confirm = pump.RunAsync(() => (Task<bool>)Reflect.Invoke<Task<bool>>(host, "ConfirmWigOutfitForwardingAsync", "m", "t")!);
        Task<RecastOnlyChoice> choice = pump.RunAsync(() => Reflect.Invoke<Task<RecastOnlyChoice>>(host, "ChooseRecastOnlyAsync", "m")!);

        var finished = Task.WhenAll(confirm, choice);
        (await Task.WhenAny(finished, Task.Delay(TimeSpan.FromSeconds(5)))).Should().BeSameAs(finished);
        (await confirm).Should().BeTrue();
        (await choice).Should().Be(RecastOnlyChoice.ContinueRecastOnly);
    }

    private static object NewHost(IDialogService dialogs)
    {
        RunViewModel vm = Reflect.Uninitialized<RunViewModel>();
        Reflect.SetField(vm, "_dialogs", dialogs);
        Type hostType = typeof(RunViewModel).GetNestedType("PatchHost", System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("PatchHost not found.");
        return Activator.CreateInstance(hostType, vm) ?? throw new InvalidOperationException("PatchHost not created.");
    }

    private sealed class YieldingDialogService : IDialogService
    {
        public Task ShowMessageAsync(string message, string title, DialogIcon icon = DialogIcon.None) => Task.CompletedTask;

        public async Task<bool> ConfirmAsync(string message, string title, DialogIcon icon = DialogIcon.Question, string? imagePath = null)
        {
            await Task.Yield();
            return true;
        }

        public async Task<bool?> ChooseAsync(string message, string title, string firstChoice, string secondChoice, DialogIcon icon = DialogIcon.Question)
        {
            await Task.Yield();
            return false;
        }
    }

    private sealed class SingleThreadPump : IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly Thread _thread;

        public SingleThreadPump()
        {
            _thread = new Thread(Loop) { IsBackground = true };
            _thread.Start();
        }

        public Task<T> RunAsync<T>(Func<Task<T>> work)
        {
            var completion = new TaskCompletionSource<T>();
            _queue.Add((_ => work().ContinueWith(
                t =>
                {
                    if (t.IsFaulted)
                    {
                        completion.SetException(t.Exception.InnerExceptions);
                    }
                    else
                    {
                        completion.SetResult(t.Result);
                    }
                },
                TaskScheduler.Default), null));
            return completion.Task;
        }

        public void Dispose() => _queue.CompleteAdding();

        private void Loop()
        {
            SynchronizationContext.SetSynchronizationContext(new PumpContext(_queue));
            foreach ((SendOrPostCallback callback, object? state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }

        private sealed class PumpContext(BlockingCollection<(SendOrPostCallback Callback, object? State)> queue) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));
        }
    }
}
