using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public sealed class SplashScreenViewModel : ReactiveObject, IRequestClose, IDisposable
{
    [Reactive] public string ProgramVersion { get; private set; }
    [Reactive] public double ProgressValue { get; private set; }
    [Reactive] public string OperationText { get; private set; }
    [Reactive] public string? StepText { get; private set; }
    [Reactive] public string ElapsedTimeString { get; private set; }

    private readonly ConcurrentBag<(int Seq, InitializationWarning Warning)> _pendingWarnings = new();
    private int _warningSeq;

    public ReactiveCommand<Unit, Unit> OkCommand { get; }

    private readonly CompositeDisposable _disposables = new();
    private readonly Subject<string> _progressSubject = new();
    private readonly IUiThread _uiThread;
    private readonly IDialogService _dialogs;
    private readonly Stopwatch _stopwatch;
    private readonly SerialDisposable _timer = new();
    private int _closed;
    private volatile bool _disposed;

    private int _itemsProcessedInStep;
    private int _totalItemsInStep = 1;

    public event Action? RequestClose;

    public SplashScreenViewModel(string programVersion, IUiThread uiThread, IDialogService dialogs, IScheduler? scheduler = null)
    {
        IScheduler timing = scheduler ?? DefaultScheduler.Instance;
        _uiThread = uiThread;
        _dialogs = dialogs;
        ProgramVersion = programVersion;
        OperationText = "Initializing...";
        ProgressValue = 0;
        ElapsedTimeString = "Elapsed: 00:00:00";

        _stopwatch = Stopwatch.StartNew();
        _timer.DisposeWith(_disposables);
        _timer.Disposable = Observable.Interval(TimeSpan.FromSeconds(1), timing)
            .Subscribe(_ => _uiThread.Post(() => ElapsedTimeString = $"Elapsed: {_stopwatch.Elapsed:hh\\:mm\\:ss}"));

        _progressSubject
            .Throttle(TimeSpan.FromMilliseconds(100), timing)
            .Subscribe(message => _uiThread.Post(() =>
            {
                double newPercentage = ((double)_itemsProcessedInStep / _totalItemsInStep) * 100.0;
                ProgressValue = Math.Min(100, newPercentage);
                OperationText = message;
            }))
            .DisposeWith(_disposables);

        _progressSubject.DisposeWith(_disposables);

        OkCommand = ReactiveCommand.CreateFromTask(CloseSplashScreenAsync).DisposeWith(_disposables);
    }

    public void UpdateProgress(double percent, string message)
    {
        _uiThread.Invoke(() =>
        {
            ProgressValue = percent;
            OperationText = message;
        });
    }

    /// <summary>
    /// A thread-safe, throttled method to report progress.
    /// </summary>
    public void IncrementProgress(string message)
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Increment(ref _itemsProcessedInStep);
        _progressSubject.OnNext(message);
    }

    public void UpdateStep(string stepMessage, int totalItemsInStep = 1)
    {
        if (_disposed)
        {
            return;
        }

        _uiThread.Invoke(() =>
        {
            StepText = stepMessage;
            ProgressValue = 0;
            OperationText = "Please wait...";
            _itemsProcessedInStep = 0;
            _totalItemsInStep = totalItemsInStep > 0 ? totalItemsInStep : 1;
        });
    }

    /// <summary>
    /// Shows queued warnings once, then raises <see cref="RequestClose"/> for the shell to close its window.
    /// </summary>
    public async Task CloseSplashScreenAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        await await _uiThread.InvokeAsync(CloseCoreAsync);
    }

    private async Task CloseCoreAsync()
    {
        try
        {
            string rendered = RenderPendingWarnings();
            if (!string.IsNullOrEmpty(rendered))
            {
                await _dialogs.ShowMessageAsync(rendered, "Initialization Warning");
            }
        }
        finally
        {
            Dispose();
            RequestClose?.Invoke();
        }
    }

    /// <summary>
    /// Queues a structured warning to be displayed (grouped by root cause) when the splash closes.
    /// </summary>
    public void ReportWarning(InitializationWarning warning)
    {
        if (warning == null)
        {
            return;
        }

        int seq = Interlocked.Increment(ref _warningSeq);
        _pendingWarnings.Add((seq, warning));
    }

    /// <summary>
    /// Groups pending warnings by (concrete type, GroupKey) and renders each group through
    /// its type-specific renderer. Group order is first-arrival (min seq within group).
    /// </summary>
    private string RenderPendingWarnings()
    {
        if (_pendingWarnings.IsEmpty)
        {
            return string.Empty;
        }

        var snapshot = new List<(int Seq, InitializationWarning Warning)>();
        while (_pendingWarnings.TryTake(out (int Seq, InitializationWarning Warning) item))
        {
            snapshot.Add(item);
        }

        IEnumerable<string> groups = snapshot
            .GroupBy(x => (x.Warning.GetType(), x.Warning.GroupKey))
            .Select(g =>
            {
                var ordered = g.OrderBy(x => x.Seq).ToList();
                var warnings = ordered.Select(x => x.Warning).ToList();
                string rendered = warnings[0].Render(warnings);
                return (MinSeq: ordered[0].Seq, Rendered: rendered);
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.Rendered))
            .OrderBy(x => x.MinSeq)
            .Select(x => x.Rendered);

        return string.Join(Environment.NewLine + Environment.NewLine, groups);
    }

    public void Dispose()
    {
        _disposed = true;
        _stopwatch.Stop();
        _disposables.Dispose();
    }
}
