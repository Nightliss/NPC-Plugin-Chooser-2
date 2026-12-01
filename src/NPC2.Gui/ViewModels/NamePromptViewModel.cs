using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public sealed class NamePromptViewModel : DialogViewModelBase, IDisposable
{
    private readonly CompositeDisposable _disposables = new();

    public string Title { get; }
    public string Message { get; }

    [Reactive] public string Text { get; set; }

    public ReactiveCommand<Unit, Unit> OKCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    public NamePromptViewModel(string title, string message, string defaultValue)
    {
        Title = title;
        Message = message;
        Text = defaultValue;
        OKCommand = ReactiveCommand.Create(() => Close(true)).DisposeWith(_disposables);
        CancelCommand = ReactiveCommand.Create(() => Close(false)).DisposeWith(_disposables);
    }

    public void Dispose() => _disposables.Dispose();
}
