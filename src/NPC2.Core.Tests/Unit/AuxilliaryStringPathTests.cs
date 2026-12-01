using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Pure static string/path helpers on <see cref="Auxilliary"/>: mojibake repair,
/// file-name sanitisation, FaceGen sub-path formatting, path regularisation,
/// type-folder prefixing, folder normalisation/root containment, and the
/// plugin-extension set. All of these are deterministic, env-free, and disk-free
/// (the few that touch <see cref="Path"/> only do string math, not the filesystem),
/// so they run offline with no game installed.
///
/// NOTE: env/disk-dependent members of Auxilliary (FormKeyToFormIDString,
/// TryFormKeyToFormIDString, GetModKeysInDirectory, IsValidAppearanceRace,
/// TemplateChainTerminatesInLeveledNpc, the asset-link collectors, the
/// race-cache load/save, OpenFolder/OpenUrl, ParseMetaIni, FindExistingCachedImage,
/// and the file-hash helpers) are not covered here: they require a live link cache /
/// environment, a process shell, or real files outside the deterministic string surface.
/// </summary>
public class AuxilliaryStringPathTests
{
    // ---------------------------------------------------------------------
    // FixMojibake
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void FixMojibakeNullOrEmptyReturnsInputUnchanged(string? input)
    {
        // Null/empty short-circuits before any conversion is attempted.
        Auxilliary.FixMojibake(input!).Should().Be(input);
    }

    [Fact]
    public void FixMojibakePlainAsciiIsUnchanged()
    {
        // ASCII round-trips identically through Windows-1252 -> UTF-8, so the
        // "candidate != input" guard keeps the original.
        Auxilliary.FixMojibake("Lydia").Should().Be("Lydia");
    }

    [Fact]
    public void FixMojibakeRepairsClassicLatin1Mojibake()
    {
        // "é" encoded as UTF-8 (0xC3 0xA9) then misread as Windows-1252 yields "Ã©".
        // Re-encoding "Ã©" as Windows-1252 gives back [0xC3,0xA9], decoded as UTF-8 -> "é".
        Auxilliary.FixMojibake("Ã©").Should().Be("é");
    }

    [Fact]
    public void FixMojibakeAlreadyDecodedNonLatinScriptIsLeftAlone()
    {
        // Contains CJK (already decoded correctly) -> early return, no round-trip.
        const string Cjk = "ドラゴン";
        Auxilliary.FixMojibake(Cjk).Should().Be(Cjk);
    }

    [Fact]
    public void FixMojibakeCyrillicTextIsLeftAlone()
    {
        const string Cyr = "Драугр";
        Auxilliary.FixMojibake(Cyr).Should().Be(Cyr);
    }

    // ---------------------------------------------------------------------
    // MakeStringPathSafe
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MakeStringPathSafeNullOrWhitespaceReturnsEmpty(string? input)
    {
        Auxilliary.MakeStringPathSafe(input!).Should().BeEmpty();
    }

    [Fact]
    public void MakeStringPathSafeCleanNameIsUnchanged()
    {
        Auxilliary.MakeStringPathSafe("Bijin Warmaidens").Should().Be("Bijin Warmaidens");
    }

    [Fact]
    public void MakeStringPathSafeReplacesInvalidFileNameCharsWithUnderscore()
    {
        string result = Auxilliary.MakeStringPathSafe("a/b\0c");
        result.Should().Be("a_b_c");
    }

    [Fact]
    public void MakeStringPathSafePreservesLengthOneToOnePerChar()
    {
        // Replacement is char-for-char, so output length matches input length.
        const string Input = "x?y*z";
        Auxilliary.MakeStringPathSafe(Input).Length.Should().Be(Input.Length);
    }

    // ---------------------------------------------------------------------
    // GetFaceGenSubPathStrings
    // ---------------------------------------------------------------------

    [Fact]
    public void GetFaceGenSubPathStringsFormatsEightHexLowercasePaths()
    {
        var fk = FormKey.Factory("01A696:Skyrim.esm");
        (string? mesh, string? tex) = Auxilliary.GetFaceGenSubPathStrings(fk);

        mesh.Should().Be(@"actors\character\facegendata\facegeom\skyrim.esm\0001a696.nif");
        tex.Should().Be(@"actors\character\facegendata\facetint\skyrim.esm\0001a696.dds");
    }

