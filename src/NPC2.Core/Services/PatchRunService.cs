using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using Mutagen.Bethesda.Strings;
using Noggog;
using NPC2.Core.Models;
using NPC2.Core.Services.OutfitDistribution;

namespace NPC2.Core.Services;

public enum RecastOnlyChoice
{
    Cancel,
    SwitchToHybrid,
    ContinueRecastOnly
}

public enum PatchRunOutcome
{
    Completed,
    NoModSettings,
    ArchiveListUnusable,
    DeclinedByUser
}

/// <summary>What a patch run needs from whoever drives it: answers to its prompts and phase notifications.</summary>
public interface IPatchRunHost
{
    void Log(string message, bool isError = false, bool forceLog = false);
    void WaitingForUser();
    Task<bool> ConfirmWigOutfitForwardingAsync(string message, string title);
    Task<RecastOnlyChoice> ChooseRecastOnlyAsync(string message);
    void SwitchRecastModeToHybrid();
    Task<bool> ConfirmInvalidSelectionsAsync(IReadOnlyList<Validator.InvalidSelection> details);
    void ValidationStarted();
    void ValidationFinished(TimeSpan elapsed);
    void PatchingStarted();
}

/// <summary>Runs a patch: screening, confirmations, optional output splitting, then the Patcher.</summary>
public class PatchRunService
{
    private readonly EnvironmentStateProvider _environmentStateProvider;
    private readonly Settings _settings;
    private readonly Patcher _patcher;
    private readonly Validator _validator;
    private readonly IReadOnlyList<OptionalUIModule> _loggedModules;

    public PatchRunService(
        EnvironmentStateProvider environmentStateProvider,
        Settings settings,
        Patcher patcher,
        Validator validator,
        AssetHandler assetHandler,
        BsaHandler bsaHandler,
        SkyPatcherInterface skyPatcherInterface,
        RecastInterface recastInterface,
        RecordDeltaPatcher recordDeltaPatcher,
        ForwardedOutfitDistributor forwardedOutfitDistributor)
    {
        _environmentStateProvider = environmentStateProvider;
        _settings = settings;
        _patcher = patcher;
        _validator = validator;
        _loggedModules =
        [
            patcher, validator, assetHandler, bsaHandler, recordDeltaPatcher,
            skyPatcherInterface, recastInterface, forwardedOutfitDistributor
        ];
    }

    public void ConnectToUILogger(Action<string, bool, bool>? appendLog, Action<int, int, string>? updateProgress,
        Action? resetProgress, Action? resetLog)
    {
        foreach (OptionalUIModule module in _loggedModules)
        {
            module.ConnectToUILogger(appendLog, updateProgress, resetProgress, resetLog);
        }
    }

    /// <summary>Throws on failure and on cancellation; the caller owns reporting both.</summary>
    public async Task<PatchRunOutcome> RunAsync(string selectedNpcGroup, IPatchRunHost host, CancellationToken token)
    {
        CaseInsensitivePath.Clear();
        CaseInsensitivePath.Warn = message => host.Log($"WARNING: {message}", forceLog: true);
        try
        {
            if (_environmentStateProvider.ArchiveListBlocker is { } blocker)
            {
                host.Log($"ERROR: {blocker} Aborting.", true);
                return PatchRunOutcome.ArchiveListUnusable;
            }

            if (_settings.ModSettings == null || _settings.ModSettings.Count == 0)
            {
                host.Log("ERROR: No Mod Settings configured. Aborting.", true);
                return PatchRunOutcome.NoModSettings;
            }

            Dictionary<string, ModSetting> modSettingsMap = _patcher.BuildModSettingsMap();

            if (!await ConfirmWigOutfitForwardingAsync(modSettingsMap, host))
            {
                return PatchRunOutcome.DeclinedByUser;
            }

            if (!await ConfirmRecastOnlyAsync(modSettingsMap, host))
            {
                return PatchRunOutcome.DeclinedByUser;
            }

            await _patcher.PreInitializationLogicAsync();

            NpcDiagnosticLogger.Configure(BuildNpcLogTargets());

            host.ValidationStarted();
            DateTime validationStart = DateTime.Now;
            Validator.ValidationReport validationReport = await _validator.ScreenSelectionsAsync(modSettingsMap, selectedNpcGroup, token);
            TimeSpan validationTime = DateTime.Now - validationStart;
            host.ValidationFinished(validationTime);

            _patcher.RecordScreenedOutNpcs(_validator.GetRejectedSelections());

            if (validationReport.InvalidSelections.Count > 0)
            {
                host.WaitingForUser();

                IReadOnlyList<Validator.InvalidSelection> details = validationReport.DetailedSelections;
                if (!details.Any())
                {
                    details = validationReport.InvalidSelections
                        .Select(line => new Validator.InvalidSelection(line, "(unspecified)", "Invalid selection"))
                        .ToList();
                }

                if (!await host.ConfirmInvalidSelectionsAsync(details))
                {
                    host.Log("Patching cancelled by user due to invalid selections.");
                    return PatchRunOutcome.DeclinedByUser;
                }
            }

            host.PatchingStarted();
            DateTime patchingStart = DateTime.Now;

            var validSelections = _validator.GetScreeningCache().Where(kv => kv.Value.SelectionIsValid).ToList();

            _environmentStateProvider.OutputMod = new SkyrimMod(
                ModKey.FromName(_environmentStateProvider.OutputPluginName, ModType.Plugin),
                _environmentStateProvider.SkyrimVersion);

            if (_settings.SplitOutput && validSelections.Count > 0)
            {
                host.Log("\nSplitting output based on user settings...", forceLog: true);
                List<PatchingBatch> batches = CreatePatchingBatches(validSelections);
                host.Log($"Created {batches.Count} patching batches.", forceLog: true);

                for (int i = 0; i < batches.Count; i++)
                {
                    PatchingBatch batch = batches[i];
                    token.ThrowIfCancellationRequested();

                    string originalPluginName = Path.GetFileNameWithoutExtension(_environmentStateProvider.OutputPluginName);
                    string newPluginName = string.IsNullOrWhiteSpace(batch.Suffix)
                        ? originalPluginName
                        : $"{originalPluginName}_{batch.Suffix}";

                    host.Log(
                        $"\n--- Processing Batch {i + 1}/{batches.Count}: {newPluginName} ({batch.Selections.Count} NPCs) ---",
                        forceLog: true);

                    _environmentStateProvider.OutputMod = new SkyrimMod(
                        ModKey.FromName(newPluginName, ModType.Plugin), _environmentStateProvider.SkyrimVersion);

                    await _patcher.RunPatchingLogic(batch.Selections, false, i == 0, token);
                }

                _patcher.WriteUnifiedTokenFile();
            }
            else
            {
                await _patcher.RunPatchingLogic(validSelections, false, true, token);
                _patcher.WriteUnifiedTokenFile();
            }

            TimeSpan totalDuration = validationTime + (DateTime.Now - patchingStart);
            host.Log($"\nPatch generation process completed in {totalDuration:hh\\:mm\\:ss}.", forceLog: true);
            return PatchRunOutcome.Completed;
        }
        finally
        {
            NpcDiagnosticLogger.Shutdown();
            CaseInsensitivePath.Clear();
            CaseInsensitivePath.Warn = null;
        }
    }

