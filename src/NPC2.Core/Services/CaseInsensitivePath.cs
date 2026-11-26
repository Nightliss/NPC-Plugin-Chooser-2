using System.Collections.Concurrent;

namespace NPC2.Core.Services;

/// <summary>
/// Finds loose files of mod folders and the Data folder regardless of name casing: the game ignores
/// case but Linux file systems do not. Directory listings are read once and kept until `Clear` (each patch run),
/// so a lookup is a stat on the exact spelling, then dictionary hits per segment. A missing or unreadable directory is not cached.
/// Not for paths this app creates.
/// </summary>
public static class CaseInsensitivePath
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> Listings =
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

    /// <summary>The real on-disk path of an existing file or directory, or null.</summary>
    public static string? Resolve(string root, string relativePath)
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
            if (File.Exists(exact) || Directory.Exists(exact))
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

            return IsInside(root, current) ? current : null;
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

    public static string? ResolveFile(string root, string relativePath)
    {
        string? path = Resolve(root, relativePath);
        return path != null && File.Exists(path) ? path : null;
    }

    public static string? ResolveDirectory(string root, string relativePath)
    {
        string? path = Resolve(root, relativePath);
        return path != null && Directory.Exists(path) ? path : null;
    }

    /// <summary>The real path when it exists, else the plain combination, for fixed paths the code itself names; throws on an unsafe one. Data-driven paths use <see cref="Resolve"/> and <see cref="GamePath.Combine"/>.</summary>
    public static string ResolveOrCombine(string root, string relativePath)
        => Resolve(root, relativePath) ?? GamePath.Combine(root, relativePath)
           ?? throw new ArgumentException($"Unsafe path '{relativePath}'.", nameof(relativePath));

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
        if (Listings.TryGetValue(directory, out Dictionary<string, string>? cached))
        {
            return cached;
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
            if (!names.TryAdd(name, name))
            {
                duplicates.Add($"'{names[name]}' and '{name}'");
            }
        }

        if (!ReferenceEquals(Listings.GetOrAdd(directory, names), names))
        {
            return Listings[directory];
        }

        foreach (string pair in duplicates)
        {
            Warn?.Invoke($"'{directory}' holds {pair}, which differ only by case; the first is used.");
        }

        return names;
    }
}
