using System.Diagnostics.CodeAnalysis;
using System.Text;
using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Archives;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Tests.GoldenOutput;
using Xunit;

namespace NPC2.Core.Tests.Harness;

/// <summary>
/// Archive FaceGen discovery (<see cref="FaceGenDiscovery.GetArchiveFaceGenPaths"/> and its folder-metadata
/// probe). The contract: the result always equals what enumerating every file of the archive through Mutagen
/// yields (the original implementation, <see cref="FullEnumeration"/>); the detailed reader is consulted only
/// for archives the probe proves contain FaceGen folders, and every archive whose metadata cannot be
/// validated goes through the full reader. Archives are real BSAs written by <see cref="BsaFixtureWriter"/>.
/// </summary>
public class FaceGenDiscoveryArchiveTests
{
    private const string Geom = @"meshes\actors\character\facegendata\facegeom";
    private const string Tint = @"textures\actors\character\facegendata\facetint";

    private static readonly string[] FaceGenEntries =
    {
        $@"{Geom}\Skyrim.esm\00013BA1.nif",
        $@"{Geom}\Skyrim.esm\0001A696.nif",
        $@"{Geom}\MyMod.esp\00000D62.nif",
        $@"{Tint}\Skyrim.esm\00013BA1.dds",
    };
    private static readonly string[] ArchivePaths = new[]
        {
            @"meshes\actors\character\facegendata\readme.nif",
            @"meshes\actors\character\facegendata\facegeom_old\Skyrim.esm\00013BA1.nif",
            @"textures\actors\character\facegendata\facetint\Skyrim.esm\00013BA1.tga",
            @"meshes\actors\character\facegendatax\Skyrim.esm\00013BA1.nif",
            @"meshes\actors\character\character assets\hair.nif",
        };

    private static IEnumerable<string> UnrelatedEntries(int count = 60) =>
        Enumerable.Range(0, count).SelectMany(i => new[]
        {
            $@"meshes\armor\set{i}\cuirass.nif",
            $@"textures\armor\set{i}\cuirass.dds",
        }).Append(@"meshes\actors\character\character assets\hair.nif");

    private static IArchiveReader Open(string path) => Archive.CreateReader(GameRelease.SkyrimSE, path);

