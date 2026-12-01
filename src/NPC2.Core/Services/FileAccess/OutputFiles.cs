using System.Text;

namespace NPC2.Core.Services;

/// <summary>The patcher output folder and files the user chose to export to.</summary>
public static class OutputFiles
{
    public static void Copy(string sourceFileName, string destFileName, bool overwrite) => File.Copy(sourceFileName, destFileName, overwrite);
    public static FileStream Create(string path) => File.Create(path);
    public static DirectoryInfo CreateDirectory(string path) => Directory.CreateDirectory(path);
    public static void DeleteDirectory(string path, bool recursive) => Directory.Delete(path, recursive);
    public static void DeleteFile(string path) => File.Delete(path);
    public static bool DirectoryExists(string? path) => Directory.Exists(path);
    public static IEnumerable<string> EnumerateDirectories(string path) => Directory.EnumerateDirectories(path);
    public static IEnumerable<string> EnumerateFiles(string path, string searchPattern) => Directory.EnumerateFiles(path, searchPattern);
    public static bool FileExists(string? path) => File.Exists(path);
    public static DirectoryInfo GetDirectoryInfo(string path) => new DirectoryInfo(path);
    public static FileInfo GetFileInfo(string path) => new FileInfo(path);
    public static void Move(string sourceFileName, string destFileName, bool overwrite) => File.Move(sourceFileName, destFileName, overwrite);
    public static byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);
    public static string[] ReadAllLines(string path) => File.ReadAllLines(path);
    public static string ReadAllText(string path) => File.ReadAllText(path);
    public static IEnumerable<string> ReadLines(string path) => File.ReadLines(path);
    public static Task WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken = default) => File.WriteAllBytesAsync(path, bytes, cancellationToken);
    public static void WriteAllLines(string path, IEnumerable<string> contents) => File.WriteAllLines(path, contents);
    public static void WriteAllLines(string path, IEnumerable<string> contents, Encoding encoding) => File.WriteAllLines(path, contents, encoding);
    public static void WriteAllText(string path, string contents) => File.WriteAllText(path, contents);
    public static void WriteAllText(string path, string contents, Encoding encoding) => File.WriteAllText(path, contents, encoding);
    public static Task WriteAllTextAsync(string path, string contents, CancellationToken cancellationToken = default) => File.WriteAllTextAsync(path, contents, cancellationToken);
    public static Task WriteAllTextAsync(string path, string contents, Encoding encoding, CancellationToken cancellationToken = default) => File.WriteAllTextAsync(path, contents, encoding, cancellationToken);
}
