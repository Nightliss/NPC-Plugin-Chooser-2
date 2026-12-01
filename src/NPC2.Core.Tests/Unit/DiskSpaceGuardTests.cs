using FluentAssertions;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Locks the pure parts of <see cref="DiskSpaceGuard"/>: which exceptions count
/// as out-of-space, the event counter a render compares before and after, and
/// the warning text. No game, no UI thread. Warnings go to
/// <see cref="DiskSpaceGuard.WarningSinkForTests"/>, never a dialog.
/// </summary>
public sealed class DiskSpaceGuardTests : IDisposable
{
    private readonly List<string> _warnings = new();

    public DiskSpaceGuardTests()
    {
        DiskSpaceGuard.WarningSinkForTests = _warnings.Add;
        DiskSpaceGuard.ResetWarningLatchForTests();
    }

    public void Dispose()
    {
        DiskSpaceGuard.WarningSinkForTests = null;
        DiskSpaceGuard.ResetWarningLatchForTests();
    }

    private static IOException Win32IoException(int win32Code) =>
        new("io failure", unchecked((int)0x80070000) | win32Code);

    [Theory]
    [InlineData(112)] // ERROR_DISK_FULL
    [InlineData(39)]  // ERROR_HANDLE_DISK_FULL
    public void IsDiskFullErrorRecognisesOutOfSpaceCodes(int code)
    {
        DiskSpaceGuard.IsDiskFullError(Win32IoException(code)).Should().BeTrue();
    }

    [Theory]
    [InlineData(32)] // ERROR_SHARING_VIOLATION
    [InlineData(5)]  // ERROR_ACCESS_DENIED
    [InlineData(3)]  // ERROR_PATH_NOT_FOUND
    public void IsDiskFullErrorIgnoresOtherIoErrors(int code)
    {
        DiskSpaceGuard.IsDiskFullError(Win32IoException(code)).Should().BeFalse();
    }

    [Fact]
    public void IsDiskFullErrorFindsWrappedException()
    {
        var wrapped = new InvalidOperationException("render failed", Win32IoException(112));
        DiskSpaceGuard.IsDiskFullError(wrapped).Should().BeTrue();
    }

    [Fact]
    public void IsDiskFullErrorIgnoresNonIoExceptionWithMatchingHResult()
    {
        var ex = new InvalidOperationException("not io") { HResult = unchecked((int)0x80070070) };
        DiskSpaceGuard.IsDiskFullError(ex).Should().BeFalse();
        DiskSpaceGuard.IsDiskFullError(null).Should().BeFalse();
    }

    [Fact]
    public void ReportDiskFullAdvancesEventCount()
    {
        long before = DiskSpaceGuard.DiskFullEventCount;
        DiskSpaceGuard.ReportDiskFull(Path.Combine(Path.GetTempPath(), "x.dds"));
        DiskSpaceGuard.DiskFullEventCount.Should().BeGreaterThan(before);
    }

    [Fact]
    public void ReportDiskFullWarnsOncePerEpisode()
    {
        string path = Path.Combine(Path.GetTempPath(), "x.dds");
        DiskSpaceGuard.ReportDiskFull(path);
        DiskSpaceGuard.ReportDiskFull(path);

        _warnings.Should().ContainSingle()
            .Which.Should().Contain("is out of space");

        DiskSpaceGuard.ResetWarningLatchForTests();
        DiskSpaceGuard.ReportDiskFull(path);
        _warnings.Should().HaveCount(2);
    }

    [Fact]
    public void BuildWarningMessageNamesDriveFreeSpaceAndCachePath()
    {
        string msg = DiskSpaceGuard.BuildWarningMessage(@"S:\", 84 * 1024, legacyCacheExists: false);
        msg.Should().Contain(@"Drive S:\ is out of space (84 KB free)");
        msg.Should().Contain(DiskSpaceGuard.RenderCacheFolder);
        msg.Should().Contain("25 MB");
        msg.Should().NotContain("CharacterViewerCache");
    }

    [Fact]
    public void BuildWarningMessagePointsAtLegacyCacheWhenPresent()
    {
        string msg = DiskSpaceGuard.BuildWarningMessage(@"S:\", null, legacyCacheExists: true);
        msg.Should().StartWith(@"Drive S:\ is out of space.");
        msg.Should().Contain("CharacterViewerCache");
    }
}
