using System.IO.Enumeration;

namespace NPC2.Core.Services;

public static class ModFolderScan
{
    /// <summary>File listing that follows symlinked directories but lists each real directory once, so a link loop ends and case-alias twins
    /// (<c>meshes</c> and <c>Meshes</c> pointing at <c>MESHES</c>) are not listed twice; real directories claim a path before links.
    /// Unreadable directories are skipped and symlinked files are listed. Call on an existing directory.</summary>
    public static IEnumerable<string> EnumerateFiles(string root, string pattern = "*", bool ignoreCase = false, bool recursive = true)
    {
        HashSet<string> visited = new(StringComparer.Ordinal);
        Queue<(string Path, string RealPath)> pending = new();
        pending.Enqueue((root, RealPath(new DirectoryInfo(root))));
        visited.Add(pending.Peek().RealPath);
        EnumerationOptions options = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

        while (pending.Count > 0)
        {
            (string directory, string realDirectory) = pending.Dequeue();
            List<(string Name, bool IsLink)> subdirectories = new();
            foreach (FileSystemInfo entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
            {
                if (entry is DirectoryInfo dir)
                {
                    subdirectories.Add((dir.Name, dir.LinkTarget != null));
                }
                else if (FileSystemName.MatchesSimpleExpression(pattern, entry.Name, ignoreCase))
                {
                    yield return entry.FullName;
                }
            }

            if (!recursive)
            {
                continue;
            }

            foreach ((string name, bool isLink) in subdirectories.OrderBy(d => d.IsLink))
            {
                string path = Path.Combine(directory, name);
                string real = isLink ? RealPath(new DirectoryInfo(path)) : Path.Combine(realDirectory, name);
                if (Directory.Exists(real) && visited.Add(real))
                {
                    pending.Enqueue((path, real));
                }
            }
        }
    }

    private static string RealPath(DirectoryInfo directory)
        => directory.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? directory.FullName;
}
