using System.Collections.Concurrent;
using System.Diagnostics;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Noggog;

namespace NPC2.Core.Services;

public sealed partial class ModScanService
{
    private bool IsMasterAppearanceMod(ModKey masterKey, HashSet<string> fallbackFolders)
    {
        return _masterAppearanceClassificationCache.GetOrAdd(masterKey, key =>
        {
            if (_environmentStateProvider.BaseGamePlugins.Contains(key) ||
                _environmentStateProvider.CreationClubPlugins.Contains(key))
            {
                return false;
            }

            ISkyrimModGetter? mod = _environmentStateProvider.LoadOrder?.PriorityOrder
                .FirstOrDefault(x => x.ModKey.Equals(key))?.Mod;

            if (mod == null)
            {
                _pluginProvider.TryGetPlugin(key, fallbackFolders, out mod);
            }

            if (mod == null)
            {
                return false;
            }

            try
            {
                MergeInClassifier.Counts counts = MergeInClassifier.CountPlugin(mod, new HashSet<ModKey> { key });
                return MergeInClassifier.Classify(counts, skyPatcherTargets: 0) ==
                       MergeInClassifier.Verdict.AppearanceReplacer;
            }
            catch
            {
                return false;
            }
        });
    }

    public void FindAndAddMissingMasters(
        ModScanEntry entry,
        IReadOnlyCollection<string> allModDirectories,
        ConcurrentBag<InitializationWarning> warnings,
        bool excludeNpcSourcePlugins = true)
    {
        const string LogTag = "[FindAndAddMissingMasters]";
        var loadOrderKeys = _environmentStateProvider.LoadOrderModKeys.ToHashSet();
        var knownPluginKeysInVm = new HashSet<ModKey>(entry.CorrespondingModKeys);
        var currentFoldersInVm = entry.CorrespondingFolderPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Consumed by PruneEmptyNewlyCreatedAppearanceMods to drive the missing-master warning.
        entry.UnresolvedMastersAtScan.Clear();

        // NPC-providing plugins are not resources to pull in; ReplacerTargetModKeys extends this to runtime replacers (SkyPatcher ini, Recast) that never override the foundation's records.
        // Both are empty during the initial scan, so the foundation folder is attached then and pruned by the post-analysis cleanup.
        HashSet<ModKey> npcSourcePluginKeys = excludeNpcSourcePlugins
            ? entry.NpcFormKeys.Select(fk => fk.ModKey)
                .Concat(entry.ReplacerTargetModKeys)
                .ToHashSet()
            : new HashSet<ModKey>();

        StartupLogger.Log($"{LogTag} '{entry.DisplayName}' enter; excludeNpcSourcePlugins={excludeNpcSourcePlugins}, NpcFormKeys.Count={entry.NpcFormKeys.Count}, ReplacerTargets.Count={entry.ReplacerTargetModKeys.Count}");
        StartupLogger.Log($"{LogTag} '{entry.DisplayName}' currentFolders=[{string.Join(", ", currentFoldersInVm.Select(Path.GetFileName))}]");
        StartupLogger.Log($"{LogTag} '{entry.DisplayName}' knownPluginKeysInVm=[{string.Join(", ", knownPluginKeysInVm.Select(k => k.FileName.String))}]");
        StartupLogger.Log($"{LogTag} '{entry.DisplayName}' npcSourcePluginKeys ({npcSourcePluginKeys.Count})=[{string.Join(", ", npcSourcePluginKeys.Select(k => k.FileName.String))}]");


        // Masters absent from the load order: with no source folder found they are real unresolved masters.
        var missingMastersToFind = new HashSet<ModKey>();

        // In-load-order appearance masters resolve without a folder, so a missing folder is not an error.
        var appearanceMastersToAttach = new HashSet<ModKey>();

        HashSet<ISkyrimModGetter> plugins = _pluginProvider.LoadPlugins(entry.CorrespondingModKeys, currentFoldersInVm);
        foreach (ISkyrimModGetter plugin in plugins)
        {
            foreach (Mutagen.Bethesda.Plugins.Records.IMasterReferenceGetter masterRef in plugin.ModHeader.MasterReferences)
            {
                ModKey masterKey = masterRef.Master;
                bool inLoadOrder = loadOrderKeys.Contains(masterKey);
                bool inKnown = knownPluginKeysInVm.Contains(masterKey);
                bool inNpcSources = npcSourcePluginKeys.Contains(masterKey);

                // NPC-source exclusion precedes the appearance check, which is expensive and only needed for load-order masters.
                string classification;
                if (inKnown)
                {
                    classification = "already in VM";
                }
                else if (inNpcSources)
                {
                    classification = "skipped (NPC source plugin)";
                }
                else if (!inLoadOrder)
                {
                    classification = "MISSING -> will search";
                    missingMastersToFind.Add(masterKey);
                }
                else if (IsMasterAppearanceMod(masterKey, currentFoldersInVm))
                {
                    classification = "kept (appearance mod in load order)";
                    appearanceMastersToAttach.Add(masterKey);
                }
                else
                {
                    classification = "in load order";
                }

                StartupLogger.Log($"{LogTag} '{entry.DisplayName}'   plugin={plugin.ModKey.FileName} master={masterKey.FileName} -> {classification}");
            }
        }

        if (missingMastersToFind.Count == 0 && appearanceMastersToAttach.Count == 0)
        {
            StartupLogger.Log($"{LogTag} '{entry.DisplayName}' no missing masters; exiting.");
            return;
        }

        StartupLogger.Log($"{LogTag} '{entry.DisplayName}' missingMastersToFind=[{string.Join(", ", missingMastersToFind.Select(k => k.FileName.String))}]");
        StartupLogger.Log($"{LogTag} '{entry.DisplayName}' appearanceMastersToAttach=[{string.Join(", ", appearanceMastersToAttach.Select(k => k.FileName.String))}]");

        var foldersToSearch = allModDirectories.Where(d => !currentFoldersInVm.Contains(d)).ToList();
        var newResourceFoldersToAdd = new Dictionary<string, List<ModKey>>(StringComparer.OrdinalIgnoreCase);

        void SearchAndStageMaster(ModKey master, bool reportUnresolvedIfMissing)
        {
            var candidates = new List<(string Path, DateTime LastWrite)>();
            foreach (string? folder in foldersToSearch)
            {
                string? pluginPath = CaseInsensitivePath.ResolveFile(folder, master.FileName.String);
                if (pluginPath != null)
                {
                    candidates.Add((folder, ResolvedFiles.GetLastWriteTimeUtc(pluginPath)));
                }
            }

            if (candidates.Count != 0)
            {
                (string Path, DateTime LastWrite) winner = candidates.OrderByDescending(c => c.LastWrite).First();
                StartupLogger.Log($"{LogTag} '{entry.DisplayName}'   master '{master.FileName}' -> chose folder '{Path.GetFileName(winner.Path)}' from {candidates.Count} candidate(s): [{string.Join(", ", candidates.Select(c => Path.GetFileName(c.Path)))}]");
                if (candidates.Count > 1)
                {
                    warnings.Add(new MultiSourceMasterWarning(
                        MasterFileName: master.FileName.String,
                        CandidateSources: candidates.Select(c => Path.GetFileName(c.Path)).ToList(),
                        ChosenSource: Path.GetFileName(winner.Path),
                        RequestingMod: entry.DisplayName));
                }

                if (!newResourceFoldersToAdd.ContainsKey(winner.Path))
                {
                    List<ModKey> pluginsInWinnerFolder = _aux.GetModKeysInDirectory(winner.Path, new List<string>(), false);
                    newResourceFoldersToAdd[winner.Path] = pluginsInWinnerFolder;
                }
            }
            else if (reportUnresolvedIfMissing)
            {
                StartupLogger.Log(
                    $"{LogTag} '{entry.DisplayName}'   master '{master.FileName}' -> no local source found.");
                entry.UnresolvedMastersAtScan.Add(master.FileName.String);
            }
            else
            {
                StartupLogger.Log(
                    $"{LogTag} '{entry.DisplayName}'   appearance master '{master.FileName}' -> no local source found; relying on load order (not flagged unresolved).");
            }
        }

        foreach (ModKey master in missingMastersToFind)
        {
            SearchAndStageMaster(master, reportUnresolvedIfMissing: true);
        }

        foreach (ModKey master in appearanceMastersToAttach)
        {
            SearchAndStageMaster(master, reportUnresolvedIfMissing: false);
        }

        if (newResourceFoldersToAdd.Count != 0)
        {
            StartupLogger.Log($"{LogTag} '{entry.DisplayName}' adding {newResourceFoldersToAdd.Count} resource folder(s): [{string.Join(", ", newResourceFoldersToAdd.Keys.Select(Path.GetFileName))}]");
            foreach ((string? folderPath, List<ModKey>? pluginsInFolder) in newResourceFoldersToAdd)
            {
                if (!entry.CorrespondingFolderPaths.Contains(folderPath, StringComparer.OrdinalIgnoreCase))
                {
                    entry.CorrespondingFolderPaths.Insert(0, folderPath);
                }

                foreach (ModKey pluginKey in pluginsInFolder)
                {
                    entry.ResourceOnlyModKeys.Add(pluginKey);
                    if (!entry.CorrespondingModKeys.Contains(pluginKey))
                    {
                        entry.CorrespondingModKeys.Insert(0, pluginKey);
                    }
                }
            }

        }
        else
        {
            StartupLogger.Log($"{LogTag} '{entry.DisplayName}' no resource folders to add.");
        }
    }