    private async Task<bool> ConfirmWigOutfitForwardingAsync(Dictionary<string, ModSetting> modSettingsMap, IPatchRunHost host)
    {
        if (!_settings.SkyPatcherDirectivesAvailable || _settings.SuppressPopupWarnings)
        {
            return true;
        }

        var outfitForwardingMods = modSettingsMap.Values
            .Where(ms => _settings.GetEffectiveWigMode(ms) == WigHandlingMode.ForwardToOutfit)
            .Select(ms => ms.DisplayName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (outfitForwardingMods.Count == 0)
        {
            return true;
        }

        host.WaitingForUser();

        var warning = new StringBuilder(HandlingModeDisplay.SkyPatcherForwardToOutfitWarning);
        warning.AppendLine().AppendLine();
        warning.AppendLine(CultureInfo.InvariantCulture, $"Wigs forward to outfits for {outfitForwardingMods.Count} mod(s):");
        foreach (string? modName in outfitForwardingMods)
        {
            warning.AppendLine("    " + modName);
        }
        warning.Append("\nContinue patching anyway?");

        if (await host.ConfirmWigOutfitForwardingAsync(warning.ToString(), HandlingModeDisplay.SkyPatcherForwardToOutfitWarningTitle))
        {
            return true;
        }

        host.Log("Patching aborted: SkyPatcher mode with wigs forwarded to outfits.", true);
        return false;
    }

    private async Task<bool> ConfirmRecastOnlyAsync(Dictionary<string, ModSetting> modSettingsMap, IPatchRunHost host)
    {
        if (!(_settings.UsesRecast && _settings.RecastMode == RecastMode.RecastOnly && !_settings.SuppressPopupWarnings))
        {
            return true;
        }

        var outfitMods = modSettingsMap.Values.Where(ms => ms.IncludeOutfits)
            .Select(ms => ms.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var keywordMods = modSettingsMap.Values.Where(ms => ms.Keywords.Any(k => !string.IsNullOrWhiteSpace(k)))
            .Select(ms => ms.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (outfitMods.Count == 0 && keywordMods.Count == 0)
        {
            return true;
        }

        host.WaitingForUser();

        var message = new StringBuilder(
            "Recast-only output applies faces but cannot deliver race changes, outfits or keywords. " +
            "Cross-race selections that would not render correctly are skipped during screening.");
        message.AppendLine().AppendLine();
        if (outfitMods.Count > 0)
        {
            message.AppendLine(CultureInfo.InvariantCulture, $"Include Outfits is on for {outfitMods.Count} mod(s); their outfits will not be applied:");
            foreach (string? name in outfitMods)
            {
                message.AppendLine("    " + name);
            }

            message.AppendLine();
        }
        if (keywordMods.Count > 0)
        {
            message.AppendLine(CultureInfo.InvariantCulture, $"{keywordMods.Count} mod(s) add keywords, which will not be applied:");
            foreach (string? name in keywordMods)
            {
                message.AppendLine("    " + name);
            }

            message.AppendLine();
        }
        message.Append("Hybrid keeps the Recast faces and delivers these through SkyPatcher.");

        switch (await host.ChooseRecastOnlyAsync(message.ToString()))
        {
            case RecastOnlyChoice.Cancel:
                host.Log("Patching aborted at the Recast-only warning.", true);
                return false;
            case RecastOnlyChoice.SwitchToHybrid:
                host.SwitchRecastModeToHybrid();
                _settings.RecastMode = RecastMode.Hybrid;
                host.Log("Recast mode switched to Hybrid for this and later runs.", false, true);
                return true;
            default:
                return true;
        }
    }

    /// <summary>
    /// Resolves the user-selected "NPCs to log" (<see cref="Settings.NpcsToLog"/>)
    /// into (FormKey, display-string) pairs for <see cref="NpcDiagnosticLogger"/>.
    /// The display string is the NPC's name (falling back to EditorID/FormKey) and
    /// becomes the per-NPC log filename; the FormKey is appended for uniqueness.
    /// </summary>
    private List<(FormKey FormKey, string DisplayString)> BuildNpcLogTargets()
    {
        var targets = new List<(FormKey, string)>();
        List<FormKey> toLog = _settings.NpcsToLog;
        if (toLog == null || toLog.Count == 0)
        {
            return targets;
        }

        Language? lang = _settings.LocalizationLanguage;
        ILinkCache<ISkyrimMod, ISkyrimModGetter>? linkCache = _environmentStateProvider.LinkCache;

        foreach (FormKey formKey in toLog)
        {
            if (formKey.IsNull)
            {
                continue;
            }

            string display = formKey.ToString();
            if (linkCache != null && linkCache.TryResolve<INpcGetter>(formKey, out INpcGetter? npc) && npc != null)
            {
                display = Auxilliary.GetLogString(npc, lang);
            }
            targets.Add((formKey, display));
        }

        return targets;
    }

    private record PatchingBatch(string Suffix, List<KeyValuePair<FormKey, ScreeningResult>> Selections);

    /// <summary>
    /// Creates virtual groups ("batches") of NPCs to be processed into separate plugin files.
    /// </summary>
    private List<PatchingBatch> CreatePatchingBatches(List<KeyValuePair<FormKey, ScreeningResult>> validSelections)
    {
        var batches = new List<PatchingBatch>();
        if (validSelections.Count == 0)
        {
            return batches;
        }

        IEnumerable<IGrouping<(string Gender, string Race), KeyValuePair<FormKey, ScreeningResult>>> groupedByCriteria = validSelections.GroupBy(kvp =>
        {
            INpcGetter npc = kvp.Value.WinningNpcOverride;

            string genderKey = _settings.SplitOutputByGender ? Auxilliary.GetGender(npc).ToString() : string.Empty;
            string raceKey = string.Empty;
            if (_settings.SplitOutputByRace)
            {
                ILinkCache<ISkyrimMod, ISkyrimModGetter> raceLinkCache = _environmentStateProvider.RequiredLinkCache;
                raceKey = npc.Race.TryResolve<IRaceGetter>(raceLinkCache, out IRaceGetter? raceRecord)
                    ? (raceRecord.EditorID ?? "UnknownRace")
                    : "UnknownRace";
            }

            raceKey = Regex.Replace(raceKey, @"[^a-zA-Z0-9]", "");

            return (Gender: genderKey, Race: raceKey);
        });

        int maxNpcsPerPlugin = _settings.SplitOutputMaxNpcs ?? int.MaxValue;

        foreach (IGrouping<(string Gender, string Race), KeyValuePair<FormKey, ScreeningResult>> group in groupedByCriteria)
        {
            var npcsInGroup = group.ToList();
            int totalInGroup = npcsInGroup.Count;
            int currentOffset = 0;
            int subBatchCounter = 1;

            while (currentOffset < totalInGroup)
            {
                var chunk = npcsInGroup.Skip(currentOffset).Take(maxNpcsPerPlugin).ToList();

                var nameParts = new List<string>();
                if (_settings.SplitOutputByGender && !string.IsNullOrEmpty(group.Key.Gender))
                {
                    nameParts.Add(group.Key.Gender);
                }

                if (_settings.SplitOutputByRace && !string.IsNullOrEmpty(group.Key.Race))
                {
                    nameParts.Add(group.Key.Race);
                }

                if (totalInGroup > maxNpcsPerPlugin)
                {
                    nameParts.Add(subBatchCounter.ToString(CultureInfo.InvariantCulture));
                }

                string batchSuffix = string.Join("_", nameParts.Where(s => !string.IsNullOrEmpty(s)));

                batches.Add(new PatchingBatch(batchSuffix, chunk));

                currentOffset += maxNpcsPerPlugin;
                subBatchCounter++;
            }
        }

        return batches;
    }
}
