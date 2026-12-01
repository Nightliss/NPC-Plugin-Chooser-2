namespace NPC2.Core.Services;

/// <summary>User-chosen roots: mods, Data and mugshot folders.</summary>
public static class UserRoots
{
    public static bool DirectoryExists(string? path) => Directory.Exists(path);
    public static IEnumerable<string> EnumerateDirectories(string path) => Directory.EnumerateDirectories(path);
    public static IEnumerable<string> EnumerateDirectories(string path, string searchPattern) => Directory.EnumerateDirectories(path, searchPattern);
    public static IEnumerable<string> EnumerateFileSystemEntries(string path) => Directory.EnumerateFileSystemEntries(path);
    public static IEnumerable<string> EnumerateFiles(string path, string searchPattern, SearchOption searchOption) => Directory.EnumerateFiles(path, searchPattern, searchOption);
    public static bool FileExists(string? path) => File.Exists(path);
    public static DirectoryInfo GetDirectoryInfo(string path) => new DirectoryInfo(path);
    public static DirectoryInfo? GetParent(string path) => Directory.GetParent(path);
    public static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share) => File.Open(path, mode, access, share);
    public static string ReadAllText(string path) => File.ReadAllText(path);
    public static IEnumerable<string> ReadLines(string path) => File.ReadLines(path);
}
