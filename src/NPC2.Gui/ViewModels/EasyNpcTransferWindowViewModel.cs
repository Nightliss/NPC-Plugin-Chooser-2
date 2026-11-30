using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Text;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

/// <summary>One NPC (or unreadable file line) in an EasyNPC import, export or profile update.
/// <paramref name="Current"/> / <paramref name="New"/> are the before/after appearance source; the
/// window names those columns per operation. Empty cells mean "not applicable".</summary>
public sealed record EasyNpcTransferRow(string Status, string Npc, string FormKey, string Current, string New,
    string FacePlugin, string FaceGenSource, string DefaultPlugin, string Note)
{
    /// <summary>Applying this row changes nothing; hidden unless "Show unchanged" is ticked.</summary>
    public bool IsUnchanged { get; init; }

    /// <summary>Several mod entries matched and the first was used; dropped from the operation
    /// when "Use first match" is unticked.</summary>
    public bool IsAmbiguous { get; init; }

    /// <summary>The row is part of the operation (as opposed to skipped or unreadable).</summary>
    public bool IsApplicable { get; init; }
}

/// <summary>Per-operation wording for <see cref="EasyNpcTransferWindowViewModel"/>.
/// A null <paramref name="CurrentHeader"/> hides the before column (plain export has none).
/// <paramref name="ChangeLabel"/> completes the summary's "N ..." for rows that will change.</summary>
public sealed record EasyNpcTransferWindowOptions(string Title, string ConfirmVerb, string ChangeLabel,
    string? CurrentHeader, string NewHeader, IReadOnlyList<string> Notes);

/// <summary>
/// Backs the EasyNPC transfer report: one sortable/filterable row per NPC the import, export or
/// profile update touches or skips, with the go/no-go answer owned by the window. Replaced the
/// flat issue list + confirmation message boxes (2026-10-29), which at profile scale listed
/// thousands of raw FormKeys. Unchanged rows are hidden by default so the table opens on what
/// actually happens.
/// </summary>
public sealed class EasyNpcTransferWindowViewModel : ReactiveObject, IDialogViewModel, IDisposable
{
    private readonly CompositeDisposable _disposables = new();
    private readonly IClipboardService _clipboard;
    private readonly IReadOnlyList<EasyNpcTransferRow> _rows;
    private readonly string _confirmVerb;
    private readonly string _changeLabel;

    public ObservableCollection<EasyNpcTransferRow> FilteredRows { get; } = new();

    [Reactive] public string FilterText { get; set; } = string.Empty;
    [Reactive] public bool ShowUnchanged { get; set; }
    [Reactive] public bool UseFirstMatch { get; set; } = true;
    [Reactive] public string ConfirmText { get; private set; } = string.Empty;
    [Reactive] public bool CanConfirm { get; private set; }

    [Reactive] public string SummaryText { get; private set; } = string.Empty;
    public string NotesText { get; }
    public bool HasNotes { get; }
    public bool HasUnchangedRows { get; }
    public bool HasAmbiguousRows { get; }
    public string Title { get; }
    public string? CurrentHeader { get; }
    public string NewHeader { get; }

    public ReactiveCommand<Unit, Unit> CopySheetCommand { get; }

    public EasyNpcTransferWindowViewModel(EasyNpcTransferWindowOptions options, IReadOnlyList<EasyNpcTransferRow> rows,
        IClipboardService clipboard)
    {
        _clipboard = clipboard;
        _rows = rows ?? Array.Empty<EasyNpcTransferRow>();
        _confirmVerb = options.ConfirmVerb;
        _changeLabel = options.ChangeLabel;
        Title = options.Title;
        CurrentHeader = options.CurrentHeader;
        NewHeader = options.NewHeader;
        NotesText = string.Join(Environment.NewLine + Environment.NewLine, options.Notes);
        HasNotes = NotesText.Length > 0;
        HasUnchangedRows = _rows.Any(r => r.IsUnchanged);
        HasAmbiguousRows = _rows.Any(r => r.IsAmbiguous);

        ApplyFilter();
        UpdateCounts();

        this.WhenAnyValue(x => x.FilterText)
            .Throttle(TimeSpan.FromMilliseconds(150), RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilter())
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.ShowUnchanged)
            .Skip(1)
            .Subscribe(_ => { ApplyFilter(); UpdateCounts(); })
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.UseFirstMatch)
            .Skip(1)
            .Subscribe(_ => UpdateCounts())
            .DisposeWith(_disposables);

        CopySheetCommand = ReactiveCommand.CreateFromTask(CopySheet).DisposeWith(_disposables);
    }

    public event Action? RequestClose;

    public bool Confirmed { get; private set; }

    public void Confirm() => Close(true);

    public void Cancel() => Close(false);

    private void Close(bool confirmed)
    {
        Confirmed = confirmed;
        RequestClose?.Invoke();
    }

    private void UpdateCounts()
    {
        int applied = _rows.Count(r => r.IsApplicable && (UseFirstMatch || !r.IsAmbiguous));
        int changing = _rows.Count(r => r.IsApplicable && !r.IsUnchanged && (UseFirstMatch || !r.IsAmbiguous));
        int unchanged = _rows.Count(r => r.IsApplicable && r.IsUnchanged);
        int skipped = _rows.Count - applied;

        var parts = new List<string> { $"{changing} {_changeLabel}" };
        if (unchanged > 0)
        {
            parts.Add($"{unchanged} unchanged{(ShowUnchanged ? "" : " (hidden)")}");
        }

        parts.Add($"{skipped} skipped");
        SummaryText = string.Join(", ", parts) + "." +
                      (HasAmbiguousRows && UseFirstMatch ? " Rows marked \"First match used\" are included." : "");

        // Nothing to do when every applicable row is unchanged.
        CanConfirm = changing > 0;
        ConfirmText = CanConfirm ? $"{_confirmVerb} ({changing})" : _confirmVerb;
    }

    private void ApplyFilter()
    {
        FilteredRows.Clear();
        IEnumerable<EasyNpcTransferRow> query = _rows;
        if (!ShowUnchanged)
        {
            query = query.Where(r => !r.IsUnchanged);
        }

        string? s = FilterText?.Trim();
        if (!string.IsNullOrEmpty(s))
        {
            query = query.Where(r => Cells(r).Any(c => c.Contains(s, StringComparison.OrdinalIgnoreCase)));
        }
        foreach (EasyNpcTransferRow r in query)
        {
            FilteredRows.Add(r);
        }
    }

    private static string[] Cells(EasyNpcTransferRow r) =>
        [r.Status, r.Npc, r.FormKey, r.Current, r.New, r.FacePlugin, r.FaceGenSource, r.DefaultPlugin, r.Note];

    /// <summary>One flat tab-separated row per table row, headers included; always the FULL list
    /// (unchanged rows too), not the filtered view.</summary>
    private async Task CopySheet()
    {
        var headers = new List<string> { "Status", "NPC", "FormKey" };
        if (CurrentHeader != null)
        {
            headers.Add(CurrentHeader);
        }

        headers.AddRange([NewHeader, "Face Plugin", "FaceGen Source", "Default Plugin", "Note"]);

        var sb = new StringBuilder();
        sb.AppendLine(string.Join("\t", headers));
        foreach (EasyNpcTransferRow r in _rows)
        {
            List<string> cells = Cells(r).ToList();
            if (CurrentHeader == null)
            {
                cells.RemoveAt(3);
            }

            sb.AppendLine(string.Join("\t", cells.Select(TsvField.Clean)));
        }
        await _clipboard.TrySetTextAsync(sb.ToString());
    }

    public void Dispose() => _disposables.Dispose();
}
