using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public static class SettingsLoader
{
    /// <summary>
    /// Copies an unreadable Settings.json to <c>Settings.corrupt-&lt;timestamp&gt;.json</c> so a later
    /// save can't destroy it. Returns the copy's path, or null if the copy failed.
    /// </summary>
    internal static string? PreserveUnreadableSettingsFile(string settingsPath)
    {
        try
        {
            string dir = Path.GetDirectoryName(settingsPath) ?? string.Empty;
            string preserved = Path.Combine(dir, $"Settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            AppFiles.Copy(settingsPath, preserved, overwrite: false);
            return preserved;
        }
        catch
        {
            return null;
        }
    }

    public static Settings Load(string settingsPath, out bool isFreshInstall)
    {
        isFreshInstall = false;
        Settings loadedSettings;
        if (AppFiles.FileExists(settingsPath))
        {
            Settings? parsedSettings = JSONhandler.LoadJSONFile<Settings>(settingsPath, out bool success, out string exception);
            if (!success || parsedSettings == null)
            {
                if (success && parsedSettings == null)
                {
                    exception = "Settings file was empty or invalid.";
                }

                // Set the unreadable file aside BEFORE anything can save over it: the exit save
                // (and the throttled autosave) would otherwise replace it with defaults, turning a
                // recoverable file (e.g. truncated by a power cut mid-save) into permanent loss.
                string? preservedPath = PreserveUnreadableSettingsFile(settingsPath);
                string preservedNote = preservedPath != null
                    ? $"\n\nThe unreadable file was kept as:\n{preservedPath}"
                    : string.Empty;

                string backupPath = settingsPath + ".bak";
                if (!AppFiles.FileExists(backupPath))
                {
                    backupPath = SettingsFile.Backups(settingsPath).FirstOrDefault() ?? backupPath;
                }

                Settings? backup = AppFiles.FileExists(backupPath)
                    ? JSONhandler.LoadJSONFile<Settings>(backupPath, out bool backupOk, out _)
                    : null;
                if (backup != null)
                {
                    UserNotification.Current.ShowWarning(
                        $"Error loading settings from {settingsPath}:\n{exception}\n\n" +
                        $"Your settings were restored from the automatic backup ({backupPath}), " +
                        $"which holds the version saved before the last one.{preservedNote}",
                        "Settings Restored From Backup");
                    loadedSettings = backup;
                }
                else
                {
                    UserNotification.Current.ShowWarning(
                        $"Error loading settings from {settingsPath}:\n{exception}\n\n" +
                        $"No usable automatic backup was found, so default settings will be used. " +
                        $"If you made a backup with Settings → Back Up Settings, use Restore Settings to load it.{preservedNote}",
                        "Settings Load Error");
                    loadedSettings = new Settings(); // Use defaults on error
                }
            }
            else
            {
                loadedSettings = parsedSettings;
            }
            BsaContentsDiag.Log($"LoadSettings: file exists at {settingsPath}, deserialized ModSettings.Count={loadedSettings.ModSettings?.Count ?? -1}, SkyrimGamePath=[{loadedSettings.SkyrimGamePath}]");
        }
        else
        {
            isFreshInstall = true;
            loadedSettings = new Settings(); // Use defaults if file doesn't exist
            // Fresh install: stamp the current schema version so we don't run
            // upgrade migrations on first launch.
            loadedSettings.SchemaVersion = Settings.CurrentSchemaVersion;
            BsaContentsDiag.Log($"LoadSettings: file did NOT exist at {settingsPath}, using defaults (ModSettings empty)");
        }

        // Ensure defaults for new/potentially missing fields after loading old file
        loadedSettings.OutputPluginName ??= "NPC.esp";
        // AppendTimestampToOutputDirectory default is false (bool default)
        // PatchingMode default is Default (enum default)
        loadedSettings.EasyNpcDefaultPluginExclusions ??= new() { ModKey.FromFileName("Synthesis.esp") };
        loadedSettings.ImportFromLoadOrderExclusions ??= new();
        loadedSettings.BatFilePreCommands ??= string.Empty;
        loadedSettings.BatFilePostCommands ??= string.Empty;
        loadedSettings.NormalizeNpcGroupAssignments();

        // MugshotSourcePriority was added after the initial release. Old
        // Settings.json files lack the field, deserializing as null. Empty or
        // partial lists would silently drop a source, so back-fill missing
        // entries (in default order) at the tail rather than dropping them.
        // Null/empty and partial lists share one path: append whatever is
        // missing in enum (= default) order, so a fresh list comes out as
        // Downloaded → FaceFinder → AutoGeneration → LiveTile and a partial
        // one keeps the user's order with the absentees at the tail.
        loadedSettings.MugshotSourcePriority ??= new List<MugshotSourceType>();
        foreach (MugshotSourceType src in Enum.GetValues<MugshotSourceType>())
        {
            if (src == MugshotSourceType.None)
            {
                continue;
            }

            if (!loadedSettings.MugshotSourcePriority.Contains(src))
            {
                loadedSettings.MugshotSourcePriority.Add(src);
            }
        }

        // Schema-version migrations. SchemaVersion's C# initializer is -1
        // (sentinel) so a pre-upgrade Settings.json (which lacks the field)
        // deserializes to -1. Each migration step here flips newly-added
        // pixel-affecting toggles to their "legacy" values so existing
        // autogen mugshot tiles aren't invalidated by the upgrade — the
        // user opts in to the new look via the settings UI.
        if (loadedSettings.SchemaVersion < 1)
        {
            // 2.5.9 introduced ACES tone-mapping + sRGB framebuffer behind
            // EnableToneMapping. Default-true for fresh installs; off for
            // upgrades so the user's pre-2.5.9 autogen tiles stay matching
            // their stamped settings hash.
            loadedSettings.InternalMugshot.EnableToneMapping = false;
        }
        if (loadedSettings.SchemaVersion < 2)
        {
            // 2.5.10 introduced shadow maps for the key light behind
            // EnableShadows. Default-true for fresh installs; off for
            // upgrades so existing autogen tiles aren't invalidated.
            loadedSettings.InternalMugshot.EnableShadows = false;
        }
        if (loadedSettings.SchemaVersion < 3)
        {
            // 2.5.11 introduced screen-space ambient occlusion behind
            // EnableAmbientOcclusion. Same upgrade-preserves-old-look
            // reasoning as the prior steps.
            loadedSettings.InternalMugshot.EnableAmbientOcclusion = false;
        }
        // 3 -> 4: SSAO radius/bias/intensity exposed via UI. No
        // migration step - the float defaults match the hardcoded
        // values 2.5.11 used, so existing v3 PNGs stay valid.
        if (loadedSettings.SchemaVersion < 5)
        {
            // 2.5.13 introduced EnableEyeCatchlight (eye specular spot
            // from the key light). Default-true for fresh installs;
            // off for upgrades so existing tiles stay matching their
            // stamped settings hash.
            loadedSettings.InternalMugshot.EnableEyeCatchlight = false;
        }
        if (loadedSettings.SchemaVersion < 6)
        {
            // 2.5.14 corrected the SSS math. Setting strength to 0 on
            // upgrade means the corrected pipeline contributes zero SSS,
            // so existing v5-stamped tiles match their stamped hash
            // when re-rendered. User opts in to the new SSS look by
            // raising the slider above 0.
            loadedSettings.InternalMugshot.SubsurfaceStrength = 0f;
        }
        if (loadedSettings.SchemaVersion < 7)
        {
            // 2.5.15 made the tone-mapping vignette tunable. Force
            // intensity to 0 on upgrade so the vignette has no visible
            // effect on existing tiles when they re-render. User opts
            // into the vignette by raising intensity in the settings UI.
            loadedSettings.InternalMugshot.VignetteIntensity = 0f;
        }
        loadedSettings.SchemaVersion = Settings.CurrentSchemaVersion;

        SettingsPathCheck.Report(loadedSettings);
        return loadedSettings;
    }
}
