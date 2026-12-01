using FluentAssertions;
using NiflySharp;
using NPC2.Core.Services;
using Xunit;
using static NPC2.Core.Tests.NifFixtures;

namespace NPC2.Core.Tests.Unit;

public class NifHandlerShapeEditTests
{
    private const ushort AlphaBlend = 1;
    private const ushort AlphaTest = 1 << 9;
    private const string Suffix = "_RSkyrimChildren.esm";
    private const string DonorTint = @"textures\actors\character\facegendata\facetint\skyrim.esm\00013b98.dds";

    private static List<string> ShapeNames(string path)
    {
        var nif = new NifFile();
        nif.Load(path).Should().Be(0, "the edited NIF must remain loadable");
        return nif.GetShapes().Select(s => s.Name!.String).ToList();
    }

    private static List<string> Textures(string path) =>
        NifHandler.GetTexturesByShape(path).SelectMany(s => s.TexturePaths).ToList();

    private static string HairNif(TempDir tmp) => BuildShapesNif(tmp, "facegen.nif",
        new ShapeSpec("Head", [@"textures\head.dds"]), new ShapeSpec("Eyes"), new ShapeSpec("HairMesh"), new ShapeSpec("HairlineMesh"));

    [Fact]
    public void RemoveShapesByNameStripsTheNamedShapesAndPreservesTheRest()
    {
        using var tmp = new TempDir();
        string path = HairNif(tmp);
        string[] names = ["hairmesh", "HairlineMesh"];

        NifHandler.RemoveShapesByName(path, names).Should().Be(2);

        ShapeNames(path).Should().Equal("Head", "Eyes");
        NifHandler.RemoveShapesByName(path, names).Should().Be(0, "nothing is left to remove");
    }

    [Fact]
    public void RenameShapesByNameRenamesOnlyTheNamedShapesAndLeavesOthersUntouched()
    {
        using var tmp = new TempDir();
        string path = HairNif(tmp);
        var renames = new Dictionary<string, string> { ["HairMesh"] = "HairMesh" + Suffix, ["HairlineMesh"] = "HairlineMesh" + Suffix };

        NifHandler.RenameShapesByName(path, renames).Should().Be(2);

        ShapeNames(path).Should().Equal("Head", "Eyes", "HairMesh" + Suffix, "HairlineMesh" + Suffix);
        NifHandler.RenameShapesByName(path, renames).Should().Be(0, "a second pass finds nothing to rename");
    }

    [Fact]
    public void RenameShapesByNameUnknownNamesLeaveTheFileUntouched()
    {
        using var tmp = new TempDir();
        string path = HairNif(tmp);
        DateTime stamp = File.GetLastWriteTimeUtc(path);

        NifHandler.RenameShapesByName(path, new Dictionary<string, string> { ["NoSuchShape"] = "AlsoNoSuchShape" }).Should().Be(0);

        File.GetLastWriteTimeUtc(path).Should().Be(stamp, "a no-op must not rewrite the file");
    }

    [Fact]
    public void RenameShapesByNameRefusesANameAlreadyInTheFile()
    {
        using var tmp = new TempDir();
        string path = HairNif(tmp);

        NifHandler.RenameShapesByName(path, new Dictionary<string, string> { ["HairMesh"] = "HairlineMesh" }).Should().Be(0);

        ShapeNames(path).Should().Equal("Head", "Eyes", "HairMesh", "HairlineMesh");
    }

    [Fact]
    public void RenameShapesByNameEmptyMapShortCircuitsAndMissingFileReportsRatherThanThrows()
    {
        NifHandler.RenameShapesByName("/definitely/missing/file.nif", new Dictionary<string, string>()).Should().Be(0);

        var log = new List<string>();
        NifHandler.RenameShapesByName(Path.Combine(Path.GetTempPath(), "npc2-no-such-" + Path.GetRandomFileName() + ".nif"),
            new Dictionary<string, string> { ["A"] = "B" }, log.Add).Should().Be(0);
        log.Should().ContainSingle().Which.Should().Contain("failed to load");
    }

    [Fact]
    public void RewriteTexturePathsRewritesMatchedSlotsAndLeavesTheRest()
    {
        using var tmp = new TempDir();
        string path = BuildShapesNif(tmp, "a.nif",
            new ShapeSpec("One", [@"textures\a.dds", @"textures\a_n.dds"]), new ShapeSpec("Two", [@"textures\b.dds"]));
        string isolated = AssetHandler.InsertIsolationPrefix(@"textures\a.dds", "IsolationTest");

        NifHandler.RewriteTexturePaths(path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [@"textures\a.dds"] = isolated })
            .Should().Be(1);

        Textures(path).Should().BeEquivalentTo([isolated, @"textures\a_n.dds", @"textures\b.dds"]);
        NifHandler.RewriteTexturePaths(path, new Dictionary<string, string> { [@"textures\none.dds"] = @"textures\x.dds" }).Should().Be(0);
    }

    [Fact]
    public void RewriteCopiedFaceTintPathRepointsTheDonorTintEvenAcrossSlashSpellings()
    {
        using var tmp = new TempDir();
        string stored = DonorTint.Replace('\\', '/');
        string path = BuildShapesNif(tmp, "facegen.nif", new ShapeSpec("Head", [@"textures\head.dds", stored]));
        string targetTint = @"textures\actors\character\facegendata\facetint\skyrim.esm\00013b99.dds";

        AssetHandler.RewriteCopiedFaceTintPath(path, DonorTint, targetTint).Should().BeGreaterThan(0);

        Textures(path).Should().BeEquivalentTo([@"textures\head.dds", targetTint], "only the tint slot may change");
    }

    [Fact]
    public void GetTexturesByShapeDrawnInGameFollowsMaterialAlphaAndAlphaProperty()
    {
        using var tmp = new TempDir();
        string path = BuildShapesNif(tmp, "a.nif",
            new ShapeSpec("HiddenBlend", Alpha: 0f, AlphaFlags: AlphaBlend),
            new ShapeSpec("HiddenTest", Alpha: 0f, AlphaFlags: AlphaTest),
            new ShapeSpec("HiddenWithoutAlphaProperty", Alpha: 0f),
            new ShapeSpec("WornWig", Alpha: 1f, AlphaFlags: AlphaBlend),
            new ShapeSpec("Face"));

        NifHandler.GetTexturesByShape(path).ToDictionary(s => s.ShapeName, s => s.DrawnInGame).Should().BeEquivalentTo(
            new Dictionary<string, bool>
            {
                ["HiddenBlend"] = false,
                ["HiddenTest"] = false,
                ["HiddenWithoutAlphaProperty"] = true,
                ["WornWig"] = true,
                ["Face"] = true,
            });
    }
}
