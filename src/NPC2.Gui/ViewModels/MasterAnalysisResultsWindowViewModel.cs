using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using System.Text;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

/// <summary>
/// Backs the Analyze Masters results window: one sortable/filterable table row per reference
/// found (Master, Record, Appearance Mod, Reference), matching the tabular format of the
/// Validate Output and pre-run invalid-selections windows. A master with no references still
/// gets a row — "this master may be unnecessary" is the finding the feature exists to surface.
/// The old indented text report remains available via Copy Text, so anything a user has
/// previously pasted into a bug report still looks familiar.
/// </summary>
public sealed class MasterAnalysisResultsWindowViewModel : ReactiveObject, IRequestClose, IDisposable
{
    /// <summary>One table row. AppearanceMod is only populated for NPC source records with a
    /// selection; the no-references placeholder row carries an empty Record.</summary>
    public sealed record MasterAnalysisRow(string Master, string SourceRecord, string AppearanceMod, string Reference);

    private readonly CompositeDisposable _disposables = new();
    private readonly IClipboardService _clipboard;
    private readonly IFilePickerService _filePicker;
    private readonly IDialogService _dialogs;
    private readonly List<MasterAnalysisRow> _allRows;
    private readonly string _textReport;

    public ObservableCollection<MasterAnalysisRow> FilteredRows { get; } = new();

    [Reactive] public string FilterText { get; set; } = string.Empty;

    public string SummaryText { get; }

    public ReactiveCommand<Unit, Unit> CopyTextCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyTsvCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveCsvCommand { get; }

    private static readonly string[] Headers = { "Master", "Record", "Appearance Mod", "Reference" };

    public MasterAnalysisResultsWindowViewModel(MasterAnalysisResult result, string textReport,
        IClipboardService clipboard, IFilePickerService filePicker,
        IDialogService dialogs)
    {
        _dialogs = dialogs;
        _clipboard = clipboard;
        _filePicker = filePicker;
        _textReport = textReport;

        _allRows = new List<MasterAnalysisRow>();
        int mastersWithoutReferences = 0;
        foreach (ModKey master in result.AnalyzedMasters)
        {
            List<MasterReference> references = result.ReferencesByMaster.GetValueOrDefault(master) ?? new List<MasterReference>();
            if (references.Count == 0)
            {
                mastersWithoutReferences++;
                _allRows.Add(new MasterAnalysisRow(master.FileName, string.Empty, string.Empty,
                    "(No references found. This master may be unnecessary, or references may be in record types not analyzed.)"));
                continue;
            }

            foreach (MasterReference? reference in references)
            {
                _allRows.Add(new MasterAnalysisRow(
                    master.FileName,
                    reference.SourceRecord,
                    reference.AppearanceModInfo ?? string.Empty,
                    reference.ReferencePath));
            }
        }

        int totalReferences = _allRows.Count - mastersWithoutReferences;
        SummaryText =
            $"Analyzed {result.AnalyzedMasters.Count} master(s) in {result.TargetPlugin.FileName}: " +
            $"{totalReferences} reference(s) found." +
            (mastersWithoutReferences > 0 ? $" {mastersWithoutReferences} master(s) had no references." : string.Empty);

        ApplyFilter();

        this.WhenAnyValue(x => x.FilterText)
            .Throttle(TimeSpan.FromMilliseconds(150), RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilter())
            .DisposeWith(_disposables);

        CopyTextCommand = ReactiveCommand.CreateFromTask(CopyText).DisposeWith(_disposables);
        CopyTsvCommand = ReactiveCommand.CreateFromTask(CopyTsv).DisposeWith(_disposables);
        SaveCsvCommand = ReactiveCommand.CreateFromTask(SaveCsv).DisposeWith(_disposables);
    }

    private void ApplyFilter()
    {
        FilteredRows.Clear();
        IEnumerable<MasterAnalysisRow> query = _allRows;
        string? s = FilterText?.Trim();
        if (!string.IsNullOrEmpty(s))
        {
            query = query.Where(r =>
                r.Master.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.SourceRecord.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.AppearanceMod.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                r.Reference.Contains(s, StringComparison.OrdinalIgnoreCase));
        }
        foreach (MasterAnalysisRow r in query)
        {
            FilteredRows.Add(r);
        }
    }

    /// <summary>The classic indented report (grouped by master, then source record). Always the
    /// full analysis, independent of the filter — the copy is the durable record.</summary>
    private Task CopyText() => _clipboard.TrySetTextAsync(_textReport);

    private async Task CopyTsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join("\t", Headers));
        foreach (MasterAnalysisRow r in FilteredRows)
        {
            sb.AppendLine(string.Join("\t", Row(r).Select(TsvField.Clean)));
        }
        await _clipboard.TrySetTextAsync(sb.ToString());
    }

    // The saved file is the archive: every row, not the filtered view.
    private Task SaveCsv() =>
        CsvReport.SaveAsync(_filePicker, _dialogs, "Save Master Analysis Report", "MasterAnalysisReport.csv", Headers,
            _allRows.Select(r => (IEnumerable<string?>)Row(r)));

    private static string[] Row(MasterAnalysisRow r) =>
        new[] { r.Master, r.SourceRecord, r.AppearanceMod, r.Reference };

    public event Action? RequestClose;

    public void Close() => RequestClose?.Invoke();

    public void Dispose() => _disposables.Dispose();
}
