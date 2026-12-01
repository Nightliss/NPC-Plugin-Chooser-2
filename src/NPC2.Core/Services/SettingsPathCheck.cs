using System.Text.RegularExpressions;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public sealed record UnusablePath(string Setting, string Value, string Reason, bool Hint = false);

public static partial class SettingsPathCheck
{
    public const string WarningTitle = "Unusable Path In Settings";

    private const string BackslashReason = "a path containing a backslash";

    [GeneratedRegex(@"^[A-Za-z]:")]
    private static partial Regex DriveLetter();

    public static string? Classify(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (DriveLetter().IsMatch(path))
        {
            return "a drive-letter path";
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return "a UNC path";
        }

        return path.Contains('\\') ? BackslashReason : null;
    }

    public static List<UnusablePath> Find(Settings settings)
    {
        var found = new List<UnusablePath>();
        void Check(string setting, string? value)
        {
            if (value == null || AppFiles.FileExists(value) || AppFiles.DirectoryExists(value) || Classify(value) is not { } reason)
            {
                return;
            }

            found.Add(new UnusablePath(setting, value, reason, Hint: reason == BackslashReason));
        }

        Check(nameof(Settings.ModsFolder), settings.ModsFolder);
        Check(nameof(Settings.MugshotsFolder), settings.MugshotsFolder);
        Check(nameof(Settings.FaceFinderMugshotsFolder), settings.FaceFinderMugshotsFolder);
        Check(nameof(Settings.AutogenMugshotsFolder), settings.AutogenMugshotsFolder);
        Check(nameof(Settings.MO2ModlistPath), settings.MO2ModlistPath);
        Check(nameof(Settings.AmethystPluginsPath), settings.AmethystPluginsPath);
        Check(nameof(Settings.SkyrimIniPath), settings.SkyrimIniPath);
        Check(nameof(Settings.SkyrimGamePath), settings.SkyrimGamePath);
        Check(nameof(Settings.OutputDirectory), settings.OutputDirectory);
        foreach (string ignored in settings.IgnoredMods ?? new())
        {
            Check(nameof(Settings.IgnoredMods), ignored);
        }

        foreach (ModSetting mod in settings.ModSettings ?? new())
        {
            foreach (string folder in mod.CorrespondingFolderPaths ?? new())
            {
                Check($"ModSettings[{mod.DisplayName}].{nameof(ModSetting.CorrespondingFolderPaths)}", folder);
            }

            foreach (string folder in mod.LockedFolderPaths ?? new())
            {
                Check($"ModSettings[{mod.DisplayName}].{nameof(ModSetting.LockedFolderPaths)}", folder);
            }

            foreach (string folder in mod.MugShotFolderPaths ?? new())
            {
                Check($"ModSettings[{mod.DisplayName}].{nameof(ModSetting.MugShotFolderPaths)}", folder);
            }
        }

        return found;
    }

    public static string Describe(UnusablePath p) => p.Hint
        ? $"{p.Setting} is {p.Reason} and does not exist; a backslash is legal in a Linux name, so this is only a hint that it may be a Windows path: {p.Value}"
        : $"{p.Setting} is {p.Reason} that cannot work on Linux: {p.Value}";

    public static void Report(Settings settings)
    {
        List<UnusablePath> found = Find(settings);
        foreach (UnusablePath p in found)
        {
            UserNotification.Current.ShowWarning(Describe(p), WarningTitle);
        }

        int flagged = found.Count(p => !p.Hint);
        if (flagged > 0)
        {
            UserNotification.Current.ShowWarning(
                $"{flagged} stored path(s) in Settings.json cannot work on Linux. They were left as stored; fix them at the source.",
                WarningTitle);
        }
    }
}
