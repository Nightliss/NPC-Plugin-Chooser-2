using System.Collections.Concurrent;

namespace NPC2.Core.Services;

/// <summary>
/// Finds loose files of mod folders and the Data folder regardless of name casing: the game ignores
/// case but Linux file systems do not. Directory listings are cached per directory and refreshed when its modification time changes,
/// so a lookup is a stat on the exact spelling, then dictionary hits per segment. A missing or unreadable directory is not cached.
/// Not for paths this app creates.
/// </summary>
public static class CaseInsensitivePath
{
    private sealed record Listing(DateTime WriteTimeUtc, Dictionary<string, string> Names);

    private static readonly ConcurrentDictionary<string, Listing> Listings =
        new(StringComparer.Ordinal);

    /// <summary>Win32-style matching with the platform casing rule lifted, so "*.dds" also finds "X.DDS" on Linux.</summary>
    public static readonly EnumerationOptions TopLevelIgnoreCase = new()
    {
        MatchCasing = MatchCasing.CaseInsensitive,
        MatchType = MatchType.Win32,
        AttributesToSkip = 0,
    };

    public static readonly EnumerationOptions RecursiveIgnoreCase = new()
    {
        MatchCasing = MatchCasing.CaseInsensitive,
        MatchType = MatchType.Win32,
        AttributesToSkip = 0,
        RecurseSubdirectories = true,
    };

    private static readonly char[] Separators = { '\\', '/' };

    private enum Kind { Any, File, Directory }

    private static bool Exists(string path, Kind kind) => kind switch
    {
        Kind.File => File.Exists(path),
        Kind.Directory => Directory.Exists(path),
        _ => File.Exists(path) || Directory.Exists(path),
    };

    /// <summary>The real on-disk path of an existing file or directory, or null.</summary>
    public static string? Resolve(string root, string relativePath) => Resolve(root, relativePath, Kind.Any);

    public static string? ResolveFile(string root, string relativePath) => Resolve(root, relativePath, Kind.File);

    public static string? ResolveDirectory(string root, string relativePath) => Resolve(root, relativePath, Kind.Directory);

    private static string? Resolve(string root, string relativePath, Kind kind)
    {
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        string? relative = GamePath.ToDiskRelative(relativePath);
        if (relative == null)
        {
            return null;
        }

        try
        {
            string exact = Path.Combine(root, relative);
            if (Exists(exact, kind))
            {
                return IsInside(root, exact) ? exact : null;
            }

            string[] segments = relative.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                return null;
            }

            string current = root;
            foreach (string segment in segments)
            {
                if (!ListDirectory(current).TryGetValue(segment, out string? realName))
                {
                    return null;
                }

                current = Path.Combine(current, realName);
            }

            return IsInside(root, current) && Exists(current, kind) ? current : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The real path when it exists, else the plain combination, for fixed paths the code itself names; throws on an unsafe one. Data-driven paths use <see cref="Resolve(string, string)"/> and <see cref="GamePath.Combine"/>.</summary>
    public static string ResolveOrCombine(string root, string relativePath)
        => Resolve(root, relativePath) ?? GamePath.Combine(root, relativePath)
           ?? throw new ArgumentException($"Unsafe path '{relativePath}'.", nameof(relativePath));

    public static bool FileExists(string root, string relativePath) => ResolveFile(root, relativePath) != null;

    public static bool DirectoryExists(string root, string relativePath) => ResolveDirectory(root, relativePath) != null;

    public static IEnumerable<string> EnumerateFiles(string root, string relativeDirectory, string pattern = "*", bool recursive = false)
        => ResolveDirectory(root, relativeDirectory) is { } dir
            ? ModFolderScan.EnumerateFiles(dir, pattern, ignoreCase: true, recursive)
            : Enumerable.Empty<string>();

    public static IEnumerable<string> EnumerateDirectories(string root, string relativeDirectory, string pattern = "*")
        => ResolveDirectory(root, relativeDirectory) is { } dir
            ? Directory.EnumerateDirectories(dir, pattern, TopLevelIgnoreCase)
            : Enumerable.Empty<string>();

    public static void Clear() => Listings.Clear();

    /// <summary>Receives one message per directory holding entries that differ only by case.</summary>
    public static Action<string>? Warn { get; set; }

    private static bool IsInside(string root, string path)
    {
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return fullPath == fullRoot || fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ListDirectory(string directory)
    {
        DateTime writeTime = Directory.GetLastWriteTimeUtc(directory);
        if (Listings.TryGetValue(directory, out Listing? cached) && cached.WriteTimeUtc == writeTime)
        {
            return cached.Names;
        }

        List<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(directory).Select(e => Path.GetFileName(e)).Order(StringComparer.Ordinal).ToList();
        }
        catch (IOException)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (UnauthorizedAccessException)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        List<string> duplicates = new();
        foreach (string name in entries)
        {
            if (!names.TryAdd(name, name) && !SameEntry(Path.Combine(directory, names[name]), Path.Combine(directory, name)))
            {
                duplicates.Add($"'{names[name]}' and '{name}'");
            }
        }

        Listings[directory] = new Listing(writeTime, names);
        foreach (string pair in duplicates)
        {
            Warn?.Invoke($"'{directory}' holds {pair}, which differ only by case; the first is used.");
        }

        return names;
    }

    private static bool SameEntry(string a, string b)
        => string.Equals(RealPath(a), RealPath(b), StringComparison.Ordinal);

    private static string RealPath(string path)
    {
        try
        {
            return (File.ResolveLinkTarget(path, returnFinalTarget: true) ?? Directory.ResolveLinkTarget(path, returnFinalTarget: true))?.FullName
                   ?? Path.GetFullPath(path);
        }
        catch (IOException)
        {
            return Path.GetFullPath(path);
        }
    }
}
