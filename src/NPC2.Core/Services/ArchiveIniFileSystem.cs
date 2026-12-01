using System.IO.Abstractions;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins.Binary.Parameters;
using Mutagen.Bethesda.Plugins.Meta;
using Noggog;

namespace NPC2.Core.Services;

/// <summary>Mutagen reads the archive list from the game's Skyrim.ini under Documents/My Games and takes no INI parameter, so this file system serves the configured INI (or the vanilla list) for that one path.</summary>
public static class ArchiveIniFileSystem
{
    private static readonly object Pass = new();

    public static BinaryReadParameters ReadParameters(IFileSystem fileSystem) => new() { FileSystem = fileSystem };

    public static IFileSystem Create(GameRelease release, string? skyrimIni)
    {
        var constants = GameConstants.Get(release);
        string text = "[Archive]\nsResourceArchiveList=" + string.Join(", ", ArchiveIniListings.Vanilla(release) ?? Array.Empty<string>()) + "\n";
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        string[] lines = text.TrimEnd('\n').Split('\n');
        IFileSystem inner = IFileSystemExt.GetOrDefault(null);

        bool Own(object? argument) => argument is string path && IsOwnIni(constants, path);
        FileSystemStream Stream(string path) => new TextFileStream(bytes, path);

        object? Serve(MethodInfo method, string path)
        {
            return method.Name switch
            {
                "Exists" or "get_Exists" => true,
                "OpenRead" or "Open" => Stream(path),
                "OpenText" => new StreamReader(new MemoryStream(bytes)),
                "ReadAllText" => text,
                "ReadAllLines" => lines,
                "ReadLines" => lines,
                "ReadAllBytes" => bytes,
                _ => Pass,
            };
        }

        IFile file = Wrap(inner.File, (method, args) =>
        {
            if (!Own(args?[0]))
            {
                return Pass;
            }

            if (skyrimIni == null)
            {
                return Serve(method, (string)args![0]!);
            }

            args![0] = skyrimIni;
            return Forward(method, inner.File, args);
        });
        IFileInfoFactory infos = Wrap(inner.FileInfo, (method, args) =>
        {
            if (method.Name != "New" || !Own(args?[0]))
            {
                return Pass;
            }

            string path = (string)args![0]!;
            IFileInfo info = inner.FileInfo.New(skyrimIni ?? path);
            return skyrimIni != null ? info : Wrap(info, (m, _) => Serve(m, path));
        });
        return Wrap(inner, (method, _) => method.Name switch { "get_File" => file, "get_FileInfo" => infos, _ => Pass });
    }

    internal static bool IsOwnIni(GameConstants constants, string path)
    {
        string? folder = Path.GetDirectoryName(path);
        return string.Equals(Path.GetFileName(path), constants.IniName + ".ini", StringComparison.OrdinalIgnoreCase)
               && string.Equals(Path.GetFileName(folder), constants.MyDocumentsString, StringComparison.OrdinalIgnoreCase)
               && string.Equals(Path.GetFileName(Path.GetDirectoryName(folder)), "My Games", StringComparison.OrdinalIgnoreCase);
    }

    private static T Wrap<T>(T inner, Func<MethodInfo, object?[]?, object?> intercept) where T : class
    {
        T proxy = DispatchProxy.Create<T, Proxy>();
        ((Proxy)(object)proxy).Init(inner, intercept);
        return proxy;
    }

    private static object? Forward(MethodInfo method, object target, object?[]? args)
    {
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private class Proxy : DispatchProxy
    {
        private object _inner = null!;
        private Func<MethodInfo, object?[]?, object?> _intercept = null!;

        public void Init(object inner, Func<MethodInfo, object?[]?, object?> intercept)
        {
            _inner = inner;
            _intercept = intercept;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            object? result = _intercept(targetMethod!, args);
            return ReferenceEquals(result, Pass) ? Forward(targetMethod!, _inner, args) : result;
        }
    }

    private sealed class TextFileStream : FileSystemStream
    {
        public TextFileStream(byte[] bytes, string path)
            : base(new MemoryStream(bytes), path, false)
        {
        }
    }
}
