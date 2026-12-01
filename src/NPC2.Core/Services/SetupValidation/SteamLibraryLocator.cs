using System.Text.RegularExpressions;

namespace NPC2.Core.Services.SetupValidation;

public static partial class SteamLibraryLocator
{
    public const uint SkyrimSpecialEditionAppId = 489830;

    private static readonly string[] SteamRootsUnderHome =
    {
        ".local/share/Steam",
        ".steam/steam",
        ".steam/root",
        ".var/app/com.valvesoftware.Steam/.local/share/Steam",
    };

    [GeneratedRegex("^\\s*\"(?<key>[^\"]+)\"\\s*\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"\\s*$")]
    private static partial Regex KeyValueLine();

    public static string? FindGameFolder(uint appId, string? homeDirectory = null)
    {
        homeDirectory ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(homeDirectory))
        {
            return null;
        }

        foreach (string library in EnumerateLibraries(homeDirectory))
        {
            string steamApps = Path.Combine(library, "steamapps");
            string? installDir = ReadValue(Path.Combine(steamApps, $"appmanifest_{appId}.acf"), "installdir");
            if (installDir == null)
            {
                continue;
            }

            string gameFolder = Path.Combine(steamApps, "common", installDir);
            if (UserRoots.DirectoryExists(gameFolder))
            {
                return gameFolder;
            }
        }

        return null;
    }

    internal static IEnumerable<string> EnumerateLibraries(string homeDirectory)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in SteamRootsUnderHome.Select(r => Path.Combine(homeDirectory, r)))
        {
            if (!UserRoots.DirectoryExists(root))
            {
                continue;
            }

            if (seen.Add(RealPath(root)))
            {
                yield return root;
            }

            foreach (string library in ReadValues(Path.Combine(root, "steamapps", "libraryfolders.vdf"), "path"))
            {
                if (UserRoots.DirectoryExists(library) && seen.Add(RealPath(library)))
                {
                    yield return library;
                }
            }
        }
    }

    private static string RealPath(string path)
        => Path.GetFullPath(UserRoots.GetDirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path);

    private static string? ReadValue(string vdfPath, string key) => ReadValues(vdfPath, key).FirstOrDefault();

    private static IEnumerable<string> ReadValues(string vdfPath, string key)
    {
        if (!UserRoots.FileExists(vdfPath))
        {
            yield break;
        }

        foreach (string line in UserRoots.ReadLines(vdfPath))
        {
            Match match = KeyValueLine().Match(line);
            if (match.Success && string.Equals(match.Groups["key"].Value, key, StringComparison.OrdinalIgnoreCase))
            {
                yield return match.Groups["value"].Value.Replace("\\\\", "\\", StringComparison.Ordinal);
            }
        }
    }
}
