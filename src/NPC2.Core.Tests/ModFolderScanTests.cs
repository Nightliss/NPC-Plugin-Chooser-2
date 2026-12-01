using FluentAssertions;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

public sealed class ModFolderScanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"Npc2Scan_{Guid.NewGuid():N}");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] segments)
    {
        string path = Path.Combine(new[] { _root }.Concat(segments).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void NestedSymlinkedSubfolderIsIncluded()
    {
        Touch("store", "Sub", "a.nif");
        Touch("mod", "root.nif");
        Directory.CreateSymbolicLink(Path.Combine(_root, "mod", "linked"), Path.Combine(_root, "store", "Sub"));

        ModFolderScan.EnumerateFiles(Path.Combine(_root, "mod"), "*.nif").Select(Path.GetFileName)
            .Should().BeEquivalentTo("root.nif", "a.nif");
    }

    [Fact]
    public void CaseAliasTwinsAreListedOnce()
    {
        Touch("data", "MESHES", "x.nif");
        Directory.CreateSymbolicLink(Path.Combine(_root, "data", "meshes"), "MESHES");
        Directory.CreateSymbolicLink(Path.Combine(_root, "data", "Meshes"), "MESHES");

        ModFolderScan.EnumerateFiles(Path.Combine(_root, "data"), "*.nif").Should().ContainSingle()
            .Which.Should().Contain("MESHES");
    }

    [Fact]
    public void SymlinkCycleTerminates()
    {
        Touch("mod", "a", "x.nif");
        Directory.CreateSymbolicLink(Path.Combine(_root, "mod", "a", "back"), Path.Combine(_root, "mod"));

        ModFolderScan.EnumerateFiles(Path.Combine(_root, "mod"), "*.nif").Should().ContainSingle();
    }

    [Fact]
    public void NonRecursiveListsOnlyTheTopLevel()
    {
        Touch("mod", "top.nif");
        Touch("mod", "deep", "d.nif");

        ModFolderScan.EnumerateFiles(Path.Combine(_root, "mod"), "*.nif", recursive: false).Should().ContainSingle();
    }
}
