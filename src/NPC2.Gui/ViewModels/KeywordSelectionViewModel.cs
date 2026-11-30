using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using NPC2.Core.Services.Ui;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public class KeywordSelectionViewModel : ReactiveObject, IDialogViewModel, IDisposable
{
    public event Action? RequestClose;

    public bool Confirmed { get; private set; }

    public string ModName { get; }
    public ObservableCollection<string> CurrentKeywords { get; }
    public ObservableCollection<string> FilteredOtherKeywords { get; } = new();
    public bool HasChanged { get; private set; }

    [Reactive] public string FilterText { get; set; } = string.Empty;
    [Reactive] public string NewKeywordText { get; set; } = string.Empty;
    [Reactive] public string? SelectedCurrentKeyword { get; set; }
    [Reactive] public string? SelectedOtherKeyword { get; set; }
    [Reactive] public string StatusText { get; private set; } = string.Empty;

    public ReactiveCommand<Unit, Unit> AddNewKeywordCommand { get; }
    public ReactiveCommand<Unit, Unit> AddFromOthersCommand { get; }
    public ReactiveCommand<Unit, Unit> RemoveSelectedCommand { get; }
    public ReactiveCommand<Unit, Unit> ClearAllCommand { get; }
    public ReactiveCommand<Unit, Unit> OKCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    private readonly IDialogService _dialogs;
    private readonly HashSet<string> _otherKeywords;
    private readonly CompositeDisposable _disposables = new();

    public KeywordSelectionViewModel(IDialogService dialogs, string modName, IEnumerable<string> currentKeywords,
        IEnumerable<string> otherKeywords)
    {
        _dialogs = dialogs;
        ModName = modName;
        CurrentKeywords = new ObservableCollection<string>(currentKeywords.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
        _otherKeywords = new HashSet<string>(otherKeywords, StringComparer.OrdinalIgnoreCase);

        AddNewKeywordCommand = ReactiveCommand.CreateFromTask(AddNewKeywordAsync).DisposeWith(_disposables);
        AddFromOthersCommand = ReactiveCommand.Create(() => AddKeyword(SelectedOtherKeyword)).DisposeWith(_disposables);
        RemoveSelectedCommand = ReactiveCommand.Create(RemoveSelected).DisposeWith(_disposables);
        ClearAllCommand = ReactiveCommand.CreateFromTask(ClearAllAsync).DisposeWith(_disposables);
        OKCommand = ReactiveCommand.Create(() =>
        {
            Confirmed = true;
            RequestClose?.Invoke();
        }).DisposeWith(_disposables);
        CancelCommand = ReactiveCommand.Create(() =>
        {
            HasChanged = false;
            RequestClose?.Invoke();
        }).DisposeWith(_disposables);

        this.WhenAnyValue(x => x.FilterText)
            .Subscribe(_ => Refresh())
            .DisposeWith(_disposables);
        Refresh();
    }

    public HashSet<string> GetKeywords() => new(CurrentKeywords, StringComparer.OrdinalIgnoreCase);

    private async Task AddNewKeywordAsync()
    {
        string newKeyword = NewKeywordText.Trim();
        if (newKeyword.Length == 0)
        {
            return;
        }

        if (CurrentKeywords.Any(k => k.Equals(newKeyword, StringComparison.OrdinalIgnoreCase)))
        {
            await _dialogs.ShowMessageAsync($"The keyword '{newKeyword}' already exists.", "Duplicate Keyword",
                DialogIcon.Information);
            return;
        }

        AddKeyword(newKeyword);
        NewKeywordText = string.Empty;
    }

    private void AddKeyword(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword) ||
            CurrentKeywords.Any(k => k.Equals(keyword, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        int index = 0;
        while (index < CurrentKeywords.Count &&
               StringComparer.OrdinalIgnoreCase.Compare(CurrentKeywords[index], keyword) < 0)
        {
            index++;
        }

        CurrentKeywords.Insert(index, keyword);
        HasChanged = true;
        Refresh();
    }

    private void RemoveSelected()
    {
        if (SelectedCurrentKeyword != null && CurrentKeywords.Remove(SelectedCurrentKeyword))
        {
            HasChanged = true;
            Refresh();
        }
    }

    private async Task ClearAllAsync()
    {
        if (CurrentKeywords.Count == 0 ||
            !await _dialogs.ConfirmAsync("Are you sure you want to remove all keywords from this mod?",
                "Clear All Keywords"))
        {
            return;
        }

        CurrentKeywords.Clear();
        HasChanged = true;
        Refresh();
    }

    private void Refresh()
    {
        string filter = FilterText.Trim();
        var current = new HashSet<string>(CurrentKeywords, StringComparer.OrdinalIgnoreCase);

        FilteredOtherKeywords.Clear();
        foreach (string keyword in _otherKeywords
                     .Where(k => !current.Contains(k))
                     .Where(k => filter.Length == 0 || k.Contains(filter, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            FilteredOtherKeywords.Add(keyword);
        }

        StatusText = $"{CurrentKeywords.Count} keyword(s) assigned. " +
                     $"{FilteredOtherKeywords.Count} keyword(s) available from other mods.";
    }

    public void Dispose()
    {
        _disposables.Dispose();
        GC.SuppressFinalize(this);
    }
}
