using System.IO.Enumeration;

namespace NPC2.Core.Services;

public static class ModFolderScan
{
    /// <summary>Recursive file listing that does not descend into symlinked directories (a link loop would never end) and skips
    /// unreadable ones. The root may itself be a symlink; symlinked files are listed. Call on an existing directory.</summary>
    public static IEnumerable<string> EnumerateFiles(string root, string pattern = "*", bool ignoreCase = false)
    {
        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
            MatchType = MatchType.Win32,
        };

        return new FileSystemEnumerable<string>(root, static (ref FileSystemEntry entry) => entry.ToFullPath(), options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                !entry.IsDirectory && FileSystemName.MatchesSimpleExpression(pattern, entry.FileName, ignoreCase),
            ShouldRecursePredicate = static (ref FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
        };
    }
}
