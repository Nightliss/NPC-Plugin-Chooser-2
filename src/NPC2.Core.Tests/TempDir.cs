namespace NPC2.Core.Tests;

internal sealed class TempDir : IDisposable
{
    public string Path { get; }

    public TempDir(string? label = null)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NPC2.Tests", (label ?? "t") + "_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Combine(params string[] parts)
    {
        string full = System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());
        string? parent = System.IO.Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        return full;
    }

    public string WriteText(string relative, string contents)
    {
        string full = Combine(relative);
        File.WriteAllText(full, contents);
        return full;
    }

    public string Dir(string relative)
    {
        string full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(full);
        return full;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
