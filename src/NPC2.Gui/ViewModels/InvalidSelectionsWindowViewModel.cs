using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Text;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

/// <summary>
/// Backs the pre-run "Invalid Selections Found" dialog: the rejections the screening pass
/// produced, one sortable/filterable table row per rejected NPC (Issue, Mod, NPC, FormKey,
/// Missing Record — the same columns the spreadsheet export always had), plus text/spreadsheet
/// export of the full list. Replaced the issue → mod → NPC tree at the user's direction
/// (2026-08-19): at load-order scale the tree was too busy to parse, where a grid sorts and
/// filters. The window itself owns the go/no-go answer (DialogResult); this type is purely the
/// presentation of what would be skipped.
/// </summary>
public sealed class InvalidSelectionsWindowViewModel : ReactiveObject, IDialogViewModel, IDisposable
{
    private readonly CompositeDisposable _disposables = new();
    private readonly IClipboardService _clipboard;
    private readonly IReadOnlyList<Validator.InvalidSelection> _entries;

    /// <summary>The rows the filter currently admits, in screening order (the DataGrid's
    /// user-initiated column sorts act on top). Bound straight to
    /// <see cref="Validator.InvalidSelection"/> — the record already carries every column.</summary>
    public ObservableCollection<Validator.InvalidSelection> FilteredRows { get; } = new();

    [Reactive] public string FilterText { get; set; } = string.Empty;

    public string SummaryText { get; }

    public ReactiveCommand<Unit, Unit> CopyTextCommand { get; }
    public ReactiveCommand<Unit, Unit> CopySheetCommand { get; }

    public event Action? RequestClose;

    public bool Confirmed { get; private set; }

    public void Confirm() => Close(true);

    public void Cancel() => Close(false);

    private void Close(bool confirmed)
    {
        Confirmed = confirmed;
        RequestClose?.Invoke();
    }

    private static readonly string[] SheetHeaders = { "Issue", "Mod", "NPC", "FormKey", "Missing Record" };

    public InvalidSelectionsWindowViewModel(IReadOnlyList<Validator.InvalidSelection> entries, IClipboardService clipboard)
    {
        _clipboard = clipboard;
        _entries = entries ?? Array.Empty<Validator.InvalidSelection>();

        int npcCount = _entries.Count;
        int modCount = _entries.Select(e => e.ModName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int issueCount = _entries.Select(e => e.Reason).Distinct(StringComparer.Ordinal).Count();
        SummaryText =
            $"Found {npcCount} invalid NPC selection{(npcCount == 1 ? string.Empty : "s")} " +
            $"across {modCount} mod{(modCount == 1 ? string.Empty : "s")} and " +
            $"{issueCount} issue{(issueCount == 1 ? string.Empty : "s")}. " +
            "These NPCs will be skipped.";

        ApplyFilter();

        this.WhenAnyValue(x => x.FilterText)
            .Throttle(TimeSpan.FromMilliseconds(150), RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilter())
            .DisposeWith(_disposables);

        CopyTextCommand = ReactiveCommand.CreateFromTask(CopyText).DisposeWith(_disposables);
        CopySheetCommand = ReactiveCommand.CreateFromTask(CopySheet).DisposeWith(_disposables);
    }

    private void ApplyFilter()
    {
        FilteredRows.Clear();
        IEnumerable<Validator.InvalidSelection> query = _entries;
        string? s = FilterText?.Trim();
        if (!string.IsNullOrEmpty(s))
        {
            query = query.Where(e =>
                e.Reason.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                e.ModName.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                e.NpcDescription.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                e.NpcFormKey.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                e.Detail.Contains(s, StringComparison.OrdinalIgnoreCase));
        }
        foreach (Validator.InvalidSelection e in query)
        {
            FilteredRows.Add(e);
        }
    }

    /// <summary>The indented report — the same text the old message box showed, so anything a
    /// user has previously pasted into a bug report still looks familiar. Always the FULL list,
    /// not the filtered view: the copy is the durable record.</summary>
    private Task CopyText() => _clipboard.TrySetTextAsync(Validator.FormatInvalidSelectionsReport(_entries));

    /// <summary>One flat tab-separated row per rejected NPC, headers included: pastes straight
    /// into Excel as five columns matching the grid. Always the FULL list, not the filtered
    /// view. The last column is empty for rejections that carry no per-NPC detail.</summary>
    private async Task CopySheet()
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join("\t", SheetHeaders));
        foreach (Validator.InvalidSelection e in _entries)
        {
            sb.AppendLine(string.Join("\t",
                new[] { e.Reason, e.ModName, e.NpcDescription, e.NpcFormKey, e.Detail }.Select(TsvField.Clean)));
        }
        await _clipboard.TrySetTextAsync(sb.ToString());
    }

    public void Dispose() => _disposables.Dispose();
}
