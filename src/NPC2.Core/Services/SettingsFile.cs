using NPC2.Core.Models;

namespace NPC2.Core.Services;

public static class SettingsFile
{
    public const int KeptBackups = 5;

    private const string BackupTimestampFormat = "yyyyMMdd-HHmmss";

    public static void Save(Settings settings, string path, out bool success, out string error)
    {
        string? backup = null;
        if (AppFiles.FileExists(path))
        {
            backup = $"{path}.{DateTime.Now.ToString(BackupTimestampFormat, System.Globalization.CultureInfo.InvariantCulture)}.bak";
            try
            {
                if (!AppFiles.FileExists(backup))
                {
                    AppFiles.Copy(path, backup);
                }
            }
            catch (Exception ex)
            {
                success = false;
                error = $"could not back up {path}: {ex.Message}";
                return;
            }
        }

        JSONhandler.SaveJSONFile(settings, path, out success, out error);
        if (success && backup != null)
        {
            foreach (string stale in Backups(path).Skip(KeptBackups))
            {
                AppFiles.DeleteFile(stale);
            }
        }
    }

    /// <summary>Timestamped backups beside <paramref name="path"/>, newest first.</summary>
    public static IEnumerable<string> Backups(string path)
    {
        string dir = Path.GetDirectoryName(path) ?? string.Empty;
        string pattern = Path.GetFileName(path) + ".*.bak";
        return AppFiles.EnumerateFiles(dir.Length == 0 ? "." : dir, pattern)
            .OrderByDescending(f => f, StringComparer.Ordinal);
    }
}
