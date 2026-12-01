using System.Text;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Services;

public class EasyNpcTranslator
{
    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly NpcConsistencyProvider _consistencyProvider;
    private readonly Lazy<NpcSelectionBarViewModel> _lazyNpcSelectionBar;
    private readonly Lazy<ModsViewModel> _lazyModListVM;
    private readonly Settings _settings;
    private readonly Lazy<ISettingsSaveRequester> _saveRequester;
    private readonly IDialogService _dialogs;
    private readonly IFilePickerService _filePicker;
    private readonly IWindowService _windows;
    private readonly IClipboardService _clipboard;

    // Table statuses, in the order rows are listed: problems first, unchanged last.
    private const string StatusUnreadable = "Unreadable line";
    private const string StatusSkipped = "Skipped";
    private const string StatusWarning = "Imported with warning";
    private const string StatusFirstMatch = "First match used";
    private static readonly string[] StatusOrder =
        [StatusUnreadable, StatusSkipped, StatusWarning, StatusFirstMatch];

    /// <summary>One NPC2 selection converted for export: <see cref="Entry"/> on success, else <see cref="Error"/>.</summary>
    private sealed record ExportResult(FormKey Npc, string ModName, EasyNpcProfileEntry? Entry, string Error);

    public EasyNpcTranslator(EnvironmentStateProvider environmentStateProvider,
        NpcConsistencyProvider consistencyProvider,
        Lazy<NpcSelectionBarViewModel> lazyNpcSelectionBar, Lazy<ModsViewModel> lazyModListVM,
        Settings settings, Lazy<ISettingsSaveRequester> saveRequester, IDialogService dialogs,
        IFilePickerService filePicker, IWindowService windows, IClipboardService clipboard)
    {
        _environmentStateProvider = environmentStateProvider;
        _consistencyProvider = consistencyProvider;
        _lazyNpcSelectionBar = lazyNpcSelectionBar;
        _lazyModListVM = lazyModListVM;
        _settings = settings;
        _saveRequester = saveRequester;
        _dialogs = dialogs;
        _filePicker = filePicker;
        _windows = windows;
        _clipboard = clipboard;
    }

    public Task ImportEasyNpc() => Import(autosave: false);
    public Task ImportEasyNpcAutosave() => Import(autosave: true);

