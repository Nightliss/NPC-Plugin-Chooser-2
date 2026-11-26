namespace NPC2.Core.Services;

public static class GamePath
{
    private static readonly char[] Separators = { '\\', '/' };

    /// <summary>Canonical game form: '\' separators, no leading separator. Lexical only; not a safety check.</summary>
    public static string Normalize(string gamePath)
        => gamePath.Replace('/', '\\').TrimStart('\\');

    /// <summary>Game paths (BSA entries, plugin records, NIF texture slots) use '\' and may start with one; this is the one place
    /// they become a relative path the host file system understands. Null when the path could leave the root it will be
    /// combined with: a '.' or '..' segment, a '/' or UNC start, a drive prefix or a NUL. Callers flag the asset and skip it.</summary>
    public static string? ToDiskRelative(string gamePath)
    {
        if (gamePath.Contains('\0')
            || gamePath.StartsWith('/')
            || gamePath.StartsWith(@"\\", StringComparison.Ordinal)
            || (gamePath.Length >= 2 && char.IsAsciiLetter(gamePath[0]) && gamePath[1] == ':'))
        {
            return null;
        }

        string[] segments = gamePath.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(s => s is "." or "..") ? null : string.Join(Path.DirectorySeparatorChar, segments);
    }

    public static string? Combine(string root, string gamePath)
    {
        string? relative = ToDiskRelative(gamePath);
        return relative == null ? null : Path.Combine(root, relative);
    }
}
