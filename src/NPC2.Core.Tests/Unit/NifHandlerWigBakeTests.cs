using FluentAssertions;
using NiflySharp;
using NiflySharp.Blocks;
using NPC2.Core.Services;
using Xunit;
using static NPC2.Core.Tests.NifFixtures;

namespace NPC2.Core.Tests.Unit;

/// <summary><see cref="NifHandler.BakeWigIntoFaceGen"/> on synthetic FaceGen and wig scenes (unskinned shapes).</summary>
public class NifHandlerWigBakeTests
{
    private const string NewPhysicsXmlRelPath = @"meshes\NPC2\WigPhysics\Wig.xml";
    private const string Prefix = "NPC2Wig_Test_";
    private static readonly string[] DonorHair = ["HairMesh", "HairlineMesh", "HairScalp"];

    private static string FaceGen(TempDir tmp) => BuildFaceGenNif(tmp, "00000D63.nif",
        new ShapeSpec("Head"), new ShapeSpec("HairMesh"), new ShapeSpec("HairlineMesh"), new ShapeSpec("HairScalp"));

    private static string Wig(TempDir tmp) => BuildShapesNif(tmp, "wig.nif", [("HDT Skinned Mesh Physics Object", @"meshes\wig\wig.xml")],
        new ShapeSpec("Hair", [@"textures\wig\hair.dds"], HairTint: (1f, 1f, 1f)),
        new ShapeSpec("Hairline", [@"textures\wig\line.dds"]),
        new ShapeSpec("colHead", Shaderless: true));

    [Fact]
    public void GetRenderShapeNamesExcludesShaderlessCollisionShapes()
    {
        using var tmp = new TempDir();

        NifHandler.GetRenderShapeNames(Wig(tmp)).Should().Equal("Hair", "Hairline");
    }

    [Fact]
    public void BakeMergesTheWigIntoTheFaceGenAndStripsTheDonorHair()
    {
        using var tmp = new TempDir();
        string faceGen = FaceGen(tmp);
        string wig = Wig(tmp);
        Dictionary<string, string> renames = BuildRenames(Prefix, "Hair", "Hairline");
        var log = new List<string>();

        int baked = NifHandler.BakeWigIntoFaceGen(new NifHandler.WigBakeInstruction(faceGen, wig, renames, DonorHair, NewPhysicsXmlRelPath,
            SynthesizeHairPartitionIfNoDonor: true), log.Add);

        baked.Should().Be(2, string.Join(Environment.NewLine, log));
        var nif = new NifFile();
        nif.Load(faceGen).Should().Be(0, "the baked NIF must remain loadable");
        var shapes = nif.GetShapes().ToDictionary(s => s.Name!.String);
        shapes.Keys.Should().BeEquivalentTo(["Head", Prefix + "Hair", Prefix + "Hairline"], "donor hair and collision shapes are gone");
        NiNode skinNode = nif.Blocks.OfType<NiNode>().Single(n => n.Name?.String == NifHandler.FaceGenSkinNodeName);
        foreach (string newName in renames.Values)
        {
            shapes[newName].Should().BeOfType<BSDynamicTriShape>("the CK's facegen block type");
            nif.GetBlockIndex(shapes[newName], out int id).Should().BeTrue();
            skinNode.Children.Indices.Should().Contain(id, "render shapes live under the FaceGen skin node");
        }

        NifHandler.GetPhysicsXmlPathsFromNif(faceGen).Should().Contain(NewPhysicsXmlRelPath);
        NifHandler.GetExtraTexturesFromNif(faceGen).Should().Contain(t => t.Contains(@"wig\hair", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SmpXmlRewriterRenamesShapeEntriesLeavesCollisionAlone()
    {
        using var tmp = new TempDir();
        string source = tmp.Combine("wig.xml");
        File.WriteAllText(source, """
            <system>
              <per-vertex-shape name="Hair" />
              <per-triangle-shape name="Hairline" />
              <per-vertex-shape name="colHead" />
            </system>
            """);
        string dest = tmp.Combine("out", "Wig.xml");

        SmpXmlRewriter.RewriteShapeNames(source, dest, BuildRenames(Prefix, "Hair", "Hairline")).Should().Be(2);

        string content = File.ReadAllText(dest);
        content.Should().Contain(Prefix + "Hair").And.Contain(Prefix + "Hairline").And.Contain("colHead");
        content.Should().NotContain("name=\"Hair\"");
    }
}
