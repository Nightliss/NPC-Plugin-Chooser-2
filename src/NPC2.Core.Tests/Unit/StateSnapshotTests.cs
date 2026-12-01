using FluentAssertions;
using NPC2.Core.Models;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <see cref="ModStateSnapshot.Equals(ModStateSnapshot)"/> — the analysis-cache short-circuit. Pure logic.
/// </summary>
public class StateSnapshotTests
{
    private static FileSnapshot File(string name, long size, DateTime t) =>
        new() { FileName = name, FileSize = size, LastWriteTimeUtc = t };

    private static readonly DateTime T = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void EqualsNullIsFalse()
    {
        new ModStateSnapshot().Equals(null).Should().BeFalse();
    }

    [Fact]
    public void EqualsIdenticalSinglePluginIsTrue()
    {
        var a = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        var b = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        a.Equals(b).Should().BeTrue();
    }

    [Fact]
    public void EqualsFileNameCaseInsensitive()
    {
        var a = new ModStateSnapshot { PluginSnapshots = { File("A.ESP", 10, T) } };
        var b = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        a.Equals(b).Should().BeTrue();
    }

    [Fact]
    public void EqualsFileSizeDiffersIsFalse()
    {
        var a = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        var b = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 11, T) } };
        a.Equals(b).Should().BeFalse();
    }

    [Fact]
    public void EqualsTimestampDiffersIsFalse()
    {
        var a = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        var b = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T.AddSeconds(1)) } };
        a.Equals(b).Should().BeFalse();
    }

    [Fact]
    public void EqualsCountDiffersShortCircuitsFalse()
    {
        var a = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        var b = new ModStateSnapshot();
        a.Equals(b).Should().BeFalse();
    }

    [Fact]
    public void EqualsReorderedListsIsTrue()
    {
        var a = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 1, T), File("b.esp", 2, T) } };
        var b = new ModStateSnapshot { PluginSnapshots = { File("b.esp", 2, T), File("a.esp", 1, T) } };
        a.Equals(b).Should().BeTrue("order-independent set comparison");
    }

    [Fact]
    public void EqualsDirectorySnapshotPathCaseInsensitiveCountSensitive()
    {
        var a = new ModStateSnapshot
        {
            DirectorySnapshots = { new DirectorySnapshot { Path = @"C:\Mod\Meshes", FileCount = 3, LastWriteTimeUtc = T } },
        };
        var same = new ModStateSnapshot
        {
            DirectorySnapshots = { new DirectorySnapshot { Path = @"c:\mod\meshes", FileCount = 3, LastWriteTimeUtc = T } },
        };
        var diff = new ModStateSnapshot
        {
            DirectorySnapshots = { new DirectorySnapshot { Path = @"C:\Mod\Meshes", FileCount = 4, LastWriteTimeUtc = T } },
        };
        a.Equals(same).Should().BeTrue();
        a.Equals(diff).Should().BeFalse();
    }

    [Fact]
    public void EqualsEmptyVsEmptyIsTrue()
    {
        new ModStateSnapshot().Equals(new ModStateSnapshot()).Should().BeTrue();
    }

    [Fact]
    public void GetHashCodeEqualSnapshotsShareHash()
    {
        var a = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        var b = new ModStateSnapshot { PluginSnapshots = { File("a.esp", 10, T) } };
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Fact]
    public void EqualsObjectHandlesNullAndWrongType()
    {
        var a = new ModStateSnapshot();
        a.Equals((object?)null).Should().BeFalse();
        a!.Equals((object)"not a snapshot").Should().BeFalse();
        a.Equals((object)new ModStateSnapshot()).Should().BeTrue();
    }
}
