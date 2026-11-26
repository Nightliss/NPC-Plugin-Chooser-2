using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

[Collection("CaseInsensitivePath")]
public sealed class LooseFileAccessTests : IDisposable
{
    private const string FaceMeshGamePath = @"meshes\actors\character\facegendata\facegeom\foo.esp\0001a2b3.nif";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"Npc2Loose_{Guid.NewGuid():N}");
    private readonly string _data;
    private readonly string _mod;
    private readonly string _linkedMod;
    private readonly string _faceMesh;
    private readonly string _linkedTexture;

    public LooseFileAccessTests()
    {
        _data = Path.Combine(_root, "Data");
        _mod = Path.Combine(_root, "mods", "RealMod");
        string store = Path.Combine(_root, "store", "LinkedMod");
        _linkedMod = Path.Combine(_root, "mods", "LinkedMod");

        _faceMesh = Touch(_data, "Meshes", "Actors", "Character", "FaceGenData", "FaceGeom", "Foo.esp", "0001A2B3.nif");
        Touch(_mod, "textures", "Actors", "Character", "FaceGenData", "FaceTint", "Foo.esp", "0001A2B3.DDS");
        _linkedTexture = Touch(store, "TEXTURES", "Armor", "Iron.dds");
        Directory.CreateSymbolicLink(_linkedMod, store);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Touch(string root, params string[] segments)
    {
        string path = Path.Combine(new[] { root }.Concat(segments).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void BackslashGamePathResolvesToTheMixedCaseFileOnDisk()
    {
        CaseInsensitivePath.ResolveFile(_data, FaceMeshGamePath).Should().Be(_faceMesh);
    }

    [Fact]
    public void LeadingBackslashWithForwardSlashesResolvesTheSameFile()
    {
        CaseInsensitivePath.ResolveFile(_data, @"\" + FaceMeshGamePath.Replace('\\', '/')).Should().Be(_faceMesh);
    }

    [Fact]
    public void DifferentlyCasedRequestFindsTheFile()
    {
        CaseInsensitivePath.ResolveFile(_data, FaceMeshGamePath.ToUpperInvariant()).Should().Be(_faceMesh);
    }

    [Fact]
    public void MissingFileOrDirectoryReturnsNull()
    {
        CaseInsensitivePath.ResolveFile(_data, @"meshes\actors\nothing.nif").Should().BeNull();
        CaseInsensitivePath.ResolveFile(_data, @"sounds\nothing.wav").Should().BeNull();
        CaseInsensitivePath.ResolveFile(Path.Combine(_root, "absent"), "a.nif").Should().BeNull();
        CaseInsensitivePath.ResolveFile(_data, "meshes").Should().BeNull();
    }

    [Fact]
    public void ResolveDirectoryFindsDirectoriesAndRejectsFiles()
    {
        CaseInsensitivePath.ResolveDirectory(_data, @"MESHES\ACTORS").Should().Be(Path.Combine(_data, "Meshes", "Actors"));
        CaseInsensitivePath.ResolveDirectory(_data, FaceMeshGamePath).Should().BeNull();
    }

    [Fact]
    public void SymlinkedModFolderIsFollowed()
    {
        CaseInsensitivePath.ResolveFile(_linkedMod, @"textures\armor\iron.dds")
            .Should().Be(Path.Combine(_linkedMod, "TEXTURES", "Armor", "Iron.dds"));
        File.Exists(CaseInsensitivePath.ResolveFile(_linkedMod, @"textures\armor\iron.dds")!).Should().BeTrue();
        _linkedTexture.Should().NotBeNull();
    }

    [Fact]
    public void DirectoryListingSeesFilesCreatedBeforeItsFirstLookup()
    {
        string late = Touch(_mod, "Meshes", "Late", "Thing.NIF");

        CaseInsensitivePath.ResolveFile(_mod, @"meshes\late\thing.nif").Should().Be(late);
    }

    [Fact]
    public void ExactSpellingStillFindsFilesCreatedAfterTheDirectoryWasCached()
    {
        CaseInsensitivePath.ResolveFile(_mod, @"textures\missing.dds").Should().BeNull();
        string created = Touch(_mod, "textures", "missing.dds");

        CaseInsensitivePath.ResolveFile(_mod, @"textures\missing.dds").Should().Be(created);
    }

    [Fact]
    public void ResolveOrCombineFallsBackToADiskPathForMissingFiles()
    {
        CaseInsensitivePath.ResolveOrCombine(_data, @"meshes\none.nif")
            .Should().Be(Path.Combine(_data, "meshes", "none.nif"));
    }

    [Fact]
    public void ParallelLookupsAgree()
    {
        string?[] results = new string?[200];
        Parallel.For(0, results.Length, i => results[i] = CaseInsensitivePath.ResolveFile(_data, FaceMeshGamePath.ToUpperInvariant()));

        results.Should().OnlyContain(r => r == _faceMesh);
    }

    [Fact]
    public void GamePathBecomesAHostRelativePathWithoutLeadingSeparator()
    {
        GamePath.ToDiskRelative(@"\meshes\a/b\c.nif")
            .Should().Be(string.Join(Path.DirectorySeparatorChar, "meshes", "a", "b", "c.nif"));
    }

    [Fact]
    public void FaceGenSubPathsStayLowercaseGamePathsThatConvertToDiskPaths()
    {
        (string mesh, string tex) = Auxilliary.GetFaceGenSubPathStrings(FormKey.Factory("0001A2:Foo.esp"));

        mesh.Should().Be(@"actors\character\facegendata\facegeom\foo.esp\000001a2.nif");
        tex.Should().Be(@"actors\character\facegendata\facetint\foo.esp\000001a2.dds");
        GamePath.ToDiskRelative(mesh).Should().NotContain("\\");
    }

    [Fact]
    public void RegularizedFaceGenSubPathsCarryTheTypeFolder()
    {
        (string mesh, string tex) = Auxilliary.GetFaceGenSubPathStrings(FormKey.Factory("0001A2:Foo.esp"), regularized: true);

        mesh.Should().Be(@"meshes\actors\character\facegendata\facegeom\foo.esp\000001a2.nif");
        tex.Should().Be(@"textures\actors\character\facegendata\facetint\foo.esp\000001a2.dds");
    }

    [Fact]
    public void TopFolderByExtensionKeepsBackslashGamePaths()
    {
        Auxilliary.AddTopFolderByExtension(@"foo\bar.dds").Should().Be(@"Textures\foo\bar.dds");
        Auxilliary.AddTopFolderByExtension(@"foo\bar.nif").Should().Be(@"Meshes\foo\bar.nif");
    }

    [Fact]
    public void IsolationPrefixGoesUnderTheAssetTypeRootAsBackslashGamePath()
    {
        AssetHandler.InsertIsolationPrefix(@"meshes\clothes\x.nif", "Mod").Should().Be(@"meshes\NPC2\Mod\clothes\x.nif");
        AssetHandler.InsertIsolationPrefix("loose.nif", "Mod").Should().Be(@"NPC2\Mod\loose.nif");
    }

    [Fact]
    public void LooseFaceGenDiscoveryFindsMixedCaseFoldersAndExtensions()
    {
        HashSet<string> files = FaceGenDiscovery.EnumerateLooseFaceGen(_mod);

        files.Should().ContainSingle().Which.Should()
            .BeEquivalentTo("textures/Actors/Character/FaceGenData/FaceTint/Foo.esp/0001A2B3.DDS");
    }

    [Fact]
    public void ContainingSubdirectoriesMatchBackslashRelativePathsRegardlessOfCase()
    {
        string[] found = AssetHandler.GetContainingSubdirectories(Path.Combine(_root, "mods"), @"textures\armor\iron.dds");

        found.Should().ContainSingle().Which.Should().Be(_linkedMod);
    }

    [Theory]
    [InlineData(@"meshes\..\..\x.nif")]
    [InlineData("../x.nif")]
    [InlineData(@"meshes\.\x.nif")]
    [InlineData("/etc/passwd")]
    [InlineData(@"C:\x")]
    [InlineData(@"\\server\x")]
    public void PathsThatCouldLeaveTheRootAreRejected(string gamePath)
    {
        GamePath.ToDiskRelative(gamePath).Should().BeNull();
        GamePath.Combine(_data, gamePath).Should().BeNull();
        CaseInsensitivePath.Resolve(_data, gamePath).Should().BeNull();
        CaseInsensitivePath.ResolveFile(_data, gamePath).Should().BeNull();
        FluentActions.Invoking(() => CaseInsensitivePath.ResolveOrCombine(_data, gamePath)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ResolveRefusesAnExistingFileOutsideTheRoot()
    {
        string outside = Touch(_root, "outside.txt");

        CaseInsensitivePath.ResolveFile(_mod, @"..\..\outside.txt").Should().BeNull();
        File.Exists(outside).Should().BeTrue();
    }

    [Fact]
    public void NormalizeGivesBackslashesWithoutLeadingSeparator()
    {
        GamePath.Normalize("/meshes/a\\b.nif").Should().Be(@"meshes\a\b.nif");
    }

    [Fact]
    public void DirectoryCreatedAfterAMissingLookupIsFound()
    {
        string lateRoot = Path.Combine(_root, "lateMod");
        CaseInsensitivePath.ResolveFile(lateRoot, @"textures\thing.dds").Should().BeNull();

        string created = Touch(lateRoot, "Textures", "Thing.dds");

        CaseInsensitivePath.ResolveFile(lateRoot, @"textures\thing.dds").Should().Be(created);
    }

    [Fact]
    public void EntriesDifferingOnlyByCaseResolveToTheOrdinalFirstAndWarnOnce()
    {
        string upper = Touch(_mod, "dup", "Same.nif");
        Touch(_mod, "dup", "same.NIF");
        List<string> warnings = new();
        CaseInsensitivePath.Warn = warnings.Add;
        try
        {
            CaseInsensitivePath.ResolveFile(_mod, @"dup\SAME.nif").Should().Be(upper);
            CaseInsensitivePath.ResolveFile(_mod, @"dup\SAME.nif").Should().Be(upper);
        }
        finally
        {
            CaseInsensitivePath.Warn = null;
        }

        warnings.Should().ContainSingle().Which.Should().Contain("Same.nif").And.Contain("same.NIF");
    }
}
