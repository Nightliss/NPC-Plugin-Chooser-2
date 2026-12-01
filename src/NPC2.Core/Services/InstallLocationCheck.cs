namespace NPC2.Core.Services;

/// <summary>
/// Detects a data directory (<see cref="AppData.Directory"/>) inside the game's Data folder or the
/// Amethyst profile's mods folder, where other tools' files of the same name can collide with Settings.json.
/// </summary>
public static class InstallLocationCheck
{
    /// <summary>
    /// Returns a warning for the user if <paramref name="dataDirectory"/> is inside
    /// <paramref name="dataFolder"/> or <paramref name="modsFolder"/>; otherwise null.
    /// Blank or unparseable folders are ignored.
    /// </summary>
    public static string? GetWarning(string dataDirectory, string? dataFolder, string? modsFolder)
    {
        string? where =
            IsInside(dataDirectory, dataFolder) ? $"the game's Data folder ({dataFolder})" :
            IsInside(dataDirectory, modsFolder) ? $"your Mods folder ({modsFolder})" :
            null;
        if (where == null)
        {
            return null;
        }

        return $"N.P.C.2's data folder is inside {where}:\n{dataDirectory}\n\n" +
               "Settings.json, caches and logs live there, where other tools can overwrite files of the same name. " +
               "Set XDG_DATA_HOME to a folder outside the game and the Mods folder; the data folder is $XDG_DATA_HOME/npc2.";
    }

    internal static bool IsInside(string path, string? folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }

        try
        {
            string child = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
            string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
            return child.StartsWith(parent, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