    [Fact]
    public void GetFaceGenSubPathStringsZeroPadsAndLowercasesId()
    {
        // Small ID must be zero-padded to 8 hex digits and the whole path lowercased.
        var fk = FormKey.Factory("000007:Dawnguard.esm");
        (string? mesh, string? tex) = Auxilliary.GetFaceGenSubPathStrings(fk);

        mesh.Should().Be(@"actors\character\facegendata\facegeom\dawnguard.esm\00000007.nif");
        tex.Should().Be(@"actors\character\facegendata\facetint\dawnguard.esm\00000007.dds");
    }

    [Fact]
    public void GetFaceGenSubPathStringsRegularizedStripsKnownTypeFoldersStillLowercase()
    {
        // With regularized=true the paths are passed through TryRegularizePath.
        // The input already starts with "actors\..." (no "data" prefix, .nif/.dds
        // extension) so the type folder is inferred and prepended (meshes\ / textures\),
        // and the final result is lowercased.
        var fk = FormKey.Factory("01A696:Skyrim.esm");
        (string? mesh, string? tex) = Auxilliary.GetFaceGenSubPathStrings(fk, regularized: true);

        mesh.Should().Be(@"meshes\actors\character\facegendata\facegeom\skyrim.esm\0001a696.nif");
        tex.Should().Be(@"textures\actors\character\facegendata\facetint\skyrim.esm\0001a696.dds");
    }

    // ---------------------------------------------------------------------
    // TryRegularizePath
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryRegularizePathNullOrWhitespaceReturnsFalseAndEmpty(string? input)
    {
        bool ok = Auxilliary.TryRegularizePath(input, out string? result);
        ok.Should().BeFalse();
        result.Should().BeEmpty();
    }

    [Fact]
    public void TryRegularizePathStripsDataPrefix()
    {
        bool ok = Auxilliary.TryRegularizePath(@"C:\Games\Skyrim\Data\textures\foo\bar.dds", out string? result);
        ok.Should().BeTrue();
        result.Should().Be(@"textures\foo\bar.dds");
    }

    [Fact]
    public void TryRegularizePathDataPrefixIsCaseInsensitive()
    {
        bool ok = Auxilliary.TryRegularizePath(@"X:\modlist\DATA\meshes\actors\x.nif", out string? result);
        ok.Should().BeTrue();
        result.Should().Be(@"meshes\actors\x.nif");
    }

    [Fact]
    public void TryRegularizePathDataAsLastSegmentIsNotTreatedAsPrefix()
    {
        // dataIdx + 1 must be < segments.Count; a trailing "data" segment falls
        // through to extension inference instead (here .dds -> textures prepended).
        bool ok = Auxilliary.TryRegularizePath(@"foo\data.dds", out string? result);
        ok.Should().BeTrue();
        result.Should().Be(@"textures\foo\data.dds");
    }

    [Fact]
    public void TryRegularizePathBareDdsPrependsTextures()
    {
        bool ok = Auxilliary.TryRegularizePath(@"foo\bar.dds", out string? result);
        ok.Should().BeTrue();
        result.Should().Be(@"textures\foo\bar.dds");
    }

