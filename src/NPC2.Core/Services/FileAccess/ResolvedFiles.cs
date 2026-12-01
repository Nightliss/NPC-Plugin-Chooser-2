using Microsoft.Win32.SafeHandles;

namespace NPC2.Core.Services;

/// <summary>Absolute paths a resolver or Mutagen already returned.</summary>
public static class ResolvedFiles
{
    public static bool DirectoryExists(string? path) => Directory.Exists(path);
    public static IEnumerable<string> EnumerateFileSystemEntries(string path) => Directory.EnumerateFileSystemEntries(path);
    public static bool FileExists(string? path) => File.Exists(path);
    public static DirectoryInfo GetDirectoryInfo(string path) => new DirectoryInfo(path);
    public static FileInfo GetFileInfo(string path) => new FileInfo(path);
    public static DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);
    public static SafeFileHandle OpenHandle(string path, FileMode mode, FileAccess access, FileShare share) => File.OpenHandle(path, mode, access, share);
    public static FileStream OpenRead(string path) => File.OpenRead(path);
    public static FileStream OpenStream(string path, FileMode mode, FileAccess access, FileShare share) => new FileStream(path, mode, access, share);
    public static string[] ReadAllLines(string path) => File.ReadAllLines(path);
    public static Task<string[]> ReadAllLinesAsync(string path, CancellationToken cancellationToken = default) => File.ReadAllLinesAsync(path, cancellationToken);
    public static string ReadAllText(string path) => File.ReadAllText(path);
}