    private async Task Import(bool autosave)
    {
        string? initialDirectory = autosave
            ? Auxilliary.GetSafeInitialDirectory(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EasyNPC"))
            : null;
        string? fileName = await _filePicker.OpenFileAsync(
            autosave ? "Read EasyNPC / NEXT Autosave" : "Select EasyNPC / NEXT Profile",
            [autosave ? new FileTypeFilter("EasyNPC Autosave", ["*.log"]) : new FileTypeFilter("EasyNPC Profile", ["*.txt"]),
                FileTypeFilter.AllFiles],
            initialDirectory);
        if (fileName == null)
        {
            return;
        }

        var issues = new List<EasyNpcIssue>();
        List<EasyNpcProfileEntry> entries;
        try
        {
            entries = EasyNpcProfile.Parse(EasyNpcProfile.ReadLines(fileName), autosave, issues);
        }
        catch (Exception ex)
        {
            await _dialogs.ShowExceptionAsync($"Could not read '{fileName}':\n", ex, "File Read Error");
            return;
        }
        if (entries.Count == 0 && issues.Count == 0)
        {
            await _dialogs.ShowMessageAsync("No NPC selections were found in this file. Current choices were kept.", "Import Empty");
            return;
        }

        List<ModSetting> mods = SnapshotMods();
        Dictionary<FormKey, string> names = NpcNames();
        var rows = issues.Select(issue => IssueRow(issue, names)).ToList();
        var pending = new List<(EasyNpcProfileEntry Entry, ModSetting Mod, bool Ambiguous)>();
        foreach (EasyNpcProfileEntry entry in entries)
        {
            EasyNpcImportMatch match = EasyNpcTransfer.FindImportCandidates(entry, mods);
            (string? ModName, FormKey SourceNpcFormKey) current = _consistencyProvider.GetSelectedMod(entry.NpcKey);
            string currentText = DescribeSelection(current.ModName, current.SourceNpcFormKey, entry.NpcKey, names);
            if (match.Candidates.Count == 0)
            {
                rows.Add(new(StatusSkipped, NpcName(entry.NpcKey, names), entry.NpcKey.ToString(), currentText, "",
                    entry.FacePlugin.FileName, FaceGenName(entry), entry.DefaultPlugin.FileName, match.Error));
                continue;
            }

            ModSetting mod = match.Candidates[0];
            ModKey? currentDefault = _settings.EasyNpcDefaultPlugins.TryGetValue(entry.NpcKey, out ModKey d) ? d : (ModKey?)null;
            var notes = new List<string>();
            if (match.Warning.Length > 0)
            {
                notes.Add(match.Warning);
            }

            if (match.IsAmbiguous)
            {
                notes.Add("Also provided by: " + string.Join(", ", match.Candidates.Skip(1).Select(m => m.DisplayName)) + ".");
            }

            bool unchanged = notes.Count == 0 &&
                             EasyNpcTransfer.IsUnchanged(match.Entry, mod, current, currentDefault);
            string status = match.IsAmbiguous ? StatusFirstMatch
                : match.Warning.Length > 0 ? StatusWarning
                : unchanged ? "Unchanged" : "Will change";
            rows.Add(new(status, NpcName(entry.NpcKey, names), entry.NpcKey.ToString(), currentText, mod.DisplayName,
                match.Entry.FacePlugin.FileName, FaceGenName(match.Entry), match.Entry.DefaultPlugin.FileName,
                string.Join(" ", notes))
            {
                IsApplicable = true,
                IsUnchanged = unchanged,
                IsAmbiguous = match.IsAmbiguous
            });
            pending.Add((match.Entry, mod, match.IsAmbiguous));
        }

        var notesText = new List<string> { "NPCs absent from this file, and skipped rows, keep their current choices." };
        if (autosave)
        {
            notesText.Insert(0, "This reads EasyNPC's automatic history without changing it. NEXT exclusions are not part of this history.");
        }

        var options = new EasyNpcTransferWindowOptions(
            autosave ? "Import from EasyNPC Autosave" : "Import from EasyNPC Profile",
            "Import", "will change", "Current NPC2 Mod", "Imported Mod", notesText);
        (bool confirmed, bool useFirstMatch) = await ConfirmTransfer(options, rows);
        if (!confirmed)
        {
            return;
        }

        int applied = 0;
        foreach ((EasyNpcProfileEntry? entry, ModSetting? mod, bool ambiguous) in pending)
        {
            if (ambiguous && !useFirstMatch)
            {
                continue;
            }

            _settings.EasyNpcDefaultPlugins[entry.NpcKey] = entry.DefaultPlugin;
            // Snapshots share this dictionary with the VM; exact plugin choices survive even
            // when the selected mod is unchanged. Persist them before the throttled settings save.
            EasyNpcTransfer.ApplyPluginChoice(entry, mod);
            _consistencyProvider.SetSelectedMod(entry.NpcKey, mod.DisplayName, entry.NpcKey, suppressSaveRequest: true);
            applied++;
        }
        _lazyModListVM.Value.SaveModSettingsToModel();
        _saveRequester.Value.RequestThrottledSave();
        _lazyNpcSelectionBar.Value.ApplyFilter(false);
        _lazyNpcSelectionBar.Value.RefreshCurrentNpcAppearanceSources();
        await _dialogs.ShowMessageAsync($"Imported {applied} NPC selections.", "Import Complete");
    }

    public async Task ExportEasyNpc(Func<IEnumerable<ModKey>> getExcludedDefaultPlugins)
    {
        if (!await HasSelections())
        {
            return;
        }

        List<ExportResult> results = BuildExportResults(null, addMissing: true, getExcludedDefaultPlugins);
        var entries = results.Where(r => r.Entry != null).ToList();
        if (results.Any(r => r.Entry == null))
        {
            Dictionary<FormKey, string> names = NpcNames();
            var rows = results.Select(r => r.Entry == null
                ? new EasyNpcTransferRow(StatusSkipped, NpcName(r.Npc, names), r.Npc.ToString(), "", r.ModName,
                    "", "", "", r.Error)
                : EntryRow("Will export", r, names, "") with { IsApplicable = true }).ToList();
            var options = new EasyNpcTransferWindowOptions("Export to EasyNPC Profile", "Save", "will be exported",
                null, "NPC2 Mod", ["Skipped NPCs are left out of the exported profile."]);
            if (!(await ConfirmTransfer(options, rows)).Confirmed)
            {
                return;
            }
        }
        if (entries.Count == 0)
        {
            return;
        }

        string? saveName = await _filePicker.SaveFileAsync("Save EasyNPC / NEXT Profile As...",
            [new FileTypeFilter("EasyNPC Profile", ["*.txt"])], suggestedFileName: "EasyNPC_Profile_Export.txt",
            defaultExtension: ".txt");
        if (saveName == null || !await CanWriteProfile(saveName))
        {
            return;
        }

        await WriteProfile(saveName, entries.Select(r => r.Entry!.Serialize()),
            $"Exported {entries.Count} NPC selections.");
    }

    public async Task UpdateEasyNpcProfile(bool addMissing, Func<IEnumerable<ModKey>> getExcludedDefaultPlugins)
    {
        if (!await HasSelections())
        {
            return;
        }

        string? openName = await _filePicker.OpenFileAsync("Select EasyNPC / NEXT Profile to Update",
            [new FileTypeFilter("EasyNPC Profile", ["*.txt"]), FileTypeFilter.AllFiles]);
        if (openName == null || !await CanWriteProfile(openName))
        {
            return;
        }

        List<string> original;
        List<EasyNpcProfileEntry> existing;
        try
        {
            original = EasyNpcProfile.ReadLines(openName);
            // Line-level problems are reported by UpdateLines, which knows what it left unchanged.
            existing = EasyNpcProfile.Parse(original, autosave: false, new List<EasyNpcIssue>());
        }
        catch (Exception ex)
        {
            await _dialogs.ShowExceptionAsync($"Could not read '{openName}':\n", ex, "File Read Error");
            return;
        }

        List<ExportResult> results = BuildExportResults(existing.ToDictionary(e => e.NpcKey), addMissing, getExcludedDefaultPlugins);
        var issues = new List<EasyNpcIssue>();
        var changes = new List<EasyNpcLineChange>();
        List<string> updated = EasyNpcProfile.UpdateLines(original,
            results.Where(r => r.Entry != null).ToDictionary(r => r.Npc, r => r.Entry!), addMissing, issues,
            out int updatedCount, out int addedCount, changes);

        Dictionary<FormKey, string> names = NpcNames();
        var byNpc = results.ToDictionary(r => r.Npc);
        var rows = issues.Select(issue => IssueRow(issue, names)).ToList();
        rows.AddRange(results.Where(r => r.Entry == null).Select(r =>
            new EasyNpcTransferRow(StatusSkipped, NpcName(r.Npc, names), r.Npc.ToString(), "", r.ModName,
                "", "", "", r.Error)));
        foreach (EasyNpcLineChange change in changes)
        {
            ExportResult result = byNpc[change.After.NpcKey] with { Entry = change.After };
            string status = change.Kind switch
            {
                EasyNpcLineChangeKind.Added => "Will add",
                EasyNpcLineChangeKind.Updated => "Will update",
                _ => "Unchanged"
            };
            rows.Add(EntryRow(status, result, names, change.Before == null ? "(not in profile)" : DescribeEntry(change.Before))
                with
            { IsApplicable = true, IsUnchanged = change.Kind == EasyNpcLineChangeKind.Unchanged });
        }

        var options = new EasyNpcTransferWindowOptions("Update EasyNPC Profile", "Save", "will change",
            "Profile Before", "NPC2 Mod",
            ["Default Plugins already in the profile are kept. Profile lines not listed here are saved unchanged."]);
        if (!(await ConfirmTransfer(options, rows)).Confirmed)
        {
            return;
        }

        string? saveName = await _filePicker.SaveFileAsync("Save Updated EasyNPC / NEXT Profile As...",
            [new FileTypeFilter("EasyNPC Profile", ["*.txt"])],
            Auxilliary.GetSafeInitialDirectory(Path.GetDirectoryName(openName)), Path.GetFileName(openName), ".txt");
        if (saveName == null || !await CanWriteProfile(saveName))
        {
            return;
        }

        await WriteProfile(saveName, updated, $"Updated {updatedCount} NPC entries and added {addedCount}.");
    }

    private async Task<(bool Confirmed, bool UseFirstMatch)> ConfirmTransfer(EasyNpcTransferWindowOptions options,
        IEnumerable<EasyNpcTransferRow> rows)
    {
        var vm = new EasyNpcTransferWindowViewModel(options, SortRows(rows), _clipboard);
        try
        {
            bool? result = await _windows.ShowDialogAsync(vm);
            return (result == true, vm.UseFirstMatch);
        }
        finally
        {
            vm.Dispose();
        }
    }

    private async Task<bool> HasSelections()
    {
        if (_settings.SelectedAppearanceMods.Count > 0)
        {
            return true;
        }

        await _dialogs.ShowMessageAsync("No NPC appearances have been selected.", "Nothing to Export");
        return false;
    }

    private List<ExportResult> BuildExportResults(
        Dictionary<FormKey, EasyNpcProfileEntry>? existing, bool addMissing,
        Func<IEnumerable<ModKey>> getExcludedDefaultPlugins)
    {
        var results = new List<ExportResult>();
        var mods = SnapshotMods().ToDictionary(mod => mod.DisplayName);
        var exclusions = new HashSet<ModKey>(getExcludedDefaultPlugins());
        foreach ((FormKey npc, (string ModName, FormKey NpcFormKey) choice) in _settings.SelectedAppearanceMods)
        {
            if (string.IsNullOrEmpty(choice.ModName))
            {
                continue;
            }

            ExportResult Fail(string error) => new(npc, choice.ModName, null, error);
            if (existing != null && !existing.ContainsKey(npc) && !addMissing)
            {
                results.Add(Fail("Absent from profile; Add Missing NPCs is disabled."));
                continue;
            }
            if (!mods.TryGetValue(choice.ModName, out ModSetting? mod))
            {
                results.Add(Fail($"Selected mod '{choice.ModName}' was not found."));
                continue;
            }
            ModKey defaultPlugin;
            if (existing != null && existing.TryGetValue(npc, out EasyNpcProfileEntry? saved))
            {
                defaultPlugin = saved.DefaultPlugin;
            }
            else if (!TryGetDefaultPlugin(npc, exclusions, out defaultPlugin, out string? defaultError))
            {
                results.Add(Fail(defaultError!));
                continue;
            }
            // TryCreateEntry also rejects shared faces (a donor NPC EasyNPC cannot express).
            results.Add(EasyNpcTransfer.TryCreateEntry(npc, choice, mod, defaultPlugin, out EasyNpcProfileEntry? entry, out string? error)
                ? new(npc, choice.ModName, entry, "")
                : Fail(error));
        }
        return results;
    }

    /// <summary>Mod entries in mod-list order (the order "first match" refers to), detached from
    /// the VMs except for the collections shared by reference.</summary>
    private List<ModSetting> SnapshotMods() => _lazyModListVM.Value.AllModSettings
        .Select(vm => new ModSetting
        {
            DisplayName = vm.DisplayName,
            CorrespondingModKeys = vm.CorrespondingModKeys.ToList(),
            CorrespondingFolderPaths = vm.CorrespondingFolderPaths.ToList(),
            IsFaceGenOnlyEntry = vm.IsFaceGenOnlyEntry,
            FaceGenOnlyNpcFormKeys = vm.FaceGenOnlyNpcFormKeys,
            NpcFormKeys = vm.NpcFormKeys,
            AvailablePluginsForNpcs = vm.AvailablePluginsForNpcs,
            NpcPluginDisambiguation = vm.NpcPluginDisambiguation
        }).ToList();

    private Dictionary<FormKey, string> NpcNames()
    {
        var names = new Dictionary<FormKey, string>();
        foreach (NpcsMenuSelectionViewModel npc in _lazyNpcSelectionBar.Value.AllNpcs)
        {
            names.TryAdd(npc.NpcFormKey, npc.DisplayName);
        }

        return names;
    }

    private static string NpcName(FormKey npc, IReadOnlyDictionary<FormKey, string> names) =>
        names.TryGetValue(npc, out string? name) ? name : "(not in NPC list)";

    private static string DescribeSelection(string? modName, FormKey source, FormKey npc,
        IReadOnlyDictionary<FormKey, string> names)
    {
        if (string.IsNullOrEmpty(modName))
        {
            return "(unassigned)";
        }

        return source == npc ? modName : $"{modName} (face of {NpcName(source, names)})";
    }

    private static string FaceGenName(EasyNpcProfileEntry entry) =>
        EasyNpcProfile.TryGetFaceModName(entry.FaceMod, out string? name) ? name : entry.FaceMod;

    private static string DescribeEntry(EasyNpcProfileEntry entry) =>
        entry.FacePlugin.FileName + (entry.FaceMod.Length > 0 ? $" + FaceGen: {FaceGenName(entry)}" : "");

    private static EasyNpcTransferRow EntryRow(string status, ExportResult result,
        IReadOnlyDictionary<FormKey, string> names, string current) =>
        new(status, NpcName(result.Npc, names), result.Npc.ToString(), current, result.ModName,
            result.Entry!.FacePlugin.FileName, FaceGenName(result.Entry), result.Entry.DefaultPlugin.FileName, "");

    private static EasyNpcTransferRow IssueRow(EasyNpcIssue issue, IReadOnlyDictionary<FormKey, string> names) =>
        issue.Npc is { } npc
            ? new(StatusSkipped, NpcName(npc, names), npc.ToString(), "", "", "", "", "",
                issue.Line is { } line ? $"Line {line}: {issue.Message}" : issue.Message)
            : new(StatusUnreadable, $"Line {issue.Line}", "", "", "", "", "", "", issue.Message);

    private static List<EasyNpcTransferRow> SortRows(IEnumerable<EasyNpcTransferRow> rows) => rows
        .OrderBy(r => Array.IndexOf(StatusOrder, r.Status) is var i and >= 0 ? i : StatusOrder.Length)
        .ThenBy(r => r.IsUnchanged)
        .ThenBy(r => r.Npc, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    private async Task<bool> CanWriteProfile(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".log", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        await _dialogs.ShowMessageAsync("EasyNPC autosave logs are read-only here. Use Import from EasyNPC Autosave to read one, " +
                                        "or save an exported text profile and load it in EasyNPC.", "Autosave Is Read-Only");
        return false;
    }

    private async Task WriteProfile(string path, IEnumerable<string> lines, string summary)
    {
        try
        {
            OutputFiles.WriteAllLines(path, lines, new UTF8Encoding(false));
            await _dialogs.ShowMessageAsync($"{summary}\n{path}", "EasyNPC Profile Saved");
        }
        catch (Exception ex)
        {
            await _dialogs.ShowExceptionAsync($"Could not save '{path}':\n", ex, "File Save Error");
        }
    }

    private bool TryGetDefaultPlugin(FormKey npcFormKey, HashSet<ModKey> excludedDefaultPlugins, out ModKey defaultPlugin, out string? errorMessage)
    {
        defaultPlugin = default;
        errorMessage = null;
        string formString = $"{npcFormKey.ModKey.FileName}#{npcFormKey.IDString()}";

        if (_settings.EasyNpcDefaultPlugins.TryGetValue(npcFormKey, out ModKey presetDefaultPlugin))
        {
            defaultPlugin = presetDefaultPlugin;
        }
        else
        {
            if (_environmentStateProvider.LinkCache == null)
            {
                errorMessage = $"NPC {formString}: Cannot determine default plugin because Link Cache is not available.";
                return false;
            }

            IEnumerable<IModContext<ISkyrimMod, ISkyrimModGetter, INpc, INpcGetter>> contexts = _environmentStateProvider.LinkCache.ResolveAllContexts<INpc, INpcGetter>(npcFormKey);
            if (!contexts.Any())
            {
                errorMessage = $"NPC {formString}: Cannot determine default plugin because no context found in Link Cache.";
                return false;
            }

            foreach (IModContext<ISkyrimMod, ISkyrimModGetter, INpc, INpcGetter> context in contexts)
            {
                if (!excludedDefaultPlugins.Contains(context.ModKey))
                {
                    defaultPlugin = context.ModKey;
                    break;
                }
            }
        }

        if (defaultPlugin.IsNull)
        {
            errorMessage = $"NPC {formString}: Could not determine a non-excluded Default Plugin.";
            return false;
        }

        return true;
    }
}