    [Theory]
    [InlineData("foo/bar.nif")]
    [InlineData("foo/bar.tri")]
    public void TryRegularizePathBareMeshExtensionsPrependMeshes(string input)
    {
        // Forward slashes are normalised to backslashes; .nif and .tri both map to meshes.
        bool ok = Auxilliary.TryRegularizePath(input, out string? result);
        ok.Should().BeTrue();
        result.Should().StartWith(@"meshes\");
        result.Should().EndWith(Path.GetExtension(input));
    }

    [Fact]
    public void TryRegularizePathAlreadyTypePrefixedLeavesPrefixSingle()
    {
        // segments[0] already equals the expected type folder -> no extra prefix added.
        bool ok = Auxilliary.TryRegularizePath(@"textures\foo\bar.dds", out string? result);
        ok.Should().BeTrue();
        result.Should().Be(@"textures\foo\bar.dds");
    }

    [Fact]
    public void TryRegularizePathAlreadyTypePrefixedIsCaseInsensitive()
    {
        bool ok = Auxilliary.TryRegularizePath(@"Meshes\foo\bar.nif", out string? result);
        ok.Should().BeTrue();
        // The original casing of the first segment is preserved (only re-joined).
        result.Should().Be(@"Meshes\foo\bar.nif");
    }

    [Fact]
    public void TryRegularizePathUnknownExtensionWithoutDataReturnsFalseNormalized()
    {
        // No "data" prefix and an unsupported extension -> cannot guarantee
        // regularization. The normalised (slash-converted, trimmed) path is echoed.
        bool ok = Auxilliary.TryRegularizePath(@"foo/bar.txt", out string? result);
        ok.Should().BeFalse();
        result.Should().Be(@"foo\bar.txt");
    }

    [Fact]
    public void TryRegularizePathDataPrefixWinsOverExtensionInference()
    {
        // When both a "data" segment and a known extension are present, the data
        // strip takes priority and the type folder is NOT prepended.
        bool ok = Auxilliary.TryRegularizePath(@"Data\sub\bar.dds", out string? result);
        ok.Should().BeTrue();
        result.Should().Be(@"sub\bar.dds");
    }

    // ---------------------------------------------------------------------
    // AddTopFolderByExtension
    // ---------------------------------------------------------------------

    [Fact]
    public void AddTopFolderByExtensionDdsWithoutTexturesPrependsTextures()
    {
        Auxilliary.AddTopFolderByExtension(@"foo\bar.dds")
            .Should().Be(@"Textures\foo\bar.dds");
    }

    [Theory]
    [InlineData(@"foo\bar.nif")]
    [InlineData(@"foo\bar.tri")]
    public void AddTopFolderByExtensionMeshExtensionsWithoutMeshesPrependMeshes(string input)
    {
        Auxilliary.AddTopFolderByExtension(input)
            .Should().Be(@"Meshes\" + input);
    }

    [Theory]
    [InlineData(@"textures\foo\bar.dds")]
    [InlineData(@"Textures\foo\bar.dds")]
    public void AddTopFolderByExtensionDdsAlreadyUnderTexturesIsUnchanged(string input)
    {
        // Prefix check is case-insensitive, so neither casing gets a second prefix.
        Auxilliary.AddTopFolderByExtension(input).Should().Be(input);
    }

    [Fact]
    public void AddTopFolderByExtensionNifAlreadyUnderMeshesIsUnchanged()
    {
        Auxilliary.AddTopFolderByExtension(@"meshes\foo\bar.nif").Should().Be(@"meshes\foo\bar.nif");
    }

    [Fact]
    public void AddTopFolderByExtensionUnknownExtensionIsUnchanged()
    {
        Auxilliary.AddTopFolderByExtension(@"foo\bar.txt").Should().Be(@"foo\bar.txt");
    }

    // ---------------------------------------------------------------------
    // NormalizeFolderForCompare
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeFolderForCompareNullOrWhitespaceReturnsEmpty(string? input)
    {
        Auxilliary.NormalizeFolderForCompare(input).Should().BeEmpty();
    }

    [Fact]
    public void NormalizeFolderForCompareTrimsTrailingSeparators()
    {
        string result = Auxilliary.NormalizeFolderForCompare("/games/skyrim/data/");
        result.Should().Be("/games/skyrim/data");
    }

    [Fact]
    public void NormalizeFolderForCompareResolvesToFullPath()
    {
        // A bare relative segment is resolved against the current directory, so the
        // result is rooted and ends with the segment.
        string result = Auxilliary.NormalizeFolderForCompare("relativeFolder");
        result.Should().Be(Path.Combine(Directory.GetCurrentDirectory(), "relativeFolder"));
    }

    // ---------------------------------------------------------------------
    // IsUnderRoot
    // ---------------------------------------------------------------------

    [Fact]
    public void IsUnderRootEmptyRootReturnsFalse()
    {
        Auxilliary.IsUnderRoot("/anything", "").Should().BeFalse();
    }

    [Fact]
    public void IsUnderRootExactMatchReturnsTrue()
    {
        Auxilliary.IsUnderRoot("/Games/Foo", "/Games/Foo").Should().BeTrue();
    }

    [Fact]
    public void IsUnderRootExactMatchIsCaseInsensitive()
    {
        Auxilliary.IsUnderRoot("/GAMES/foo", "/games/FOO").Should().BeTrue();
    }

    [Fact]
    public void IsUnderRootDescendantPathReturnsTrue()
    {
        Auxilliary.IsUnderRoot("/Games/Foo/textures/x.dds", "/Games/Foo").Should().BeTrue();
    }

    [Fact]
    public void IsUnderRootSiblingWithSharedPrefixIsNotUnderRoot()
    {
        // "FooBar" must NOT be considered under "Foo": the separator-aware check
        // requires a directory boundary after the root, not a bare string prefix.
        Auxilliary.IsUnderRoot("/Games/FooBar", "/Games/Foo").Should().BeFalse();
    }

    [Fact]
    public void IsUnderRootCandidateIsParentOfRootReturnsFalse()
    {
        Auxilliary.IsUnderRoot("/Games", "/Games/Foo").Should().BeFalse();
    }

    [Fact]
    public void IsUnderRootRoundTripWithNormalizeForCompare()
    {
        // Exercise the intended pairing: both args produced by NormalizeFolderForCompare.
        string root = Auxilliary.NormalizeFolderForCompare("/Games/Foo/");
        string candidate = Auxilliary.NormalizeFolderForCompare("/Games/Foo/sub/");
        Auxilliary.IsUnderRoot(candidate, root).Should().BeTrue();
    }

    private static readonly string[] Expectation = new[] { ".esp", ".esm", ".esl" };

    // ---------------------------------------------------------------------
    // ValidPluginExtensions
    // ---------------------------------------------------------------------


    [Theory]
    [InlineData(".ESP")]
    [InlineData(".Esm")]
    [InlineData(".eSl")]
    public void ValidPluginExtensionsIsCaseInsensitive(string ext)
    {
        // Built with StringComparer.OrdinalIgnoreCase.
        Auxilliary.ValidPluginExtensions.Contains(ext).Should().BeTrue();
    }

    [Theory]
    [InlineData("esp")]   // missing leading dot
    [InlineData(".bsa")]
    [InlineData(".nif")]
    public void ValidPluginExtensionsRejectsNonPluginExtensions(string ext)
    {
        Auxilliary.ValidPluginExtensions.Contains(ext).Should().BeFalse();
    }

    // ---------------------------------------------------------------------
    // Gender enum (declared alongside Auxilliary)
    // ---------------------------------------------------------------------


    // ---------------------------------------------------------------------
    // IsFaceGenPath (base-game-overwrite protection exemption)
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(@"meshes\actors\character\facegendata\facegeom\Skyrim.esm\0001A696.nif")]
    [InlineData(@"textures\actors\character\facegendata\facetint\Skyrim.esm\0001A696.dds")]
    [InlineData("meshes/actors/character/facegendata/facegeom/Skyrim.esm/0001A696.nif")] // forward slashes
    [InlineData(@"MESHES\ACTORS\CHARACTER\FACEGENDATA\FACEGEOM\Skyrim.esm\0001A696.NIF")] // case
    [InlineData(@"\meshes\actors\character\facegendata\facegeom\Skyrim.esm\0001A696.nif")] // leading separator
    public void IsFaceGenPathFaceGenTreesReturnsTrue(string path)
    {
        Auxilliary.IsFaceGenPath(path).Should().BeTrue();
    }

    [Theory]
    [InlineData(@"textures\actors\character\female\femalebody_1.dds")] // the Cathedral HMB case
    [InlineData(@"meshes\actors\character\character assets\femalebody_1.nif")]
    [InlineData(@"textures\actors\character\eyes\eyebrown.dds")]
    [InlineData(@"meshes\armor\iron\ironarmor_1.nif")]
    [InlineData(@"facegendata\facegeom\Skyrim.esm\0001A696.nif")] // missing meshes\ prefix — not the output tree
    [InlineData("")]
    [InlineData(null)]
    public void IsFaceGenPathNonFaceGenPathsReturnsFalse(string? path)
    {
        Auxilliary.IsFaceGenPath(path).Should().BeFalse();
    }

    [Fact]
    public void IsFaceGenPathMatchesBothOutputsOfGetFaceGenSubPathStrings()
    {
        // The regularized (data-relative) FaceGen paths the pipeline actually copies must
        // always be classified as FaceGen, or overwrite protection would block them.
        var npc = FormKey.Factory("01A696:Skyrim.esm");
        (string? meshPath, string? texPath) = Auxilliary.GetFaceGenSubPathStrings(npc, regularized: true);

        Auxilliary.IsFaceGenPath(meshPath).Should().BeTrue();
        Auxilliary.IsFaceGenPath(texPath).Should().BeTrue();
    }
}
