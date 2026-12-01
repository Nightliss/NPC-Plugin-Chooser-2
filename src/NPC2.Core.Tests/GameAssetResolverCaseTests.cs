using FluentAssertions;
using NPC2.Core.Services;
using SkyRender;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class GameAssetResolverCaseTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"Npc2ResolverCase_{Guid.NewGuid():N}");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] segments)
    {
        string path = Path.Combine(new[] { _root }.Concat(segments).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    private static GameAssetResolver MakeResolver(string data) => new(new FakeDataFolder(data), new FakeBsaProvider(),
        new RenderLogGate(), new NifFixtures.NullRenderLogger())
    { LooseFileLocator = CaseInsensitivePath.ResolveFile };

    [Fact]
    public void FindsDataFolderFilesBelowSymlinkedAliasesWithAnyCasing()
    {
        string data = Path.Combine(_root, "Data");
        Touch("Data", "MESHES", "BosmerAvenger", "f", "BosmerAVBootsf_1.nif");
        Touch("Data", "Textures", "Actors", "Foo.dds");
        Directory.CreateSymbolicLink(Path.Combine(data, "meshes"), "MESHES");
        Directory.CreateSymbolicLink(Path.Combine(data, "textures"), "Textures");
        GameAssetResolver resolver = MakeResolver(data);

        resolver.ResolveAssetSource(@"meshes\bosmeravenger\f\bosmeravbootsf_1.nif").ResolvedDiskPath.Should().NotBeNull();
        resolver.ResolveAssetSource(@"textures\actors\foo.dds").ResolvedDiskPath.Should().NotBeNull();
    }

    [Fact]
    public void FindsModFolderFilesWithAnyCasing()
    {
        string data = Path.Combine(_root, "Data");
        Directory.CreateDirectory(data);
        string mod = Path.Combine(_root, "mods", "Mod");
        Touch("mods", "Mod", "Textures", "Armor", "Iron.dds");
        GameAssetResolver resolver = MakeResolver(data);

        using IDisposable scopes = resolver.PushScopes(
            new List<RenderScope> { new(data, Array.Empty<string>()), new(mod, Array.Empty<string>()) }, folders: null,
            vanillaLooseOverridesBsa: true, vanillaLooseOverridesModLoose: false, allowLoadOrderFallback: true);
        resolver.ResolveAssetSource(@"textures\armor\iron.dds").ResolvedDiskPath.Should().NotBeNull();
    }

    private sealed class FakeDataFolder : IDataFolderProvider
    {
        public FakeDataFolder(string path) { DataFolderPath = path; }
        public string DataFolderPath { get; }
        public object? CurrentLoadOrderToken => null;
    }

    private sealed class FakeBsaProvider : IBsaArchiveProvider
    {
        public void EnsureAllArchivesOpened() { }
        public bool TryLocateInBsa(string subpath, out string? containingBsaPath)
        { containingBsaPath = null; return false; }
        public bool TryLocateInScopedBsa(string subpath, string folderPath,
            IReadOnlyList<string> modKeyFileNames, out string? containingBsaPath)
        { containingBsaPath = null; return false; }
        public bool TryExtractToDisk(string containingBsaPath, string subpath, string destPath, out string? error)
        { error = "fake"; return false; }
    }
}
