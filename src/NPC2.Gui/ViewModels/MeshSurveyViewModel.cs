using System.Reactive;
using System.Reactive.Linq;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services.CharacterViewerHost;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public sealed class MeshSurveyViewModel : ReactiveObject, IDialogViewModel, IDisposable
{
    private readonly MeshSurveyRunner _runner;
    private readonly CancellationTokenSource _cts = new();
    private string? _outputPath;
    private bool _started;
    private bool _disposed;

    public MeshSurveyViewModel(MeshSurveyRunner runner)
    {
        _runner = runner;
        CancelOrCloseCommand = ReactiveCommand.Create(CancelOrClose);
        OpenFolderCommand = ReactiveCommand.Create(
            () => Auxilliary.OpenFolder(Path.GetDirectoryName(_outputPath)!),
            this.WhenAnyValue(x => x.OutputText).Select(text => text.Length > 0));
    }

    public event Action? RequestClose;

    public bool Confirmed { get; private set; }

    [Reactive] public string Title { get; private set; } = "Mesh Survey";
    [Reactive] public double PercentComplete { get; private set; }
    [Reactive] public string StatusText { get; private set; } = "Preparing…";
    [Reactive] public string OutputText { get; private set; } = string.Empty;
    [Reactive] public bool IsFinished { get; private set; }
    [Reactive] public string CancelButtonText { get; private set; } = "Cancel";
    [Reactive] public bool CanCancel { get; private set; } = true;

    public ReactiveCommand<Unit, Unit> CancelOrCloseCommand { get; }
    public ReactiveCommand<Unit, Unit> OpenFolderCommand { get; }

    public async Task RunAsync()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        var progress = new Progress<MeshSurveyRunner.ProgressInfo>(info =>
        {
            if (info.Total > 0)
            {
                PercentComplete = (double)info.Completed / info.Total * 100.0;
            }

            StatusText = info.Total > 0 ? $"[{info.Completed}/{info.Total}] {info.CurrentLabel}" : info.CurrentLabel;
        });

        try
        {
            _outputPath = await Task.Run(() => _runner.RunAsync(progress, _cts.Token));
        }
        catch (OperationCanceledException)
        {
            Title = "Mesh Survey — Aborted";
            Finish();
            return;
        }
        catch (Exception ex)
        {
            StatusText = "Survey failed: " + ex.Message;
            Finish();
            return;
        }

        if (_outputPath != null)
        {
            Title = _cts.IsCancellationRequested ? "Mesh Survey — Aborted" : "Mesh Survey — Done";
            OutputText = "Output: " + _outputPath;
        }
        else
        {
            Title = "Mesh Survey — No eligible mods";
            StatusText = "No mods with non-empty mod folders + at least one NPC.";
        }

        Finish();
    }

    private void Finish()
    {
        IsFinished = true;
        CancelButtonText = "Close";
        CanCancel = true;
    }

    private void CancelOrClose()
    {
        if (IsFinished)
        {
            Confirmed = true;
            RequestClose?.Invoke();
            return;
        }

        CanCancel = false;
        StatusText = "Aborting…";
        _cts.Cancel();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