    public void CleanupCorrespondingFolders(ModScanEntry entry, ConcurrentBag<InitializationWarning>? warnings = null)
    {
        if (entry.IsAutoGenerated)
        {
            return;
        }
        if (entry.CorrespondingFolderPaths.Count <= 1)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(_settings.ModsFolder) || !UserRoots.DirectoryExists(_settings.ModsFolder))
        {
            return;
        }

        StartupLogger.Log($"[CleanupCorrespondingFolders] '{entry.DisplayName}' enter; folders=[{string.Join(", ", entry.CorrespondingFolderPaths.Select(Path.GetFileName))}]");

        string? primary = entry.CorrespondingFolderPaths.FirstOrDefault(p =>
            string.Equals(
                Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                entry.DisplayName,
                StringComparison.OrdinalIgnoreCase));
        if (primary == null)
        {
            StartupLogger.Log($"[CleanupCorrespondingFolders] '{entry.DisplayName}' skipped — no folder name matches the mod name.");
            return;
        }
        StartupLogger.Log($"[CleanupCorrespondingFolders] '{entry.DisplayName}' primary='{Path.GetFileName(primary)}'");

        var originalFolders = entry.CorrespondingFolderPaths.ToList();
        if (originalFolders.Count == 1)
        {
            return;
        }

