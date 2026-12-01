using System.Text;

namespace NPC2.Core.Services;

/// <summary>App state under AppData: settings, caches, diagnostics, temp, generated images.</summary>
public static class AppFiles
{
    public static void AppendAllText(string path, string contents) => File.AppendAllText(path, contents);
    public static void Copy(string sourceFileName, string destFileName) => File.Copy(sourceFileName, destFileName);
    public static void Copy(string sourceFileName, string destFileName, bool overwrite) => File.Copy(sourceFileName, destFileName, overwrite);
    public static FileStream Create(string path) => File.Create(path);
    public static DirectoryInfo CreateDirectory(string path) => Directory.CreateDirectory(path);
    public static void DeleteDirectory(string path) => Directory.Delete(path);
    public static void DeleteDirectory(string path, bool recursive) => Directory.Delete(path, recursive);
    public static void DeleteFile(string path) => File.Delete(path);
    public static bool DirectoryExists(string? path) => Directory.Exists(path);
    public static IEnumerable<string> EnumerateDirectories(string path) => Directory.EnumerateDirectories(path);
    public static IEnumerable<string> EnumerateFileSystemEntries(string path) => Directory.EnumerateFileSystemEntries(path);
    public static IEnumerable<string> EnumerateFiles(string path) => Directory.EnumerateFiles(path);
    public static IEnumerable<string> EnumerateFiles(string path, string searchPattern) => Directory.EnumerateFiles(path, searchPattern);
    public static IEnumerable<string> EnumerateFiles(string path, string searchPattern, SearchOption searchOption) => Directory.EnumerateFiles(path, searchPattern, searchOption);
    public static bool FileExists(string? path) => File.Exists(path);
    public static DirectoryInfo GetDirectoryInfo(string path) => new DirectoryInfo(path);
    public static FileInfo GetFileInfo(string path) => new FileInfo(path);
    public static void Move(string sourceFileName, string destFileName) => File.Move(sourceFileName, destFileName);
    public static void Move(string sourceFileName, string destFileName, bool overwrite) => File.Move(sourceFileName, destFileName, overwrite);
    public static FileStream OpenRead(string path) => File.OpenRead(path);
    public static FileStream OpenStream(string path, FileMode mode, FileAccess access, FileShare share) => new FileStream(path, mode, access, share);
    public static FileStream OpenStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options) => new FileStream(path, mode, access, share, bufferSize, options);
    public static byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);
    public static string[] ReadAllLines(string path) => File.ReadAllLines(path);
    public static string ReadAllText(string path) => File.ReadAllText(path);
    public static Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) => File.ReadAllTextAsync(path, cancellationToken);
    public static IEnumerable<string> ReadLines(string path) => File.ReadLines(path);
    public static void Replace(string sourceFileName, string destinationFileName, string? destinationBackupFileName, bool ignoreMetadataErrors) => File.Replace(sourceFileName, destinationFileName, destinationBackupFileName, ignoreMetadataErrors);
    public static Task WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken = default) => File.WriteAllBytesAsync(path, bytes, cancellationToken);
    public static void WriteAllLines(string path, IEnumerable<string> contents) => File.WriteAllLines(path, contents);
    public static void WriteAllText(string path, string contents) => File.WriteAllText(path, contents);
    public static void WriteAllText(string path, string contents, Encoding encoding) => File.WriteAllText(path, contents, encoding);
    public static Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default) => File.WriteAllTextAsync(path, contents, cancellationToken);
}
