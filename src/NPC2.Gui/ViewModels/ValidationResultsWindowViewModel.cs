using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Text;
using NPC2.Core.Models;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

/// <summary>
/// Backs the validation results window: a flat, Excel-friendly table of findings with
/// a text filter and TSV-clipboard / CSV-file export.
/// </summary>
public sealed class ValidationResultsWindowViewModel : ReactiveObject, IRequestClose, IDisposable
{
    private readonly CompositeDisposable _disposables = new();
    private readonly IClipboardService _clipboard;
    private readonly IFilePickerService _filePicker;
    private readonly IDialogService _dialogs;
    private readonly List<ValidationIssue> _allIssues;

    public ObservableCollection<ValidationIssue> FilteredIssues { get; } = new();

    [Reactive] public string FilterText { get; set; } = string.Empty;

    // Severity toggles. Info is off by default — it is context, not a problem.
    [Reactive] public bool ShowErrors { get; set; } = true;
    [Reactive] public bool ShowWarnings { get; set; } = true;
    [Reactive] public bool ShowInfo { get; set; } = false;

    public string SummaryText { get; }
    public string NotesText { get; }
    public bool HasNotes { get; }

    public ReactiveCommand<Unit, Unit> CopyTsvCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCsvCommand { get; }

    private static readonly string[] Headers =
        { "Severity", "Check", "NPC", "FormKey", "FormID", "Selected Mod", "Issue", "Winning Source", "Details" };

    public ValidationResultsWindowViewModel(ValidationRunResult result, IClipboardService clipboard, IFilePickerService filePicker,
        IDialogService dialogs)
    {
        _dialogs = dialogs;
        _clipboard = clipboard;
        _filePicker = filePicker;
        _allIssues = result.Issues
            .OrderBy(i => SeverityRank(i.Severity))
            .ThenBy(i => i.NpcDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int errors = _allIssues.Count(i => i.Severity == ValidationSeverity.Error);
        int warnings = _allIssues.Count(i => i.Severity == ValidationSeverity.Warning);
        int infos = _allIssues.Count(i => i.Severity == ValidationSeverity.Info);
        SummaryText =
            $"Validated {result.NpcsChecked} NPC(s): {errors} error(s), {warnings} warning(s), {infos} info. " +
            (_allIssues.Count == 0 ? "No issues found." : $"{_allIssues.Count} finding(s).");

        NotesText = result.Notes.Count > 0 ? string.Join(Environment.NewLine, result.Notes) : string.Empty;
        HasNotes = result.Notes.Count > 0;

        ApplyFilter();

        this.WhenAnyValue(x => x.FilterText)
            .Throttle(TimeSpan.FromMilliseconds(150), RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilter())
            .DisposeWith(_disposables);

        // Severity toggles apply immediately (no throttle — they are discrete clicks).
        this.WhenAnyValue(x => x.ShowErrors, x => x.ShowWarnings, x => x.ShowInfo)
            .Skip(1)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilter())
            .DisposeWith(_disposables);

        CopyTsvCommand = ReactiveCommand.CreateFromTask(CopyTsv).DisposeWith(_disposables);
        SaveCsvCommand = ReactiveCommand.CreateFromTask(SaveCsv).DisposeWith(_disposables);
    }

    private static int SeverityRank(ValidationSeverity s) => s switch
    {
        ValidationSeverity.Error => 0,
        ValidationSeverity.Warning => 1,
        _ => 2
    };

    private bool IsSeverityShown(ValidationIssue i) => i.Severity switch
    {
        ValidationSeverity.Error => ShowErrors,
        ValidationSeverity.Warning => ShowWarnings,
        _ => ShowInfo
    };

    private void ApplyFilter()
    {
        FilteredIssues.Clear();
        IEnumerable<ValidationIssue> query = _allIssues.Where(IsSeverityShown);
        string? s = FilterText?.Trim();
        if (!string.IsNullOrEmpty(s))
        {
            query = query.Where(i =>
                i.NpcDisplayName.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                i.NpcFormKey.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                i.NpcFormId.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                i.SelectedMod.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                i.Issue.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                i.WinningSource.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                i.CheckText.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                i.SeverityText.Contains(s, StringComparison.OrdinalIgnoreCase));
        }
        foreach (ValidationIssue i in query)
        {
            FilteredIssues.Add(i);
        }
    }

    private async Task CopyTsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join("\t", Headers));
        foreach (ValidationIssue i in FilteredIssues)
        {
            sb.AppendLine(string.Join("\t", Row(i).Select(TsvField.Clean)));
        }
        await _clipboard.TrySetTextAsync(sb.ToString());
    }

    // The saved file is the archive: every row, not the filtered view.
    private Task SaveCsv() =>
        CsvReport.SaveAsync(_filePicker, _dialogs, "Save Validation Report", "ValidationReport.csv", Headers,
            _allIssues.Select(i => (IEnumerable<string?>)Row(i)));

    private static string[] Row(ValidationIssue i) =>
        new[] { i.SeverityText, i.CheckText, i.NpcDisplayName, i.NpcFormKey, i.NpcFormId, i.SelectedMod, i.Issue, i.WinningSource, i.Details };

    public event Action? RequestClose;

    public void Close() => RequestClose?.Invoke();

    public void Dispose() => _disposables.Dispose();
}
