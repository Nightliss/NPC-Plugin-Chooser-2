using FluentAssertions;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// The read-only NIF lookups share one parse per version of a file. A patch run edits copied NIFs
/// between lookups, so the guarantee that matters is that no lookup ever answers for an older
/// version of the file, and that a caller can't change what another caller is told.
/// </summary>
public class NifHandlerReadCacheTests
{
    private const string SmpMarker = "HDT Skinned Mesh Physics Object";

    private static void WriteNif(string path, string xmlValue) => NifFixtures.WriteNif(path, (SmpMarker, xmlValue));

    [Fact]
    public void LookupAfterTheFileChangesReportsTheNewFile()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("a.nif");
        WriteNif(path, "meshes\\first.xml");
        NifHandler.GetPhysicsXmlPathsFromNif(path).Should().BeEquivalentTo("meshes\\first.xml");

        WriteNif(path, "meshes\\secnd.xml");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(5));

        NifHandler.GetPhysicsXmlPathsFromNif(path).Should().BeEquivalentTo("meshes\\secnd.xml");
    }

    [Fact]
    public void ReturnedSetsAreTheCallersOwn()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("b.nif");
        WriteNif(path, "meshes\\first.xml");

        NifHandler.GetPhysicsXmlPathsFromNif(path).Add("meshes\\added.xml");

        NifHandler.GetPhysicsXmlPathsFromNif(path).Should().BeEquivalentTo("meshes\\first.xml");
    }

    [Fact]
    public void MissingFileReportsNothingAndAFileAppearingLaterIsRead()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("c.nif");
        NifHandler.GetPhysicsXmlPathsFromNif(path).Should().BeEmpty();
        NifHandler.GetShapeTextureDetails(path).Should().BeEmpty();

        WriteNif(path, "meshes\\first.xml");

        NifHandler.GetPhysicsXmlPathsFromNif(path).Should().BeEquivalentTo("meshes\\first.xml");
    }

    [Fact]
    public void CorruptFileReportsNothing()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("d.nif");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });

        NifHandler.GetPhysicsXmlPathsFromNif(path).Should().BeEmpty();
        NifHandler.GetExtraTexturesFromNif(path).Should().BeEmpty();
        NifHandler.GetShapeTextureDetails(path).Should().BeEmpty();
    }
}