        entry.CorrespondingFolderPaths.Clear();
        entry.CorrespondingFolderPaths.Add(primary);
        UpdateCorrespondingModKeys(entry);

        var allModDirectories = UserRoots.EnumerateDirectories(_settings.ModsFolder).ToList();
        ConcurrentBag<InitializationWarning> localWarnings = warnings ?? new ConcurrentBag<InitializationWarning>();
        FindAndAddMissingMasters(entry, allModDirectories, localWarnings, true);

        ReapplyLockedFolders(entry, originalFolders);

        UpdateCorrespondingModKeys(entry);

        var removed = originalFolders.Except(entry.CorrespondingFolderPaths, StringComparer.OrdinalIgnoreCase).ToList();
        if (removed.Count != 0)
        {
            Debug.WriteLine($"CleanupCorrespondingFolders: '{entry.DisplayName}' dropped {removed.Count} stale folder(s): " +
                            string.Join(", ", removed.Select(Path.GetFileName)));
        }
    }

    private static void ReapplyLockedFolders(ModScanEntry entry, IReadOnlyList<string> originalOrder)
    {
        entry.PrunePrimaryFolderLocks();
        if (entry.LockedFolderPaths.Count == 0)
        {
            return;
        }

        List<string> reconciled = LockedFolderOrdering.Reconcile(
            entry.CorrespondingFolderPaths, originalOrder, entry.LockedFolderPaths);

        if (reconciled.SequenceEqual(entry.CorrespondingFolderPaths, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        entry.CorrespondingFolderPaths.Clear();
        foreach (string path in reconciled)
        {
            entry.CorrespondingFolderPaths.Add(path);
        }

        StartupLogger.Log($"[ReapplyLockedFolders] '{entry.DisplayName}' restored {entry.LockedFolderPaths.Count} locked folder(s); final order=[{string.Join(", ", reconciled.Select(Path.GetFileName))}]");
    }

    private async Task CleanupNewlyCreatedCorrespondingFoldersAsync(List<ModScanEntry> entries, IModScanReporter? reporter,
        HashSet<ModScanEntry> analysisFailedVms)
    {
        if (string.IsNullOrWhiteSpace(_settings.ModsFolder) || !UserRoots.DirectoryExists(_settings.ModsFolder))
        {
            return;
        }

        // Failed entries have empty or partial NpcFormKeys, so cleanup would wrongly detach or attach folders that are persisted.
        var newlyCreated = entries
            .Where(entry => entry.IsNewlyCreated && !analysisFailedVms.Contains(entry)).ToList();
        if (newlyCreated.Count == 0)
        {
            return;
        }

        reporter?.UpdateStep($"Pruning stale corresponding folders for {newlyCreated.Count} new mod(s)...");

        var warnings = new ConcurrentBag<InitializationWarning>();

        await Task.Run(() =>
        {
            int processed = 0;
            foreach (ModScanEntry? entry in newlyCreated)
            {
                try
                {
                    CleanupCorrespondingFolders(entry, warnings);
                    RecomputeResourceOnlyPlugins(entry);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"CleanupNewlyCreatedCorrespondingFoldersAsync: failed for {entry.DisplayName}: {ex.Message}");
                }

                processed++;
                reporter?.UpdateProgress((double)processed / newlyCreated.Count * 100,
                    $"Cleaning {entry.DisplayName}...");
            }
        });

        if (!warnings.IsEmpty)
        {
            Debug.WriteLine("Initial corresponding-folder cleanup warnings:" + Environment.NewLine +
                            string.Join(Environment.NewLine, warnings));
        }
    }

    public void RecomputeResourceOnlyPlugins(ModScanEntry entry)
    {
        string dbgTag = $"[ResourceOnly:{entry.DisplayName}]";
        if (entry.CorrespondingModKeys == null || entry.CorrespondingModKeys.Count == 0)
        {
            if (entry.ResourceOnlyModKeys.Count > 0)
            {
                Debug.WriteLine($"{dbgTag} entry.CorrespondingModKeys empty -> clearing entry.ResourceOnlyModKeys ({entry.ResourceOnlyModKeys.Count} entries).");
                entry.ResourceOnlyModKeys.Clear();
            }
            return;
        }

        string? rootFolder = entry.CorrespondingFolderPaths.FirstOrDefault(p =>
            !string.IsNullOrWhiteSpace(p) &&
            string.Equals(
                Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                entry.DisplayName,
                StringComparison.OrdinalIgnoreCase));

        if (rootFolder == null)
        {
            var validKeys = new HashSet<ModKey>(entry.CorrespondingModKeys);
            var staleKeys = entry.ResourceOnlyModKeys.Where(k => !validKeys.Contains(k)).ToList();
            if (staleKeys.Count > 0)
            {
                Debug.WriteLine($"{dbgTag} No root folder matched entry.DisplayName; pruning {staleKeys.Count} stale entries: {string.Join(", ", staleKeys.Select(k => k.FileName))}");
                foreach (ModKey stale in staleKeys)
                {
                    entry.ResourceOnlyModKeys.Remove(stale);
                }
            }
            Debug.WriteLine($"{dbgTag} Final entry.ResourceOnlyModKeys ({entry.ResourceOnlyModKeys.Count}): {string.Join(", ", entry.ResourceOnlyModKeys.Select(k => k.FileName))}");
            return;
        }

        var rootPlugins = _aux.GetModKeysInDirectory(rootFolder, new List<string>(), false).ToHashSet();
        Debug.WriteLine($"{dbgTag} Root folder='{rootFolder}', root plugins ({rootPlugins.Count}): {string.Join(", ", rootPlugins.Select(k => k.FileName))}");

        // An empty enumeration next to known plugin keys is a transient IO error; recomputing would wipe valid resource-only keys.
        if (rootPlugins.Count == 0 && entry.CorrespondingModKeys.Count > 0)
        {
            Debug.WriteLine($"{dbgTag} rootFolder='{rootFolder}' enumerated to 0 plugins, " +
                            $"but entry.CorrespondingModKeys has {entry.CorrespondingModKeys.Count} entries. " +
                            $"Suspected transient IO error; preserving existing entry.ResourceOnlyModKeys.");
            StartupLogger.Log($"[ResourceOnly] {entry.DisplayName}: rootFolder enumeration returned empty " +
                              $"despite {entry.CorrespondingModKeys.Count} entry.CorrespondingModKeys; " +
                              $"preserving prior entry.ResourceOnlyModKeys to avoid corruption.");
            return;
        }

        var existingPluginPaths = entry.CorrespondingFolderPaths.ToHashSet();
        var newResourceOnly = new HashSet<ModKey>();

        foreach (ModKey modKey in entry.CorrespondingModKeys)
        {
            if (!rootPlugins.Contains(modKey))
            {
                newResourceOnly.Add(modKey);
                Debug.WriteLine($"{dbgTag}   {modKey.FileName}: in dependency folder -> resource-only");
                continue;
            }

            bool hasNpcRecords = false;
            if (_pluginProvider.TryGetPlugin(modKey, existingPluginPaths, out ISkyrimModGetter? plugin) && plugin != null)
            {
                hasNpcRecords = plugin.Npcs.Count > 0;
            }

            if (!hasNpcRecords)
            {
                newResourceOnly.Add(modKey);
                Debug.WriteLine($"{dbgTag}   {modKey.FileName}: in root folder, no NPC records -> resource-only");
            }
            else
            {
                Debug.WriteLine($"{dbgTag}   {modKey.FileName}: in root folder, has NPC records -> appearance plugin");
            }
        }

        entry.ResourceOnlyModKeys.Clear();
        foreach (ModKey key in newResourceOnly)
        {
            entry.ResourceOnlyModKeys.Add(key);
        }
        Debug.WriteLine($"{dbgTag} Final entry.ResourceOnlyModKeys ({entry.ResourceOnlyModKeys.Count}): {string.Join(", ", entry.ResourceOnlyModKeys.Select(k => k.FileName))}");
    }
}
