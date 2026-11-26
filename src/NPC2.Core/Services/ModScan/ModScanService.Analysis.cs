using System.Collections.Concurrent;
using System.Diagnostics;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Plugins.Cache.Internals.Implementations;
using Mutagen.Bethesda.Plugins.Order;
using Mutagen.Bethesda.Skyrim;
using Mutagen.Bethesda.Strings;
using Noggog;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public sealed partial class ModScanService
{
    private async Task<HashSet<ModScanEntry>> AnalyzeModSettingsAsync(List<ModScanEntry> entries, IModScanReporter? reporter,
        (Dictionary<string, HashSet<string>> allFaceGenLooseFiles, Dictionary<string, HashSet<string>> allFaceGenBsaFiles) faceGenCache,
        List<string> warnings, CancellationToken cancellationToken)
    {
        int maxParallelism = Environment.ProcessorCount;
        var semaphore = new SemaphoreSlim(maxParallelism);

        var environmentEditorIdMap = _environmentStateProvider.LoadOrder.PriorityOrder.Npc().WinningOverrides()
            .Where(npc => !string.IsNullOrWhiteSpace(npc.EditorID))
            .GroupBy(npc => npc.EditorID!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key,
                g => g.Select(npc => npc.FormKey).ToHashSet(),
                StringComparer.OrdinalIgnoreCase);

        var allSkyPatcherGuests = new ConcurrentBag<(FormKey Target, FormKey Source, string ModDisplayName, string SourceNpcDisplayName)>();

        var analyzedDonorKeys = new ConcurrentDictionary<ModScanEntry, HashSet<FormKey>>();

        var pendingSnapshots = new Dictionary<ModScanEntry, ModStateSnapshot?>();
        var allVMs = entries.ToList();
        var vmsToAnalyze = new List<ModScanEntry>();

        int modSettingsToLogCount = entries.Count(x => x.IsNewlyCreated);
        int analyzedCount = 0;
        reporter?.UpdateStep($"Preparing to analyze data for {modSettingsToLogCount} Mods...");

        using (ContextualPerformanceTracer.Trace("AnalyzeModSettings.CacheValidation"))
        {
            foreach (ModScanEntry? entry in allVMs)
            {
                if (entry.IsNewlyCreated || entry.IsFaceGenOnlyEntry)
                {
                    entry.LastKnownState = null;
                    vmsToAnalyze.Add(entry);
                    continue;
                }

                ModStateSnapshot? currentSnapshot = GenerateSnapshot(entry);
                if (currentSnapshot != null && entry.LastKnownState != null && currentSnapshot.Equals(entry.LastKnownState))
                {
                    Debug.WriteLine($"Cache HIT for: {entry.DisplayName}");
                    entry.LastKnownState = currentSnapshot;
                }
                else
                {
                    Debug.WriteLine($"Cache MISS for: {entry.DisplayName}");
                    vmsToAnalyze.Add(entry);
                    entry.LastKnownState = null;
                    pendingSnapshots[entry] = currentSnapshot;
                }
            }
        }

        StartupLogger.Log($"Analyzing {vmsToAnalyze.Count} mods (cache misses), {allVMs.Count - vmsToAnalyze.Count} cache hits, parallelism: {maxParallelism}");

        var analysisFailures = new ConcurrentBag<(ModScanEntry Vm, string Error)>();

        var refreshTasks = vmsToAnalyze.Select(async entry =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                await Task.Run(async () =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    StartupLogger.Log($"Analyzing mod: {entry.DisplayName}");
                    var modFolderPathsForVm = entry.CorrespondingFolderPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    HashSet<ISkyrimModGetter> plugins = _pluginProvider.LoadPlugins(entry.CorrespondingModKeys, modFolderPathsForVm, out HashSet<string>? loadedPluginPathsForVm);
                    try
                    {
                        using (ContextualPerformanceTracer.Trace("RefreshNpcLists"))
                        {
                            RefreshNpcLists(entry, faceGenCache.allFaceGenLooseFiles, faceGenCache.allFaceGenBsaFiles,
                                plugins, _settings.LocalizationLanguage);
                        }

                        if (!entry.IsMugshotOnlyEntry)
                        {
                            if (entry.IsNewlyCreated)
                            {
                                using (ContextualPerformanceTracer.Trace("FindPluginsWithOverrides"))
                                {
                                    await FindPluginsWithOverrides(entry);
                                }
                            }

                            var modEditorIdMap = plugins.SelectMany(x => x.Npcs)
                                .Where(npc => !string.IsNullOrWhiteSpace(npc.EditorID))
                                .GroupBy(npc => npc.EditorID!, StringComparer.OrdinalIgnoreCase)
                                .ToDictionary(g => g.Key,
                                    g => g.Select(npc => npc.FormKey).ToHashSet(),
                                    StringComparer.OrdinalIgnoreCase);

                            List<(FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName)> guests = await GetReplacerImportsAsync(entry, environmentEditorIdMap, modEditorIdMap);
                            foreach ((FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName) guest in guests)
                            {
                                allSkyPatcherGuests.Add(guest);
                            }

                            analyzedDonorKeys[entry] = plugins.SelectMany(x => x.Npcs)
                                .Select(n => n.FormKey)
                                .Concat(entry.NpcFormKeysToDisplayName.Keys)
                                .ToHashSet();

                            // SkyPatcher templates don't override foundation NPCs, so without these targets FindAndAddMissingMasters re-attaches the foundation folder during cleanup.
                            entry.ReplacerTargetModKeys =
                                await GetReplacerTargetModKeysAsync(entry, environmentEditorIdMap, modEditorIdMap);
                        }

                        using (ContextualPerformanceTracer.Trace("ScanForBaseGameAssetPaths"))
                        {
                            await ScanForBaseGameAssetPathsAsync(entry);
                        }

                        using (ContextualPerformanceTracer.Trace("ScanForWigs"))
                        {
                            ScanForWigs(entry, plugins);
                        }
                    }
                    finally
                    {
                        _pluginProvider.UnloadPlugins(loadedPluginPathsForVm);
                        int currentAnalyzed = Interlocked.Increment(ref analyzedCount);
                        double progress = modSettingsToLogCount > 0
                            ? (double)currentAnalyzed / modSettingsToLogCount * 100.0
                            : 0;
                        reporter?.UpdateProgress(progress, $"Analyzed: {entry.DisplayName}");
                    }
                }, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // One failed mod must not abort population: an escaped fault would skip the finalize step and leave the Mods tab stuck on loading.
                // A persisted snapshot would make the next launch treat this mod's empty or partial NPC lists as a cache hit.
                entry.LastKnownState = null;
                StartupLogger.Log($"  [{entry.DisplayName}] ANALYSIS FAILED: {ExceptionLogger.GetExceptionStack(ex)}", "ERROR");
                analysisFailures.Add((entry,
                    $"Mod '{entry.DisplayName}' failed analysis and may be missing from the Mods menu or missing NPCs:\n{ExceptionLogger.GetExceptionStack(ex)}"));
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(refreshTasks);
        StartupLogger.Log(analysisFailures.IsEmpty
            ? "All mod analysis tasks complete"
            : $"Mod analysis complete with {analysisFailures.Count} failed mod(s)", analysisFailures.IsEmpty ? "INFO" : "ERROR");
        warnings.AddRange(analysisFailures.Select(f => f.Error));

        if (!allSkyPatcherGuests.IsEmpty)
        {
            await ResolveAndApplySkyPatcherGuests(allSkyPatcherGuests.ToList());
        }

        var analysisFailedVms = analysisFailures.Select(f => f.Vm).ToHashSet();
        foreach ((ModScanEntry entry, ModStateSnapshot? snapshot) in pendingSnapshots)
        {
            if (!analysisFailedVms.Contains(entry))
            {
                entry.LastKnownState = snapshot;
            }
        }

        var freshDonorsByMod = allSkyPatcherGuests
            .GroupBy(g => g.ModDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Source).ToHashSet(),
                StringComparer.OrdinalIgnoreCase);
        var freshPairsByMod = allSkyPatcherGuests
            .GroupBy(g => g.ModDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => (x.Target, x.Source)).ToHashSet(),
                StringComparer.OrdinalIgnoreCase);
        foreach ((ModScanEntry? entry, HashSet<FormKey>? liveDonorKeys) in analyzedDonorKeys)
        {
            // A failed mod's empty NPC list means "not analyzed", not "donors deleted".
            if (analysisFailedVms.Contains(entry))
            {
                continue;
            }

            HashSet<FormKey> freshDonorKeys = freshDonorsByMod.TryGetValue(entry.DisplayName, out HashSet<FormKey>? fresh)
                ? fresh
                : new HashSet<FormKey>();
            HashSet<(FormKey, FormKey)> freshImportPairs = freshPairsByMod.TryGetValue(entry.DisplayName, out HashSet<(FormKey Target, FormKey Source)>? pairs)
                ? pairs
                : new HashSet<(FormKey, FormKey)>();
            // No provably-live donors means absence of evidence (e.g. an invalid environment); sweeping would act on it.
            if (liveDonorKeys.Count == 0 && freshDonorKeys.Count == 0)
            {
                continue;
            }

            _guests.PruneStaleGuestAppearances(entry.DisplayName, liveDonorKeys, freshDonorKeys,
                freshImportPairs, _guestPrunes);
        }

        return analysisFailedVms;
    }


    private void PruneEmptyNewlyCreatedAppearanceMods(List<ModScanEntry> entries, IModScanReporter? reporter,
        HashSet<ModScanEntry> analysisFailedVms)
    {
        // Saved mods stay even when empty (load-order drift is transient); a failed analysis means "not analyzed", and caching its folders would hide them on every launch.
        var emptyVms = entries
            .Where(entry => entry.IsNewlyCreated
                         && !analysisFailedVms.Contains(entry)
                         && !entry.IsFaceGenOnlyEntry
                         && !entry.IsMugshotOnlyEntry
                         && entry.CorrespondingModKeys.Count != 0
                         && entry.NpcFormKeysToDisplayName.Count == 0)
            .ToList();

        if (emptyVms.Count == 0)
        {
            return;
        }

        foreach (ModScanEntry? entry in emptyVms)
        {
            bool hasUnresolvedMasters = entry.UnresolvedMastersAtScan.Count != 0;

            string failureReason = hasUnresolvedMasters
                ? $"Could not be analyzed because the following masters were not found in any mod folder: {string.Join(", ", entry.UnresolvedMastersAtScan)}. Install the missing masters as separate mod folders and click the refresh button next to this entry to re-scan."
                : "All NPCs were rejected during analysis (e.g. no FaceGen, or template chain terminates in a Leveled NPC). See Rejected NPCs/<mod>.txt for per-NPC reasons.";

            Debug.WriteLine(
                $"Discarded appearance mod '{entry.DisplayName}' [{string.Join(", ", entry.CorrespondingModKeys)}] -- "
                + (hasUnresolvedMasters
                    ? $"missing masters: {string.Join(", ", entry.UnresolvedMastersAtScan)}"
                    : "all NPCs rejected during analysis"));

            if (hasUnresolvedMasters)
            {
                reporter?.ReportWarning(new SkippedMissingMasterWarning(
                    RequestingMod: entry.DisplayName,
                    UnresolvedMasters: entry.UnresolvedMastersAtScan.ToList()));
            }

            foreach (string path in entry.CorrespondingFolderPaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                _settings.CachedNonAppearanceMods.TryAdd(path, failureReason);
                if (hasUnresolvedMasters)
                {
                    _settings.CachedMissingMasterMods[path] = entry.UnresolvedMastersAtScan.ToList();
                }
            }

            entries.Remove(entry);
            // Shares registered moments ago by the SkyPatcher import would otherwise orphan as dead placeholder tiles.
            _guests.PruneStaleGuestAppearances(entry.DisplayName,
                new HashSet<FormKey>(), new HashSet<FormKey>(), null, _guestPrunes);
        }
    }

    public void RefreshNpcLists(ModScanEntry entry, Dictionary<string, HashSet<string>> allFaceGenLooseFiles,
        Dictionary<string, HashSet<string>> allFaceGenBsaFiles,
        HashSet<ISkyrimModGetter> plugins,
        Language? language)
    {
        string dbgTag = $"[RefreshNpcLists:{entry.DisplayName}]";
        Debug.WriteLine($"{dbgTag} Entering. plugins={plugins.Count}, entry.IsFaceGenOnlyEntry={entry.IsFaceGenOnlyEntry}, entry.IsMugshotOnlyEntry={entry.IsMugshotOnlyEntry}, entry.IsAutoGenerated={entry.IsAutoGenerated}, entry.HasModPathsAssigned={entry.HasModPathsAssigned}, ResourceOnly=[{string.Join(", ", entry.ResourceOnlyModKeys.Select(k => k.FileName))}]");

        entry.NpcNames.Clear();
        entry.NpcEditorIDs.Clear();
        entry.NpcFormKeys.Clear();
        entry.NpcFormKeysToDisplayName.Clear();
        entry.AvailablePluginsForNpcs.Clear();

        List<string> rejectionMessages = new();

        if (entry.CorrespondingModKeys.Count != 0 && (entry.HasModPathsAssigned || entry.IsAutoGenerated) && !entry.IsFaceGenOnlyEntry)
        {
            Dictionary<ModKey, Dictionary<FormKey, IRaceGetter>> raceGetterCache = new();

            HashSet<FormKey> recordBackedNpcKeys = new();

            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.MainLoop"))
            {
                try
                {
                    StartupLogger.Log($"  [{entry.DisplayName}] Caching plugin races");
                    using (ContextualPerformanceTracer.Trace("RefreshNpcLists.CachePluginRaces"))
                    {
                        var loadOrderPlugins =
                            _environmentStateProvider.LoadOrderModKeys
                                .ToHashSet();
                        foreach (ISkyrimModGetter plugin in plugins)
                        {
                            foreach (IRaceGetter race in plugin.Races)
                            {
                                if (!loadOrderPlugins.Contains(race.FormKey.ModKey))
                                {
                                    raceGetterCache.TryAdd(plugin.ModKey, new Dictionary<FormKey, IRaceGetter>());
                                    raceGetterCache[plugin.ModKey].TryAdd(race.FormKey, race);
                                }
                            }
                        }
                    }

                    // A traits-templated NPC takes its race from its chain terminus, so the race gate follows template links through this mod's own plugins first (it may re-point a template), then the load order.
                    // Resource-only plugins are excluded to match RecordHandler.ResolveNpcPreferringMod, which the patcher and validator hop chains with.
                    var templateNpcLookup = new Lazy<Dictionary<FormKey, INpcGetter>>(() =>
                    {
                        var lookup = new Dictionary<FormKey, INpcGetter>();
                        foreach (ModKey modKey in entry.CorrespondingModKeys)
                        {
                            if (entry.ResourceOnlyModKeys.Contains(modKey))
                            {
                                continue;
                            }

                            ISkyrimModGetter? sourcePlugin = plugins.FirstOrDefault(p => p.ModKey == modKey);
                            if (sourcePlugin == null)
                            {
                                continue;
                            }

                            foreach (INpcGetter npc in sourcePlugin.Npcs)
                            {
                                lookup[npc.FormKey] = npc; // last wins: a later ModKey overrides an earlier one
                            }
                        }

                        return lookup;
                    });

                    IRaceGetter? raceResolver(FormKey formKey)
                    {
                        foreach (Dictionary<FormKey, IRaceGetter> perPlugin in raceGetterCache.Values)
                        {
                            if (perPlugin.TryGetValue(formKey, out IRaceGetter? race))
                            {
                                return race;
                            }
                        }

                        return null;
                    }

                    var templateChainScope = new Auxilliary.TemplateChainScope(plugins);

                    INpcGetter? templateResolver(FormKey formKey)
                    {
                        if (templateNpcLookup.Value.TryGetValue(formKey, out INpcGetter? own))
                        {
                            return own;
                        }

                        return _environmentStateProvider.RequiredLinkCache.TryResolve<INpcGetter>(formKey, out INpcGetter? getter)
                            ? getter
                            : null;
                    }

                    foreach (ISkyrimModGetter plugin in plugins)
                    {
                        if (entry.ResourceOnlyModKeys.Contains(plugin.ModKey))
                        {
                            foreach (INpcGetter npcGetter in plugin.Npcs)
                            {
                                recordBackedNpcKeys.Add(npcGetter.FormKey);
                            }

                            Debug.WriteLine($"{dbgTag} SKIP plugin {plugin.ModKey.FileName} (resource-only); {plugin.Npcs.Count} NPC(s) ignored.");
                            continue;
                        }

                        StartupLogger.Log($"  [{entry.DisplayName}] Processing plugin: {plugin.ModKey.FileName} ({plugin.Npcs.Count} NPCs)");
                        int acceptedFromPlugin = 0;
                        int rejectedFromPlugin = 0;
                        foreach (INpcGetter npcGetter in plugin.Npcs)
                        {
                            recordBackedNpcKeys.Add(npcGetter.FormKey);

                            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.RaceChecks"))
                            {
                                IRaceGetter? sourcePluginRace = null;
                                if (raceGetterCache.TryGetValue(plugin.ModKey, out Dictionary<FormKey, IRaceGetter>? samePluginEntry) &&
                                    samePluginEntry.TryGetValue(npcGetter.Race.FormKey, out IRaceGetter? cachedRace))
                                {
                                    sourcePluginRace = cachedRace;
                                }
                                else
                                {
                                    foreach (Dictionary<FormKey, IRaceGetter> perPlugin in raceGetterCache.Values)
                                    {
                                        if (perPlugin.TryGetValue(npcGetter.Race.FormKey, out IRaceGetter? cachedRace2))
                                        {
                                            sourcePluginRace = cachedRace2;
                                        }
                                    }
                                }

                                if (!_aux.IsValidAppearanceRace(npcGetter.Race.FormKey, npcGetter,
                                        language,
                                        out string rejectionMessage,
                                        out _,
                                        sourcePluginRace:
                                        sourcePluginRace,
                                        resolveNpc:
                                        templateResolver,
                                        resolveRace:
                                        raceResolver))
                                {
                                    string message =
                                        $"Discarded {Auxilliary.GetLogString(npcGetter, language)} from {entry.DisplayName} because {rejectionMessage}.";
                                    rejectionMessages.Add(message);
                                    rejectedFromPlugin++;
                                    continue;
                                }
                            }

                            FormKey currentNpcKey = npcGetter.FormKey;
                            bool hasFaceGen = false;
                            bool isValidTemplatedNpc = Auxilliary.IsValidTemplatedNpc(npcGetter);

                            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.FaceGenCheck"))
                            {
                                allFaceGenBsaFiles.TryGetValue(entry.DisplayName, out HashSet<string>? currentBsaCache);
                                hasFaceGen = FaceGenExists(entry.CorrespondingFolderPaths, currentNpcKey, allFaceGenLooseFiles,
                                    currentBsaCache ?? new HashSet<string>());

                                if (!hasFaceGen &&
                                    !isValidTemplatedNpc)
                                {
                                    string message =
                                        $"Discarded {Auxilliary.GetLogString(npcGetter, language, true)} from {entry.DisplayName} because it has no FaceGen and does not use a template.";
                                    rejectionMessages.Add(message);
                                    rejectedFromPlugin++;
                                    continue;
                                }
                            }

                            if (isValidTemplatedNpc &&
                                _aux.TemplateChainTerminatesInLeveledNpc(npcGetter, templateChainScope))
                            {
                                string message =
                                    $"Discarded {Auxilliary.GetLogString(npcGetter, language, true)} from {entry.DisplayName} because its template chain terminates in a Leveled NPC.";
                                rejectionMessages.Add(message);
                                rejectedFromPlugin++;
                                continue;
                            }

                            if (!entry.AvailablePluginsForNpcs.TryGetValue(currentNpcKey, out List<ModKey>? sourceList))
                            {
                                sourceList = new List<ModKey>();
                                entry.AvailablePluginsForNpcs[currentNpcKey] = sourceList;
                            }

                            if (!sourceList.Contains(plugin.ModKey))
                            {
                                sourceList.Add(plugin.ModKey);
                            }
                            acceptedFromPlugin++;

                            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.TemplateCheck"))
                            {
                                if (isValidTemplatedNpc)
                                {
                                    string templateStr = npcGetter.Template.FormKey.ToString();
                                    string issueMessage =
                                        $"his NPC from {plugin.ModKey.FileName} has the Traits flag so it inherits appearance from {templateStr}. Regardless of which mod you select here, if you see the Template icon, it'll use the appearance of the template.";
                                    if (hasFaceGen)
                                    {
                                        issueMessage = "Despite having FaceGen files, t" + issueMessage;
                                    }
                                    else
                                    {
                                        issueMessage = "T" + issueMessage;
                                    }

                                    entry.NpcFormKeysToNotifications[currentNpcKey] = (
                                        IssueType: NpcIssueType.Template,
                                        IssueMessage: issueMessage,
                                        ReferencedFormKey: npcGetter.Template.FormKey);
                                }
                            }

                            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.Finalization"))
                            {
                                if (entry.NpcFormKeys.Add(currentNpcKey))
                                {
                                    INpcGetter npc = npcGetter;
                                    string displayName = string.Empty;

                                    if (language != null &&
                                        _environmentStateProvider.RequiredLinkCache.TryResolve<INpcGetter>(npcGetter,
                                            out INpcGetter? mainGetter)
                                        && Auxilliary.TryGetName(npc, language, _settings.FixGarbledText, out string localizedName))
                                    {
                                        entry.NpcNames.Add(localizedName);
                                        displayName = localizedName;
                                    }

                                    else if (Auxilliary.TryGetName(npc, language, _settings.FixGarbledText, out string name))
                                    {
                                        entry.NpcNames.Add(name);
                                        displayName = name;
                                    }

                                    if (!string.IsNullOrEmpty(npc.EditorID))
                                    {
                                        entry.NpcEditorIDs.Add(npc.EditorID);
                                        if (string.IsNullOrEmpty(displayName))
                                        {
                                            displayName = npc.EditorID;
                                        }
                                    }

                                    if (string.IsNullOrEmpty(displayName))
                                    {
                                        displayName = npc.FormKey.ToString();
                                    }

                                    entry.NpcFormKeysToDisplayName.Add(currentNpcKey, displayName);
                                }
                            }
                        }
                        Debug.WriteLine($"{dbgTag} Plugin {plugin.ModKey.FileName}: total={plugin.Npcs.Count}, accepted={acceptedFromPlugin}, rejected={rejectedFromPlugin}");
                    }
                }
                catch (Exception ex)
                {
                    string message =
                        $"Error loading NPC data for ModSetting '{entry.DisplayName}': \n{ExceptionLogger.GetExceptionStack(ex)}";
                    Debug.WriteLine(message);
                    rejectionMessages.Add(message);
                }
            }

            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.FaceGenOnlyLeftovers"))
            {
                entry.FaceGenOnlyNpcFormKeys.Clear();

                if (!entry.IsAutoGenerated)
                {
                    FaceGenScanResult faceGenScan =
                        FaceGenScanner.CreateFaceGenScanResultFromCache(entry.CorrespondingFolderPaths,
                            entry.DisplayName, allFaceGenLooseFiles, allFaceGenBsaFiles);
                    foreach ((string? pluginName, HashSet<string>? npcIds) in faceGenScan.FaceGenFiles)
                    {
                        foreach (string? id in npcIds.Where(x => x.Length == 8))
                        {
                            if (FormKey.TryFactory($"{id.Substring(2, 6)}:{pluginName}", out FormKey faceGenKey) &&
                                !recordBackedNpcKeys.Contains(faceGenKey))
                            {
                                entry.FaceGenOnlyNpcFormKeys.Add(faceGenKey);
                            }
                        }
                    }
                }

                var staleFaceGenNotifications = entry.NpcFormKeysToNotifications
                    .Where(x => x.Value.IssueType == NpcIssueType.FaceGenOnly &&
                                !entry.FaceGenOnlyNpcFormKeys.Contains(x.Key))
                    .Select(x => x.Key)
                    .ToList();
                foreach (FormKey staleKey in staleFaceGenNotifications)
                {
                    entry.NpcFormKeysToNotifications.Remove(staleKey);
                }

                foreach (FormKey currentNpcKey in entry.FaceGenOnlyNpcFormKeys)
                {
                    if (entry.NpcFormKeys.Contains(currentNpcKey))
                    {
                        continue;
                    }

                    entry.NpcFormKeys.Add(currentNpcKey);

                    string displayName = string.Empty;
                    IEnumerable<IModContext<ISkyrimMod, ISkyrimModGetter, INpc, INpcGetter>> contexts =
                        _environmentStateProvider.RequiredLinkCache.ResolveAllContexts<INpc, INpcGetter>(currentNpcKey);
                    IModContext<ISkyrimMod, ISkyrimModGetter, INpc, INpcGetter>? sourceContext = contexts.LastOrDefault();
                    if (sourceContext is not null)
                    {
                        INpcGetter npc = sourceContext.Record;
                        if (Auxilliary.TryGetName(npc, language, _settings.FixGarbledText,
                                out string name))
                        {
                            entry.NpcNames.Add(name);
                            displayName = name;
                        }

                        if (!string.IsNullOrEmpty(npc.EditorID))
                        {
                            entry.NpcEditorIDs.Add(npc.EditorID);
                            if (string.IsNullOrEmpty(displayName))
                            {
                                displayName = npc.EditorID;
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(displayName))
                    {
                        displayName = currentNpcKey.ToString();
                    }

                    entry.NpcFormKeysToDisplayName[currentNpcKey] = displayName;

                    entry.NpcFormKeysToNotifications[currentNpcKey] = (
                        IssueType: NpcIssueType.FaceGenOnly,
                        IssueMessage:
                        $"{entry.DisplayName} provides FaceGen files for this NPC but no plugin record, even though other NPCs in this mod do have plugin records. " +
                        "Make sure the mod author didn't forget to include a record for this NPC. " +
                        $"If you select this appearance, the NPC record is inherited from {currentNpcKey.ModKey.FileName} (the NPC's original plugin) " +
                        "and only this mod's face mesh/textures are applied. " +
                        "If this mod's FaceGen was built against different head parts than that record, the face may mismatch in game.",
                        ReferencedFormKey: null);
                }

                if (entry.FaceGenOnlyNpcFormKeys.Count != 0)
                {
                    Debug.WriteLine(
                        $"{dbgTag} Added {entry.FaceGenOnlyNpcFormKeys.Count} FaceGen-only NPC(s) without plugin records.");
                }
            }
        }

        else if (entry.IsFaceGenOnlyEntry)
        {
            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.FaceGenOnly"))
            {
                foreach (FormKey currentNpcKey in entry.FaceGenOnlyNpcFormKeys)
                {
                    entry.NpcFormKeys.Add(currentNpcKey);
                    IEnumerable<IModContext<ISkyrimMod, ISkyrimModGetter, INpc, INpcGetter>> contexts =
                        _environmentStateProvider.RequiredLinkCache.ResolveAllContexts<INpc, INpcGetter>(currentNpcKey);
                    IModContext<ISkyrimMod, ISkyrimModGetter, INpc, INpcGetter>? sourceContext = contexts.LastOrDefault();
                    if (sourceContext is not null)
                    {
                        INpcGetter npc = sourceContext.Record;
                        string displayName = string.Empty;
                        if (Auxilliary.TryGetName(npc, language, _settings.FixGarbledText, out string name))
                        {
                            entry.NpcNames.Add(name);
                            displayName = name;
                        }

                        if (!string.IsNullOrEmpty(npc.EditorID))
                        {
                            entry.NpcEditorIDs.Add(npc.EditorID);
                            if (string.IsNullOrEmpty(displayName))
                            {
                                displayName = npc.EditorID;
                            }
                        }

                        if (string.IsNullOrEmpty(displayName))
                        {
                            displayName = npc.FormKey.ToString();
                        }

                        entry.NpcFormKeysToDisplayName.Add(currentNpcKey, displayName);
                    }
                    else
                    {
                        entry.NpcFormKeysToDisplayName.Add(currentNpcKey, currentNpcKey.ToString());
                    }
                }
            }
        }

        else if (entry.IsMugshotOnlyEntry)
        {
            using (ContextualPerformanceTracer.Trace("RefreshNpcLists.MugshotOnly"))
            {
                foreach (string folder in entry.MugShotFolderPaths)
                {
                    if (!Directory.Exists(folder))
                    {
                        continue;
                    }

                    try
                    {
                        IEnumerable<string> imageFiles = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                            .Where(f => MugshotNameRegex.IsMatch(Path.GetFileName(f)));

                        foreach (string? file in imageFiles)
                        {
                            if (TryParseMugshotFormKey(file, out FormKey npcFormKey))
                            {
                                if (entry.NpcFormKeys.Add(npcFormKey))
                                {
                                    string displayName = string.Empty;

                                    if (_environmentStateProvider.RequiredLinkCache.TryResolve<INpcGetter>(npcFormKey,
                                            out INpcGetter? existingNpc))
                                    {
                                        if (Auxilliary.TryGetName(existingNpc, language, _settings.FixGarbledText, out string name))
                                        {
                                            entry.NpcNames.Add(name);
                                            displayName = name;
                                        }

                                        if (!string.IsNullOrEmpty(existingNpc.EditorID))
                                        {
                                            entry.NpcEditorIDs.Add(existingNpc.EditorID);
                                            if (string.IsNullOrEmpty(displayName))
                                            {
                                                displayName = existingNpc.EditorID;
                                            }
                                        }
                                    }

                                    if (string.IsNullOrEmpty(displayName))
                                    {
                                        displayName = npcFormKey.ToString();
                                    }

                                    entry.NpcFormKeysToDisplayName.Add(npcFormKey, displayName);

                                    entry.NpcEditorIDs.Add(npcFormKey.IDString());
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Error scanning mugshot-only folder {folder}: {ex.Message}");
                    }
                }

            }
        }

        using (ContextualPerformanceTracer.Trace("RefreshNpcLists.PostProcessing"))
        {
            entry.AmbiguousNpcFormKeys.Clear();

            foreach (KeyValuePair<FormKey, List<ModKey>> kvp in entry.AvailablePluginsForNpcs)
            {
                FormKey npcKey = kvp.Key;
                List<ModKey> sources = kvp.Value;

                if (sources.Count == 1)
                {
                    entry.NpcPluginDisambiguation.Remove(npcKey);
                }
                else if (sources.Count > 1)
                {
                    entry.AmbiguousNpcFormKeys.Add(npcKey);

                    ModKey resolvedSource;
                    if (entry.NpcPluginDisambiguation.TryGetValue(npcKey, out ModKey preferredKey) &&
                        sources.Contains(preferredKey))
                    {
                        resolvedSource = preferredKey;
                    }
                    else
                    {
                        ILoadOrderGetter<IModListingGetter<ISkyrimModGetter>>? loadOrder = _environmentStateProvider?.LoadOrder;
                        if (loadOrder == null || loadOrder.ListedOrder == null)
                        {
                            Debug.WriteLine(
                                $"CRITICAL ERROR for ModSetting '{entry.DisplayName}': Load order not available from EnvironmentStateProvider. Cannot resolve default source for NPC {npcKey}. This NPC will be skipped.");
                            continue;
                        }

                        var loadOrderList = loadOrder.ListedOrder.Select(x => x.ModKey).ToList();
                        ModKey? winner = null;

                        if (sources.All(s => !s.IsNull && loadOrderList.Contains(s)))
                        {
                            winner = sources
                                .OrderByDescending(s => loadOrderList.IndexOf(s))
                                .FirstOrDefault();
                        }

                        var candidates = new List<(ModKey plugin, int masterCount)>();
                        if (winner == null || winner.Value.IsNull)
                        {
                            foreach (ModKey source in sources)
                            {
                                if (source.IsNull)
                                {
                                    continue;
                                }

                                HashSet<ModKey> masters = _pluginProvider.GetMasterPlugins(source, entry.CorrespondingFolderPaths);
                                bool allMastersValid = masters.All(m =>
                                    loadOrderList.Contains(m) || entry.CorrespondingModKeys.Contains(m));

                                if (allMastersValid)
                                {
                                    candidates.Add((source, masters.Count));
                                }
                            }

                            if (candidates.Count != 0)
                            {
                                int maxDepth = candidates.Max(c => c.masterCount);
                                var topCandidates = candidates.Where(c => c.masterCount == maxDepth).ToList();
                                if (topCandidates.Count == 1)
                                {
                                    winner = topCandidates.First().plugin;
                                }
                            }
                        }

                        if (winner == null || winner.Value.IsNull)
                        {
                            if (candidates.Count != 0)
                            {
                                winner = candidates
                                    .Select(c => c.plugin)
                                    .OrderBy(s => s.FileName.String, StringComparer.OrdinalIgnoreCase)
                                    .FirstOrDefault();
                            }
                            else
                            {
                                winner = sources
                                    .Where(s => !s.IsNull)
                                    .OrderBy(s => s.FileName.String, StringComparer.OrdinalIgnoreCase)
                                    .FirstOrDefault();
                            }
                        }

                        if (winner != null && !winner.Value.IsNull)
                        {
                            resolvedSource = winner.Value;
                            entry.NpcPluginDisambiguation[npcKey] = resolvedSource;
                        }
                        else
                        {
                            string message =
                                $"ERROR for ModSetting '{entry.DisplayName}': NPC {npcKey} found in multiple associated plugins: {string.Join(", ", sources.Select(k => k.FileName))}, but no valid default source could be determined. This NPC will be skipped for this Mod Setting.";
                            Debug.WriteLine(message);
                            rejectionMessages.Add(message);
                            continue;
                        }
                    }
                }
            }
        }

        var keysInDisambiguation =
            entry.NpcPluginDisambiguation.Keys.ToList();
        foreach (FormKey npcKeyInDisambiguation in keysInDisambiguation)
        {
            if (!entry.AvailablePluginsForNpcs.TryGetValue(npcKeyInDisambiguation, out List<ModKey>? currentSources) ||
                currentSources.Count <= 1)
            {
                entry.NpcPluginDisambiguation.Remove(npcKeyInDisambiguation);
            }
        }

        Debug.WriteLine($"{dbgTag} Done. entry.NpcFormKeys={entry.NpcFormKeys.Count}, entry.AvailablePluginsForNpcs={entry.AvailablePluginsForNpcs.Count}, entry.AmbiguousNpcFormKeys={entry.AmbiguousNpcFormKeys.Count}, rejectionMessages={rejectionMessages.Count}");

        AnalysisLogCleaner.WriteOrClearRejectionLog(entry.DisplayName, rejectionMessages);

    }

    public static bool FaceGenExists(IEnumerable<string> folderPaths, FormKey formKey, Dictionary<string, HashSet<string>> looseFileCache,
        HashSet<string> bsaFileCache)
    {
        (string MeshPath, string TexturePath) faceGenRelPaths = Auxilliary.GetFaceGenSubPathStrings(formKey);

        string faceGenMeshRelPath =
            Path.Combine("Meshes", faceGenRelPaths.MeshPath).Replace('\\', '/').ToLowerInvariant();
        string faceGenTexRelPath =
            Path.Combine("Textures", faceGenRelPaths.TexturePath).Replace('\\', '/').ToLowerInvariant();

        foreach (string modFolderPath in folderPaths)
        {
            if (looseFileCache.TryGetValue(modFolderPath, out HashSet<string>? looseFilesInThisMod))
            {
                if (looseFilesInThisMod.Any(f => f.Equals(faceGenMeshRelPath, StringComparison.OrdinalIgnoreCase)) ||
                    looseFilesInThisMod.Any(f => f.Equals(faceGenTexRelPath, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        if (bsaFileCache.Contains(faceGenMeshRelPath) || bsaFileCache.Contains(faceGenTexRelPath))
        {
            return true;
        }

        return false;
    }

    public void ScanForWigs(ModScanEntry entry, IReadOnlyCollection<ISkyrimModGetter> plugins)
    {
        WigDetector.WigScanResult scan = WigDetector.Scan(plugins,
            formKey =>
                _environmentStateProvider.LinkCache != null &&
                _environmentStateProvider.RequiredLinkCache.TryResolve<IArmorAddonGetter>(formKey, out IArmorAddonGetter? arma)
                    ? arma
                    : null,
            formKey =>
                _environmentStateProvider.LinkCache != null &&
                _environmentStateProvider.RequiredLinkCache.TryResolve<IArmorGetter>(formKey, out IArmorGetter? armor)
                    ? armor
                    : null,
            formKey =>
                _environmentStateProvider.LinkCache != null &&
                _environmentStateProvider.RequiredLinkCache.TryResolve<IRaceGetter>(formKey, out IRaceGetter? race)
                    ? race
                    : null,
            formKey =>
                _environmentStateProvider.LinkCache != null &&
                _environmentStateProvider.RequiredLinkCache.TryResolve<IOutfitGetter>(formKey, out IOutfitGetter? outfit)
                    ? outfit
                    : null);
        entry.Setting.DetectedWigArmors = scan.Wigs;
        entry.Setting.DetectedWigArmatures = scan.WigArmatures;
        entry.Setting.DetectedAntlerArmors = scan.AntlerArmors;
        entry.Setting.DetectedAntlerArmatures = scan.AntlerArmatures;
        entry.Setting.DetectedAntlerHeadParts = scan.AntlerHeadParts;
        entry.Setting.NpcWigSources = scan.NpcWigSources;
    }


    public void CheckMergeInSuitability(ModScanEntry entry, IModScanReporter? reporter)
    {
        StartupLogger.Log($"  [{entry.DisplayName}] Checking merge-in suitability");

        // FaceGen-only entries have no plugins to classify, and the provenance classifier was only validated on plugin-bearing mods.
        if (entry.IsFaceGenOnlyEntry)
        {
            return;
        }

        var totals = new MergeInClassifier.Counts();
        bool isBaseGame = false;
        var internalKeys = entry.CorrespondingModKeys.ToHashSet();

        foreach (ModKey modKey in entry.CorrespondingModKeys)
        {
            if (_environmentStateProvider.BaseGamePlugins.Contains(modKey) ||
                _environmentStateProvider.CreationClubPlugins.Contains(modKey))
            {
                isBaseGame = true;
                break;
            }

            if (!_pluginProvider.TryGetPlugin(modKey, entry.CorrespondingFolderPaths.ToHashSet(),
                    out ISkyrimModGetter? plugin) || plugin == null)
            {
                continue;
            }

            if (entry.ResourceOnlyModKeys.Contains(plugin.ModKey))
            {
                continue;
            }

            try
            {
                totals += MergeInClassifier.CountPlugin(plugin, internalKeys);
            }
            catch (Exception ex)
            {
                string logDirectory = Path.Combine(AppContext.BaseDirectory, AnalysisLogCleaner.LoadingErrorsFolderName);
                Directory.CreateDirectory(logDirectory);
                string safeDisplayName = Auxilliary.MakeStringPathSafe(entry.DisplayName);
                string logFilePath = Path.Combine(logDirectory, $"{safeDisplayName}.txt");

                reporter?.ReportWarning(new GenericWarning(
                    $"An error occurred during mod scanning for {plugin.ModKey.FileName} in {entry.DisplayName}. See {logDirectory} for details."));

                string errorMessage =
                    $"An error occurred during mod scanning for {plugin.ModKey.FileName}: {Environment.NewLine}{ExceptionLogger.GetExceptionStack(ex)}";

                if (File.Exists(logFilePath))
                {
                    File.AppendAllText(logFilePath,
                        Environment.NewLine + Environment.NewLine + "---" + Environment.NewLine + Environment.NewLine +
                        errorMessage);
                }
                else
                {
                    File.WriteAllText(logFilePath, errorMessage);
                }
            }
        }

        int skyPatcherTargets = MergeInClassifier.CountSkyPatcherVisualTargets(entry.CorrespondingFolderPaths);

        MergeInClassifier.Verdict verdict = isBaseGame
            ? MergeInClassifier.Verdict.BaseMod
            : MergeInClassifier.Classify(totals, skyPatcherTargets);

        StartupLogger.Log(
            $"  [{entry.DisplayName}] Merge-in classifier: {verdict} (npcOverrides={totals.OverrideNpcs}, newNpcs={totals.NewNpcs}, " +
            $"skyPatcherTargets={skyPatcherTargets}, supportRecords={totals.SupportRecords}, hardRecords={totals.HardRecords}, isBaseGame={isBaseGame})");

        if (verdict == MergeInClassifier.Verdict.BaseMod)
        {
            entry.HasAlteredMergeLogic = true;
            entry.MergeInDependencyRecords = false;
            entry.MergeInToolTip =
                $"N.P.C. has determined that {entry.DisplayName} doesn't look like an NPC appearance replacer " +
                Environment.NewLine +
                $"(NPC overrides: {totals.OverrideNpcs}, own/new NPCs: {totals.NewNpcs}, SkyPatcher visual targets: {skyPatcherTargets}, " +
                Environment.NewLine +
                $"appearance-support records: {totals.SupportRecords}, other records: {totals.HardRecords}), " +
                "suggesting it defines its own content rather than replacing existing NPC appearances." +
                Environment.NewLine +
                "Merge-in has been disabled by default. You can re-enable it, but be warned that " +
                "merging in large plugins with a lot of non-appearance records can freeze the patcher" +
                Environment.NewLine +
                "and is completely unnecessary if the plugin is staying in your load order and you're just making sure its NPC appearances are winning conflicts." +
                Environment.NewLine +
                Environment.NewLine + ModSetting.DefaultMergeInTooltip;
        }
    }

    public async Task<bool> CheckForInjectedRecords(ModScanEntry entry, IModScanReporter? reporter, Language? language)
    {
        StartupLogger.Log($"  [{entry.DisplayName}] Checking for injected records");
        foreach (ModKey modKey in entry.CorrespondingModKeys)
        {
            if (_environmentStateProvider.BaseGamePlugins.Contains(modKey) ||
                _environmentStateProvider.CreationClubPlugins.Contains(modKey))
            {
                continue;
            }

            if (!_pluginProvider.TryGetPlugin(modKey, entry.CorrespondingFolderPaths.ToHashSet(),
                    out ISkyrimModGetter? plugin) || plugin == null)
            {
                continue;
            }

            try
            {
                var potentialInjections = Auxilliary.LazyEnumerateMajorRecords(plugin)
                    .Where(record => !record.FormKey.ModKey.Equals(plugin.ModKey))
                    .ToHashSet();

                IEnumerable<IGrouping<ModKey, IFormLinkGetter>> injectionsByModKey = potentialInjections.GroupBy(record => record.FormKey.ModKey);
                List<ModKey> missingMasters = new();
                foreach (IGrouping<ModKey, IFormLinkGetter> pluginRecords in injectionsByModKey)
                {
                    ModKey masterModKey = pluginRecords.Key;

                    if (entry.CorrespondingModKeys.Contains(masterModKey))
                    {
                        continue;
                    }

                    IModListingGetter<ISkyrimModGetter>? masterPlugin = _environmentStateProvider.LoadOrder?.TryGetValue(masterModKey);
                    if (masterPlugin == null)
                    {
                        missingMasters.Add(masterModKey);
                        continue;
                    }

                    foreach (IFormLinkGetter? record in pluginRecords)
                    {
                        if (!_recordHandler.TryGetRecordGetterFromMod(record, masterModKey, new(),
                                RecordHandler.RecordLookupFallBack.None, out _))
                        {
                            entry.HandleInjectedRecords = true;
                            entry.HandleInjectedOverridesToolTip =
                                $"This plugin has been scanned and found to contain at least one injected record ({record.Type}: {record.FormKey}). It is recommended to enable Injected Record Handling";
                            entry.HasAlteredHandleInjectedRecordsLogic = true;
                            return true;
                        }
                    }
                }

                if (missingMasters.Count != 0)
                {
                    reporter?.ReportWarning(new UnscannedInjectedRecordsWarning(
                        PluginFileName: plugin.ModKey.FileName.String,
                        RequestingMod: entry.DisplayName,
                        MissingMasters: missingMasters.Select(m => m.FileName.String).ToList()));
                }
            }
            catch (Exception ex)
            {
                string logDirectory = Path.Combine(AppContext.BaseDirectory, AnalysisLogCleaner.LoadingErrorsFolderName);
                Directory.CreateDirectory(logDirectory);
                string safeDisplayName = Auxilliary.MakeStringPathSafe(entry.DisplayName);
                string logFilePath = Path.Combine(logDirectory, $"{safeDisplayName}_InjectionCheck.txt");

                reporter?.ReportWarning(new GenericWarning(
                    $"An error occurred during mod record injection scanning for {plugin.ModKey.FileName} in {entry.DisplayName}. See {logDirectory} for details."));

                string errorMessage =
                    $"An error occurred during mod scanning for {plugin.ModKey.FileName}: {Environment.NewLine}{ExceptionLogger.GetExceptionStack(ex)}";

                if (File.Exists(logFilePath))
                {
                    File.AppendAllText(logFilePath,
                        Environment.NewLine + Environment.NewLine + "---" + Environment.NewLine + Environment.NewLine +
                        errorMessage);
                }
                else
                {
                    File.WriteAllText(logFilePath, errorMessage);
                }
            }
        }

        return false;
    }

    public ModStateSnapshot? GenerateSnapshot(ModScanEntry entry)
    {
        try
        {
            var snapshot = new ModStateSnapshot();
            var allPaths = new HashSet<string>(entry.CorrespondingFolderPaths, StringComparer.OrdinalIgnoreCase);
            if (entry.IsAutoGenerated)
            {
                allPaths.Add(_environmentStateProvider.DataFolderPath);
            }

            foreach (ModKey modKey in entry.CorrespondingModKeys)
            {
                if (_pluginProvider.TryGetPlugin(modKey, allPaths, out _, out string? path) && path != null)
                {
                    var info = new FileInfo(path);
                    snapshot.PluginSnapshots.Add(new FileSnapshot
                    { FileName = info.Name, FileSize = info.Length, LastWriteTimeUtc = info.LastWriteTimeUtc });
                }
            }

            IEnumerable<string> bsaPaths = _bsaHandler
                .GetBsaPathsForPluginsInDirs(entry.CorrespondingModKeys, allPaths,
                    _settings.SkyrimRelease.ToGameRelease()).Values.SelectMany(p => p).Distinct();
            foreach (string? bsaPath in bsaPaths)
            {
                var info = new FileInfo(bsaPath);
                if (info.Exists)
                {
                    snapshot.BsaSnapshots.Add(new FileSnapshot
                    { FileName = info.Name, FileSize = info.Length, LastWriteTimeUtc = info.LastWriteTimeUtc });
                }
            }

            foreach (string modPath in entry.CorrespondingFolderPaths)
            {
                string faceGeomPath = CaseInsensitivePath.ResolveOrCombine(modPath, @"meshes\actors\character\facegendata\facegeom");
                string faceTintPath = CaseInsensitivePath.ResolveOrCombine(modPath, @"textures\actors\character\facegendata\facetint");

                foreach (string? dirPath in new[] { faceGeomPath, faceTintPath })
                {
                    var dirInfo = new DirectoryInfo(dirPath);
                    if (dirInfo.Exists)
                    {
                        snapshot.DirectorySnapshots.Add(new DirectorySnapshot
                        {
                            Path = dirInfo.FullName,
                            FileCount = Directory.EnumerateFiles(dirInfo.FullName, "*", SearchOption.AllDirectories)
                                .Count(),
                            LastWriteTimeUtc = dirInfo.LastWriteTimeUtc
                        });
                    }
                }
            }

            return snapshot;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to generate snapshot for {entry.DisplayName}: {ExceptionLogger.GetExceptionStack(ex)}");
            return null;
        }
    }

    public async Task FindPluginsWithOverrides(ModScanEntry entry)
    {
        var appearanceTypesToSkip = new HashSet<Type>()
        {
            typeof(INpcGetter),
        };

        StartupLogger.Log($"  [{entry.DisplayName}] Finding plugins with overrides");
        using (ContextualPerformanceTracer.Trace("FindPluginsWithOverrides", entry.DisplayName))
        {
            entry.Setting.PluginsWithOverrideRecords.Clear();
            ConcurrentDictionary<(string pluginSourcePath, ModKey modKey), bool> overridesCache = _overridesCache;

            foreach (ModKey modKey in entry.CorrespondingModKeys)
            {
                using (ContextualPerformanceTracer.Trace("FPO.ModKeyLoop", modKey.FileName))
                {
                    if (modKey.Equals(_environmentStateProvider.AbsoluteBasePlugin))
                    {
                        continue;
                    }

                    ISkyrimModGetter? foundPlugin;
                    string? foundPath;
                    using (ContextualPerformanceTracer.Trace("FPO.TryGetPlugin", modKey.FileName))
                    {
                        if (!_pluginProvider.TryGetPlugin(modKey, new HashSet<string>(entry.CorrespondingFolderPaths),
                                out foundPlugin, out foundPath))
                        {
                            continue;
                        }
                    }

                    if (foundPlugin == null || foundPath == null)
                    {
                        continue;
                    }

                    ISkyrimModGetter plugin = foundPlugin;
                    string pluginSourcePath = foundPath;
                    (string pluginSourcePath, ModKey modKey) cacheKey = (pluginSourcePath, modKey);

                    bool hasOverrides = overridesCache.GetOrAdd(cacheKey, key =>
                    {
                        bool result = false;

                        using (ContextualPerformanceTracer.Trace("FPO.RecordLoop", key.modKey.FileName))
                        {
                            try
                            {
                                foreach (IFormLinkGetter record in Auxilliary.LazyEnumerateMajorRecords(plugin,
                                             appearanceTypesToSkip))
                                {
                                    if (!entry.CorrespondingModKeys.Contains(record.FormKey.ModKey))
                                    {
                                        result = true;
                                        break;
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                string logDirectory = Path.Combine(AppContext.BaseDirectory, AnalysisLogCleaner.LoadingErrorsFolderName);
                                Directory.CreateDirectory(logDirectory);
                                string safeDisplayName = Auxilliary.MakeStringPathSafe(entry.DisplayName);
                                string logFilePath = Path.Combine(logDirectory, $"{safeDisplayName}.txt");

                                string errorMessage =
                                    $"An error occurred during mod scanning for {plugin.ModKey.FileName}: {Environment.NewLine}{ExceptionLogger.GetExceptionStack(ex)}";

                                if (File.Exists(logFilePath))
                                {
                                    File.AppendAllText(logFilePath,
                                        Environment.NewLine + Environment.NewLine + "---" + Environment.NewLine +
                                        Environment.NewLine + errorMessage);
                                }
                                else
                                {
                                    File.WriteAllText(logFilePath, errorMessage);
                                }
                            }
                        }

                        return result;
                    });

                    if (hasOverrides)
                    {
                        entry.Setting.PluginsWithOverrideRecords.Add(modKey);
                    }
                }
            }
        }
    }

    public static async Task<List<(FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName)>>
        GetReplacerImportsAsync(
            ModScanEntry entry,
            IReadOnlyDictionary<string, HashSet<FormKey>> environmentEditorIdMap,
            IReadOnlyDictionary<string, HashSet<FormKey>> modEditorIdMap)
    {
        var guestAppearances =
            new List<(FormKey TargetNpc, FormKey SourceNpc, string ModDisplayName, string SourceNpcDisplayName)>();
        var iniFiles = new List<string>();

        foreach (string modPath in entry.CorrespondingFolderPaths)
        {
            string? skyPatcherNpcDir = CaseInsensitivePath.ResolveDirectory(modPath, @"SKSE\Plugins\SkyPatcher\npc");
            if (skyPatcherNpcDir != null)
            {
                iniFiles.AddRange(Directory.EnumerateFiles(skyPatcherNpcDir, "*.ini", SearchOption.AllDirectories));
            }
        }

        if (iniFiles.Count != 0)
        {
            StartupLogger.Log($"  [{entry.DisplayName}] Parsing {iniFiles.Count} SkyPatcher INI files");
        }

        foreach (string iniFile in iniFiles)
        {
            string[] lines = await File.ReadAllLinesAsync(iniFile);
            foreach (string line in lines)
            {
                string trimmedLine = line.Trim();
                if (!trimmedLine.StartsWith("filterByNpcs=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string[] parts = trimmedLine.Split(':');
                if (parts.Length < 2)
                {
                    continue;
                }

                string targetNpcStr = parts[0].Substring("filterByNpcs=".Length);
                if (!TryParseSkyPatcherNpc(targetNpcStr, environmentEditorIdMap, out HashSet<FormKey>? targetNpcKeys))
                {
                    continue;
                }

                string? visualStyleAction = parts.FirstOrDefault(p =>
                    p.StartsWith("copyVisualStyle=", StringComparison.OrdinalIgnoreCase));
                if (visualStyleAction == null)
                {
                    continue;
                }

                string sourceNpcStr = visualStyleAction.Substring("copyVisualStyle=".Length);
                if (!TryParseSkyPatcherNpc(sourceNpcStr, modEditorIdMap, out HashSet<FormKey>? sourceNpcKeys))
                {
                    continue;
                }

                foreach (FormKey targetNpcKey in targetNpcKeys)
                {
                    foreach (FormKey sourceNpcKey in sourceNpcKeys)
                    {
                        if (!entry.NpcFormKeysToDisplayName.TryGetValue(sourceNpcKey, out string? npcDisplayName))
                        {
                            npcDisplayName = "No Name";
                        }

                        guestAppearances.Add((targetNpcKey, sourceNpcKey, entry.DisplayName, npcDisplayName));
                    }
                }
            }
        }

        foreach ((RecastSelector target, RecastSelector source) in ReadRecastFaces(entry))
        {
            foreach (FormKey targetNpcKey in RecastPatchReader.Resolve(target, environmentEditorIdMap))
            {
                foreach (FormKey sourceNpcKey in RecastPatchReader.Resolve(source, modEditorIdMap))
                {
                    if (!entry.NpcFormKeysToDisplayName.TryGetValue(sourceNpcKey, out string? npcDisplayName))
                    {
                        npcDisplayName = "No Name";
                    }

                    guestAppearances.Add((targetNpcKey, sourceNpcKey, entry.DisplayName, npcDisplayName));
                }
            }
        }

        return guestAppearances;
    }

    private static List<(RecastSelector Target, RecastSelector Source)> ReadRecastFaces(ModScanEntry entry)
    {
        var faces = new List<(RecastSelector, RecastSelector)>();
        foreach (string modPath in entry.CorrespondingFolderPaths)
        {
            foreach (string file in RecastPatchReader.EnumeratePatchFiles(modPath))
            {
                RecastPatchFile patch = RecastPatchReader.ReadFile(file);
                foreach (string error in patch.Errors)
                {
                    StartupLogger.Log($"  [{entry.DisplayName}] Recast: {error}");
                }
                faces.AddRange(patch.Faces.Select(f => (f.Target, f.Source)));
            }
        }
        return faces;
    }

    // Falls back from the load-order map to the mod's own map: the foundation can be attached as a resource folder without being enabled in the load order, and SkyPatcher-template replacers (e.g. t_Amalee_Replacer.esp targeting 3DNPC.esp) would otherwise slip through cleanup.
    public static async Task<HashSet<ModKey>> GetReplacerTargetModKeysAsync(
        ModScanEntry entry,
        IReadOnlyDictionary<string, HashSet<FormKey>> environmentEditorIdMap,
        IReadOnlyDictionary<string, HashSet<FormKey>> modEditorIdMap)
    {
        var targetModKeys = new HashSet<ModKey>();
        var iniFiles = new List<string>();

        foreach (string modPath in entry.CorrespondingFolderPaths)
        {
            string? skyPatcherNpcDir = CaseInsensitivePath.ResolveDirectory(modPath, @"SKSE\Plugins\SkyPatcher\npc");
            if (skyPatcherNpcDir != null)
            {
                iniFiles.AddRange(Directory.EnumerateFiles(skyPatcherNpcDir, "*.ini", SearchOption.AllDirectories));
            }
        }

        foreach (string iniFile in iniFiles)
        {
            string[] lines = await File.ReadAllLinesAsync(iniFile);
            foreach (string line in lines)
            {
                string trimmedLine = line.Trim();
                if (!trimmedLine.StartsWith("filterByNpcs=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string[] parts = trimmedLine.Split(':');
                if (parts.Length == 0)
                {
                    continue;
                }

                string targetNpcStr = parts[0].Substring("filterByNpcs=".Length);

                if (!TryParseSkyPatcherNpc(targetNpcStr, environmentEditorIdMap, out HashSet<FormKey>? targetNpcKeys))
                {
                    if (!TryParseSkyPatcherNpc(targetNpcStr, modEditorIdMap, out targetNpcKeys))
                    {
                        continue;
                    }
                }

                foreach (FormKey fk in targetNpcKeys)
                {
                    targetModKeys.Add(fk.ModKey);
                }
            }
        }

        foreach ((RecastSelector target, RecastSelector _) in ReadRecastFaces(entry))
        {
            var resolved = RecastPatchReader.Resolve(target, environmentEditorIdMap).ToList();
            if (resolved.Count == 0)
            {
                resolved = RecastPatchReader.Resolve(target, modEditorIdMap).ToList();
            }

            foreach (FormKey fk in resolved)
            {
                targetModKeys.Add(fk.ModKey);
            }
        }

        return targetModKeys;
    }

    internal static bool TryParseSkyPatcherNpc(string npcStr, IReadOnlyDictionary<string, HashSet<FormKey>> editorIdMap,
        out HashSet<FormKey> formKeys)
    {
        formKeys = new HashSet<FormKey>();
        if (string.IsNullOrWhiteSpace(npcStr))
        {
            return false;
        }

        string[] parts = npcStr.Split('|');
        if (parts.Length == 2)
        {
            string modName = parts[0];
            string idHex = parts[1];
            if (ModKey.TryFromFileName(modName, out ModKey modKey) && uint.TryParse(idHex,
                    System.Globalization.NumberStyles.HexNumber, null, out uint id))
            {
                formKeys.Add(new FormKey(modKey, id));
                return true;
            }
        }
        else if (parts.Length == 1 && !string.IsNullOrWhiteSpace(parts[0]))
        {
            return editorIdMap.TryGetValue(parts[0], out formKeys!);
        }

        return false;
    }

    public async Task ScanForBaseGameAssetPathsAsync(ModScanEntry? entry)
    {
        if (entry == null)
        {
            return;
        }

        if (entry.IsAutoGenerated)
        {
            entry.HasBaseGameAssetPaths = false;
            entry.BaseGameAssetPathCount = 0;
            return;
        }

        try
        {
            IReadOnlySet<string> vanillaAssetPaths = await _bsaHandler.GetVanillaAssetPathsAsync();
            if (vanillaAssetPaths.Count == 0)
            {
                return;
            }

            var overlaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folderPaths = entry.CorrespondingFolderPaths.ToList();
            var modKeys = entry.CorrespondingModKeys.ToList();
            await Task.Run(() =>
            {
                foreach (string? folder in folderPaths.Where(Directory.Exists))
                {
                    IEnumerable<string> relPaths = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                        .Select(f => Path.GetRelativePath(folder, f));
                    CollectBaseGameAssetOverlaps(relPaths, vanillaAssetPaths, overlaps);
                }

                Dictionary<ModKey, HashSet<string>> bsaContents = _bsaHandler.GetAllFilePathsForMod(modKeys, folderPaths,
                    _settings.SkyrimRelease.ToGameRelease());
                foreach (HashSet<string> containedPaths in bsaContents.Values)
                {
                    CollectBaseGameAssetOverlaps(containedPaths, vanillaAssetPaths, overlaps);
                }
            });

            entry.HasBaseGameAssetPaths = overlaps.Count > 0;
            entry.BaseGameAssetPathCount = overlaps.Count;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ScanForBaseGameAssetPathsAsync failed for {entry.DisplayName}: {ex.Message}");
        }
    }

    public static void CollectBaseGameAssetOverlaps(IEnumerable<string> candidateRelPaths,
        IReadOnlySet<string> vanillaAssetPaths, HashSet<string> results)
    {
        foreach (string candidate in candidateRelPaths)
        {
            if (string.IsNullOrEmpty(candidate))
            {
                continue;
            }

            string normalized = candidate.Replace('/', '\\');
            if (!Auxilliary.IsFaceGenPath(normalized) && vanillaAssetPaths.Contains(normalized))
            {
                results.Add(normalized);
            }
        }
    }

    public async Task<bool> ContainsAppearancePluginsAsync(IEnumerable<ModKey> modKeysInMod,
        HashSet<string> modFolderPaths)
    {
        foreach (ModKey modKey in modKeysInMod)
        {
            if (_environmentStateProvider.BaseGamePlugins.Contains(modKey))
            {
                return true;
            }

            if (_pluginProvider.TryGetPlugin(modKey, modFolderPaths, out ISkyrimModGetter? plugin) && plugin != null)
            {
                StartupLogger.Log($"    Checking plugin: {modKey.FileName} for new NPCs");
                using (ContextualPerformanceTracer.Trace("PopulateMods.PluginProvidesNewNpcs"))
                {
                    if (await PluginProvidesNewNpcs(plugin))
                    {
                        return true;
                    }
                }

                StartupLogger.Log($"    Checking plugin: {modKey.FileName} for appearance modifications");
                using (ContextualPerformanceTracer.Trace("PopulateMods.PluginModifiesAppearanceAsync"))
                {
                    if (await PluginModifiesAppearanceAsync(plugin, modKeysInMod))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static Task<bool> PluginProvidesNewNpcs(ISkyrimModGetter mod)
    {
        return Task.Run(() =>
        {
            foreach (INpcGetter npc in mod.Npcs)
            {
                if (npc.FormKey.ModKey.Equals(mod.ModKey))
                {
                    return true;
                }
            }

            return false;
        });
    }

    private Task<bool> PluginModifiesAppearanceAsync(ISkyrimModGetter mod, IEnumerable<ModKey> allKeysInCurrentMod)
    {
        return Task.Run(() =>
        {
            var candidateMasters = mod.ModHeader.MasterReferences.Select(x => x.Master)
                .Where(x => !allKeysInCurrentMod.Contains(x))
                .ToHashSet();

            var enabledMasters = _environmentStateProvider.LoadOrder.PriorityOrder
                .Where(x => candidateMasters.Contains(x.ModKey))
                .ToList();

            ImmutableModLinkCache<ISkyrimMod, ISkyrimModGetter> tempLinkCache = mod.ToImmutableLinkCache();
            foreach (INpcGetter npc in mod.Npcs)
            {
                if (npc.FormKey.ModKey.Equals(mod.ModKey))
                {
                    continue;
                }

                if (!tempLinkCache.TryResolve<INpcGetter>(npc.FormKey, out INpcGetter? npcGetter))
                {
                    continue;
                }

                foreach (IModListingGetter<ISkyrimModGetter>? listing in enabledMasters)
                {
                    INpcGetter? baseNpcGetter = listing.Mod?.Npcs.FirstOrDefault(x => x.FormKey.Equals(npc.FormKey));
                    if (baseNpcGetter != null)
                    {
                        if ((npcGetter.FaceMorph != null && baseNpcGetter.FaceMorph == null) ||
                            (npcGetter.FaceMorph != null && !npcGetter.FaceMorph.Equals(baseNpcGetter.FaceMorph)) ||
                            (npcGetter.FaceParts != null && baseNpcGetter.FaceParts == null) ||
                            (npcGetter.FaceParts != null && !npcGetter.FaceParts.Equals(baseNpcGetter.FaceParts)) ||
                            !npcGetter.Height.Equals(baseNpcGetter.Height) ||
                            !npcGetter.Weight.Equals(baseNpcGetter.Weight) ||
                            !npcGetter.TextureLighting.Equals(baseNpcGetter.TextureLighting) ||
                            !npcGetter.HeadTexture.Equals(baseNpcGetter.HeadTexture) ||
                            !npcGetter.WornArmor.Equals(baseNpcGetter.WornArmor) ||
                            !npcGetter.HeadParts.Count.Equals(baseNpcGetter.HeadParts.Count) ||
                            !npcGetter.TintLayers.Count.Equals(baseNpcGetter.TintLayers.Count) ||
                            !npcGetter.HairColor.Equals(baseNpcGetter.HairColor)
                           )
                        {
                            return true;
                        }

                        foreach (IFormLinkGetter<IHeadPartGetter> headPart in npcGetter.HeadParts)
                        {
                            if (!baseNpcGetter.HeadParts.Contains(headPart))
                            {
                                return true;
                            }
                        }

                        foreach (ITintLayerGetter tintLayer in npcGetter.TintLayers)
                        {
                            if (!baseNpcGetter.TintLayers.Contains(tintLayer))
                            {
                                return true;
                            }
                        }

                        bool npcGetterUsesTemplate = Auxilliary.IsValidTemplatedNpc(npcGetter);
                        bool baseNpcGetterUsesTemplate = Auxilliary.IsValidTemplatedNpc(baseNpcGetter);

                        if (npcGetterUsesTemplate != baseNpcGetterUsesTemplate)
                        {
                            return true;
                        }

                        if (npcGetterUsesTemplate && baseNpcGetterUsesTemplate &&
                            !npcGetter.Template.Equals(baseNpcGetter.Template))
                        {
                            return true;
                        }

                        break;
                    }
                }
            }

            return false;
        });
    }

    private async Task ResolveAndApplySkyPatcherGuests(List<(FormKey Target, FormKey Source, string ModDisplayName, string SourceNpcDisplayName)> guests)
    {
        Debug.WriteLine($"Resolving {guests.Count} discovered SkyPatcher guest appearances...");
        int addedCount = 0;
        foreach ((FormKey targetNpcKey, FormKey sourceNpcKey, string? modDisplayName, string? npcDisplayName) in guests)
        {
            if (AddGuestAppearanceToSettings(targetNpcKey, sourceNpcKey, modDisplayName, npcDisplayName))
            {
                _settings.CachedSkyPatcherTemplates.Add(sourceNpcKey);
                addedCount++;
            }
        }
        Debug.WriteLine($"Finished processing SkyPatcher imports. Added {addedCount} new guest appearances.");
    }

    public bool AddGuestAppearanceToSettings(FormKey targetNpcKey, FormKey guestNpcKey, string guestModName, string guestDisplayStr) =>
        GuestAppearanceReconciler.AddGuestAppearance(_settings, targetNpcKey, guestModName, guestNpcKey, guestDisplayStr);
}