    /// <summary>The original per-archive cache: every file path, lower-cased, '/', under facegendata.</summary>
    private static HashSet<string> FullEnumeration(string path)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (IArchiveFile file in Open(path).Files)
        {
            string p = file.Path.ToLowerInvariant().Replace('\\', '/');
            if (p.StartsWith("meshes/actors/character/facegendata/", StringComparison.Ordinal) ||
                p.StartsWith("textures/actors/character/facegendata/", StringComparison.Ordinal))
            {
                result.Add(p);
            }
        }
        return result;
    }

    /// <summary>Wraps a real reader and records how discovery used it.</summary>
    private sealed class SpyReader : IArchiveReader
    {
        private readonly IArchiveReader _inner;
        public Func<string, bool>? RefuseFolder { get; init; }
        public int FilesEnumerations { get; private set; }
        public List<string> FoldersRequested { get; } = new();

        public SpyReader(IArchiveReader inner) => _inner = inner;

        public bool TryGetFolder(string path, [MaybeNullWhen(false)] out IArchiveFolder folder)
        {
            FoldersRequested.Add(path);
            if (RefuseFolder?.Invoke(path) == true)
            {
                folder = null;
                return false;
            }
            return _inner.TryGetFolder(path, out folder);
        }

        public IEnumerable<IArchiveFile> Files
        {
            get
            {
                FilesEnumerations++;
                return _inner.Files;
            }
        }
    }

    private static (HashSet<string> Paths, List<SpyReader> Opened) Discover(string path, Func<IArchiveReader, SpyReader>? wrap = null)
    {
        var opened = new List<SpyReader>();
        HashSet<string> paths = FaceGenDiscovery.GetArchiveFaceGenPaths(path, p =>
        {
            SpyReader spy = wrap?.Invoke(Open(p)) ?? new SpyReader(Open(p));
            opened.Add(spy);
            return spy;
        });
        return (paths, opened);
    }

    [Fact]
    public void FixtureWriterProducesArchivesMutagenReads()
    {
        using var dir = new TempDir(nameof(FixtureWriterProducesArchivesMutagenReads));
        string bsa = dir.Combine("Fixture.bsa");
        BsaFixtureWriter.WriteFiles(bsa, FaceGenEntries.Concat(UnrelatedEntries(3)));

        var files = Open(bsa).Files.ToList();
        files.Select(f => f.Path.Replace('/', '\\')).Should().BeEquivalentTo(FaceGenEntries.Concat(UnrelatedEntries(3)));
        Encoding.ASCII.GetString(files.First(f => f.Path.EndsWith("0001A696.nif", StringComparison.Ordinal)).GetBytes())
            .Should().Be($@"data:{Geom}\Skyrim.esm\0001A696.nif");
    }

    [Fact]
    public void ArchiveWithFaceGenReadsOnlyItsFaceGenFoldersAndMatchesFullEnumeration()
    {
        using var dir = new TempDir(nameof(ArchiveWithFaceGenReadsOnlyItsFaceGenFoldersAndMatchesFullEnumeration));
        string bsa = dir.Combine("Mixed.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries().Concat(FaceGenEntries));

        ArchiveFolderProbe probe = FaceGenDiscovery.ProbeArchiveFolders(bsa);
        probe.Outcome.Should().Be(ArchiveProbeOutcome.Present);
        probe.FaceGenFolders.Should().BeEquivalentTo(new[] { $@"{Geom}\Skyrim.esm", $@"{Geom}\MyMod.esp", $@"{Tint}\Skyrim.esm" });

        (HashSet<string>? paths, List<SpyReader>? opened) = Discover(bsa);
        paths.Should().BeEquivalentTo(FullEnumeration(bsa));
        paths.Should().HaveCount(4);
        opened.Should().ContainSingle();
        opened[0].FilesEnumerations.Should().Be(0, "only the FaceGen folders' file lists are read");
        opened[0].FoldersRequested.Should().BeEquivalentTo(probe.FaceGenFolders.Select(f => f.Replace('\\', Path.DirectorySeparatorChar)));
    }

    [Fact]
    public void ArchiveWithOnlyUnrelatedAssetsIsAbsentWithoutOpeningTheDetailedReader()
    {
        using var dir = new TempDir(nameof(ArchiveWithOnlyUnrelatedAssetsIsAbsentWithoutOpeningTheDetailedReader));
        string bsa = dir.Combine("Armor.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries());

        FaceGenDiscovery.ProbeArchiveFolders(bsa).Outcome.Should().Be(ArchiveProbeOutcome.Absent);
        (HashSet<string>? paths, List<SpyReader>? opened) = Discover(bsa);
        paths.Should().BeEmpty();
        FullEnumeration(bsa).Should().BeEmpty();
        opened.Should().BeEmpty("a proven-absent archive is never opened for detail");
    }

    [Fact]
    public void EveryFolderUnderFaceGenDataIsKeptLikeTheOriginalPrefixRule()
    {
        // The original archive cache kept everything under facegendata, not just facegeom/facetint (consumers
        // filter further). Files directly in facegendata and in sibling folders must survive unchanged.
        using var dir = new TempDir(nameof(EveryFolderUnderFaceGenDataIsKeptLikeTheOriginalPrefixRule));
        string bsa = dir.Combine("Odd.bsa");
        BsaFixtureWriter.WriteFiles(bsa, ArchivePaths);

        (HashSet<string>? paths, List<SpyReader> _) = Discover(bsa);
        paths.Should().BeEquivalentTo(FullEnumeration(bsa));
        paths.Should().HaveCount(3).And.NotContain(p => p.Contains("facegendatax"));
    }

    [Fact]
    public void SkyrimLeArchiveIsProbedConclusively()
    {
        using var dir = new TempDir(nameof(SkyrimLeArchiveIsProbedConclusively));
        string bsa = dir.Combine("Le.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5).Concat(FaceGenEntries), new() { Version = 104 });

        FaceGenDiscovery.ProbeArchiveFolders(bsa).Outcome.Should().Be(ArchiveProbeOutcome.Present);
        (HashSet<string>? paths, List<SpyReader>? opened) = Discover(bsa);
        paths.Should().BeEquivalentTo(FullEnumeration(bsa));
        opened.Single().FilesEnumerations.Should().Be(0);
    }

    [Fact]
    public void NonAsciiFolderNamesDecodeAsMutagenDoes()
    {
        using var dir = new TempDir(nameof(NonAsciiFolderNamesDecodeAsMutagenDoes));
        string bsa = dir.Combine("Accents.bsa");
        BsaFixtureWriter.WriteFiles(bsa, new[] { $@"{Geom}\Café Société.esp\00000801.nif", @"meshes\x\y.nif" });

        (HashSet<string>? paths, List<SpyReader>? opened) = Discover(bsa);
        paths.Should().BeEquivalentTo(FullEnumeration(bsa)).And.ContainSingle(p => p.Contains("café société.esp"));
        opened.Single().FilesEnumerations.Should().Be(0, "Mutagen found the folder by the probe's decoded name");
    }

    public static IEnumerable<object[]> UnusualMetadata() => new[]
    {
        new object[] { "unsupported version", new BsaFixtureWriter.Options { Version = 103 } },
        new object[] { "no folder names", new BsaFixtureWriter.Options { FolderNames = false } },
        new object[] { "no file names", new BsaFixtureWriter.Options { FileNames = false } },
        new object[] { "folder-name total disagrees", new BsaFixtureWriter.Options { FolderNameLengthSkew = 3 } },
    };

    [Theory]
    [MemberData(nameof(UnusualMetadata))]
    public void UnusualMetadataIsInconclusiveAndFallsBackToTheFullReader(string label, BsaFixtureWriter.Options options)
    {
        using var dir = new TempDir("unusual_" + label.Replace(' ', '_'));
        string bsa = dir.Combine("Unusual.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5).Concat(FaceGenEntries), options);

        FaceGenDiscovery.ProbeArchiveFolders(bsa).Outcome.Should().Be(ArchiveProbeOutcome.Inconclusive, label);

        // Whatever the full reader makes of the archive is the answer — including failing the same way.
        HashSet<string>? expected = null;
        Exception? expectedError = null;
        try { expected = FullEnumeration(bsa); } catch (Exception ex) { expectedError = ex; }

        if (expectedError != null)
        {
            Func<(HashSet<string> Paths, List<SpyReader> Opened)> act = () => Discover(bsa);
            act.Should().Throw<Exception>().Which.GetType().Should().Be(expectedError.GetType());
            return;
        }
        (HashSet<string>? paths, List<SpyReader>? opened) = Discover(bsa);
        paths.Should().BeEquivalentTo(expected!);
        opened.Single().FilesEnumerations.Should().Be(1, "the inconclusive probe hands over to the full enumeration");
    }

    [Fact]
    public void DuplicateFolderNamesAreInconclusiveAndResolvedByTheFullReader()
    {
        using var dir = new TempDir(nameof(DuplicateFolderNamesAreInconclusiveAndResolvedByTheFullReader));
        string bsa = dir.Combine("Dupes.bsa");
        byte[] D(string s) => Encoding.ASCII.GetBytes(s);
        BsaFixtureWriter.Write(bsa, new List<(string, IReadOnlyList<(string, byte[])>)>
        {
            ($@"{Geom}\Skyrim.esm", new List<(string, byte[])> { ("00013BA1.nif", D("a")) }),
            ($@"{Geom}\SKYRIM.ESM", new List<(string, byte[])> { ("0001A696.nif", D("b")) }),
        });

        FaceGenDiscovery.ProbeArchiveFolders(bsa).Outcome.Should().Be(ArchiveProbeOutcome.Inconclusive);
        (HashSet<string>? paths, List<SpyReader>? opened) = Discover(bsa);
        paths.Should().BeEquivalentTo(FullEnumeration(bsa)).And.HaveCount(2);
        opened.Single().FilesEnumerations.Should().Be(1);
    }

    [Theory]
    [InlineData("not a bsa")]
    [InlineData("truncated")]
    [InlineData("empty")]
    public void UnreadableArchivesAreInconclusiveAndKeepTheFullReadersOutcome(string kind)
    {
        using var dir = new TempDir("unreadable_" + kind.Replace(' ', '_'));
        string bsa = dir.Combine("Broken.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(10).Concat(FaceGenEntries));
        byte[] bytes = File.ReadAllBytes(bsa);
        File.WriteAllBytes(bsa, kind switch
        {
            "not a bsa" => Encoding.ASCII.GetBytes("PK\u0003\u0004 definitely a zip"),
            "truncated" => bytes[..60],
            _ => Array.Empty<byte>(),
        });

        FaceGenDiscovery.ProbeArchiveFolders(bsa).Outcome.Should().Be(ArchiveProbeOutcome.Inconclusive);
        Exception? expectedError = null;
        HashSet<string>? expected = null;
        try { expected = FullEnumeration(bsa); } catch (Exception ex) { expectedError = ex; }

        Func<HashSet<string>> act = () => Discover(bsa).Paths;
        if (expectedError != null)
        {
            act.Should().Throw<Exception>("an archive the full reader cannot read still surfaces as an error");
        }
        else
        {
            act().Should().BeEquivalentTo(expected!);
        }
    }

    [Fact]
    public void ProbedFolderMutagenCannotAddressFallsBackToTheFullReader()
    {
        using var dir = new TempDir(nameof(ProbedFolderMutagenCannotAddressFallsBackToTheFullReader));
        string bsa = dir.Combine("Refusing.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5).Concat(FaceGenEntries));

        (HashSet<string>? paths, List<SpyReader>? opened) = Discover(bsa, r => new SpyReader(r) { RefuseFolder = f => f.EndsWith("MyMod.esp", StringComparison.Ordinal) });
        paths.Should().BeEquivalentTo(FullEnumeration(bsa));
        opened.Single().FilesEnumerations.Should().Be(1);
    }

    [Fact]
    public void ChangedArchiveIsReadAgainUnchangedArchiveIsServedFromTheListingCache()
    {
        using var dir = new TempDir(nameof(ChangedArchiveIsReadAgainUnchangedArchiveIsServedFromTheListingCache));
        string bsa = dir.Combine("Changing.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5));
        Discover(bsa).Paths.Should().BeEmpty();

        // Unchanged (same size and timestamp): no probe, no reader.
        (HashSet<string> Paths, List<SpyReader> Opened) again = Discover(bsa);
        again.Paths.Should().BeEmpty();

        // Replaced by an archive that now ships FaceGen.
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5).Concat(FaceGenEntries));
        File.SetLastWriteTimeUtc(bsa, DateTime.UtcNow.AddMinutes(1));
        (HashSet<string> Paths, List<SpyReader> Opened) changed = Discover(bsa);
        changed.Paths.Should().BeEquivalentTo(FullEnumeration(bsa)).And.HaveCount(4);
        changed.Opened.Should().ContainSingle();

        // Same size, different content, new timestamp: still re-read (size alone does not hide a change).
        string[] sameSize = FaceGenEntries.Select(p => p.Replace("00013BA1", "00013BA2")).ToArray();
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5).Concat(sameSize));
        File.SetLastWriteTimeUtc(bsa, DateTime.UtcNow.AddMinutes(2));
        Discover(bsa).Paths.Should().Contain(p => p.Contains("00013ba2"));
    }

    [Fact]
    public void UnchangedArchiveSecondDiscoveryDoesNotOpenAReader()
    {
        using var dir = new TempDir(nameof(UnchangedArchiveSecondDiscoveryDoesNotOpenAReader));
        string bsa = dir.Combine("Stable.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5).Concat(FaceGenEntries));
        (HashSet<string> Paths, List<SpyReader> Opened) first = Discover(bsa);
        first.Opened.Should().ContainSingle();

        (HashSet<string> Paths, List<SpyReader> Opened) second = Discover(bsa);
        second.Paths.Should().BeEquivalentTo(first.Paths);
        second.Opened.Should().BeEmpty();
    }

    [Fact]
    public async Task NonFaceGenAssetsStayAvailableToRenderingAndPatchingAfterDiscovery()
    {
        // Discovery answers FaceGen questions only; BsaHandler's full asset index (used to resolve every
        // other mesh/texture for rendering and patching) and its shared, reference-counted readers must be
        // untouched by it.
        using var dir = new TempDir(nameof(NonFaceGenAssetsStayAvailableToRenderingAndPatchingAfterDiscovery));
        dir.WriteText("ResourceOnly.esp", "");
        string bsa = dir.Combine("ResourceOnly.bsa");
        BsaFixtureWriter.WriteFiles(bsa, UnrelatedEntries(5).Concat(FaceGenEntries));
        var handler = new BsaHandler(MutagenFixtures.InvalidEnv());

        // A long-lived consumer (the renderer adapter) holds a cached, ref-counted reader.
        IArchiveReader held = handler.OpenBsaArchiveReaders(new[] { bsa }, GameRelease.SkyrimSE, cacheReaders: true)[bsa];

        // Discovery as production runs it: uncached open, which borrows the shared reader without a ref.
        HashSet<string> paths = FaceGenDiscovery.GetArchiveFaceGenPaths(bsa, p =>
            handler.OpenBsaArchiveReaders(new[] { p }, GameRelease.SkyrimSE, false).TryGetValue(p, out IArchiveReader? r) ? r : null);
        paths.Should().HaveCount(4);

        BsaHandler.TryGetFileFromSingleReader(@"textures\armor\set3\cuirass.dds", held, out IArchiveFile? file).Should().BeTrue();
        Encoding.ASCII.GetString(file!.GetBytes()).Should().Be(@"data:textures\armor\set3\cuirass.dds");

        var modKey = ModKey.FromFileName("ResourceOnly.esp");
        await handler.PopulateBsaContentPathsAsync(new[]
        {
            new ModSetting { DisplayName = "Resource Mod", CorrespondingModKeys = new() { modKey },
                CorrespondingFolderPaths = new() { dir.Path } },
        }, GameRelease.SkyrimSE);
        handler.FileExists(@"meshes\armor\set1\cuirass.nif", modKey, out string? foundIn).Should().BeTrue();
        foundIn.Should().Be(bsa);

        handler.ReleaseReaders(new[] { bsa });
        handler.GetStatusReport().Should().NotContain(bsa, "the one ref discovery never took is the only one to release");
    }

    [Fact]
    public void RealGameArchivesWithFaceGenAreReadFolderByFolder()
    {
        if (!GoldenOutputConfig.TryLoad(out GoldenOutputConfig? config, out string? skip))
        {
            Console.WriteLine("SKIP: " + skip);
            return;
        }

        var present = Directory.EnumerateFiles(config!.GameDataFolder, "*.bsa")
            .Where(p => FaceGenDiscovery.ProbeArchiveFolders(p).Outcome == ArchiveProbeOutcome.Present)
            .Take(3).ToList();
        if (present.Count == 0)
        {
            Console.WriteLine("SKIP: no archive with FaceGen folders in " + config.GameDataFolder);
            return;
        }

        foreach (string bsa in present)
        {
            (HashSet<string> paths, List<SpyReader> opened) = Discover(bsa);
            paths.Should().NotBeEmpty(bsa).And.BeEquivalentTo(FullEnumeration(bsa), bsa);
            opened.Single().FilesEnumerations.Should().Be(0, bsa);
        }
    }
}
