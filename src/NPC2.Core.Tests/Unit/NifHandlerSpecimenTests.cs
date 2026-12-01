using FluentAssertions;
using NiflySharp;
using NiflySharp.Blocks;
using NiflySharp.Structs;
using NPC2.Core.Models;
using NPC2.Core.Services;
using SkyRender;
using Xunit;
using Xunit.Abstractions;
using static NPC2.Core.Tests.NifFixtures;
using static NPC2.Core.Tests.NifSpecimens;

namespace NPC2.Core.Tests.Unit;

public class NifHandlerSpecimenTests(ITestOutputHelper output)
{
    private const string NewPhysicsXmlRelPath = @"meshes\NPC2\WigPhysics\FoxGlove_Wig.xml";
    private const string RenamePrefix = "NPC2Wig_FoxGlove_Wig_";
    private static readonly string[] FoxGloveDonorHair = ["FoxGloveHairMesh", "FoxGloveHairlineMesh", "FoxGloveHairScalp"];

    private static Dictionary<string, string> Renames(string wig) => BuildRenames(RenamePrefix, NifHandler.GetRenderShapeNames(wig).ToArray());

    private static NifHandler.WigBakeInstruction FoxGloveBake(string faceGen, string wig, Dictionary<string, string> renames) =>
        new(faceGen, wig, renames, FoxGloveDonorHair, NewPhysicsXmlRelPath);

    private static (string FaceGen, Dictionary<string, string> Renames, int Baked) BakeOntoTemp(TempDir tmp, string source, string wig,
        Func<string, Dictionary<string, string>, NifHandler.WigBakeInstruction> instruction, List<string>? log = null)
    {
        string faceGen = Stage(tmp, source);
        Dictionary<string, string> renames = Renames(wig);
        return (faceGen, renames, NifHandler.BakeWigIntoFaceGen(instruction(faceGen, renames), log is null ? null : log.Add));
    }

    private static Func<string, Dictionary<string, string>, NifHandler.WigBakeInstruction> TintBake(
        string wig, string[] donorHair, WigHairTintMode mode, (float R, float G, float B)? record) =>
        (faceGen, renames) => new(faceGen, wig, renames, donorHair, null,
            SynthesizeHairPartitionIfNoDonor: donorHair.Length == 0, HairTintMode: mode, HairTintRgb: record);

    [Fact]
    public void GetRenderShapeNamesFindsTheRenderShapesAndExcludesCollision()
    {
        if (FoxGlove(output, FoxGloveWig) is not { } wig)
        {
            return;
        }

        IReadOnlyList<string> names = NifHandler.GetRenderShapeNames(wig);

        names.Should().HaveCount(13);
        names.Should().Contain(["01a", "01L", "01b", "F", "Hl"]);
        names.Should().NotContain(["VirtualGroundBDO", "colWigMiniBDO", "colHeadBDO"], "collision and virtual shapes have no shader and get no HeadPart");
    }

    [Fact]
    public void BakeMergesTheFullWigSceneWithValidSkinning()
    {
        if (FoxGlove(output, FoxGloveFaceGen) is not { } source || FoxGlove(output, FoxGloveWig) is not { } wig)
        {
            return;
        }

        using var tmp = new TempDir();
        var log = new List<string>();
        (string faceGen, Dictionary<string, string> renames, int baked) = BakeOntoTemp(tmp, source, wig, (f, r) => FoxGloveBake(f, wig, r), log);

        baked.Should().Be(13, string.Join(Environment.NewLine, log));

        var nif = new NifFile();
        nif.Load(faceGen).Should().Be(0, "the baked NIF must remain loadable");
        var shapes = nif.GetShapes().Where(s => !string.IsNullOrEmpty(s.Name?.String)).ToDictionary(s => s.Name!.String, StringComparer.OrdinalIgnoreCase);
        shapes.Keys.Should().NotContain(FoxGloveDonorHair);
        shapes.Keys.Should().Contain("FoxGloveHead").And.Contain(renames.Values);
        shapes.Keys.Should().NotContain(["VirtualGroundBDO", "colWigMiniBDO", "colHeadBDO"]);

        NiNode skinNode = nif.Blocks.OfType<NiNode>().Single(n => n.Name?.String == NifHandler.FaceGenSkinNodeName);
        foreach (string newName in renames.Values)
        {
            INiShape shape = shapes[newName];
            shape.Should().BeOfType<BSDynamicTriShape>("the CK's facegen block type; plain BSTriShape dark-faces");
            shape.SkinInstanceRef.IsEmpty().Should().BeFalse();
            nif.GetBlock(shape.SkinInstanceRef).Should().BeOfType<BSDismemberSkinInstance>("CK-baked facegen shapes carry hair-classified partitions");
            nif.GetBlockIndex(shape, out int id).Should().BeTrue();
            skinNode.Children.Indices.Should().Contain(id, $"'{newName}' must live under {NifHandler.FaceGenSkinNodeName}");
        }

        renames.Values.Count(n => shapes[n].IsSkinned).Should().BeGreaterThan(0, "the bone and weight checks below must not pass vacuously");
        foreach (string newName in renames.Values)
        {
            INiShape shape = shapes[newName];
            if (!shape.IsSkinned)
            {
                continue;
            }

            INiSkin skin = nif.GetBlock<INiSkin>(shape.SkinInstanceRef);
            var boneIds = skin.Bones.Indices.Where(i => i >= 0).ToList();
            boneIds.Should().NotBeEmpty($"'{newName}' is skinned");
            List<string> boneNames = nif.GetShapeBoneNames(shape);
            boneNames.Should().HaveCount(boneIds.Count);
            for (int i = 0; i < boneIds.Count; i++)
            {
                boneIds[i].Should().BeLessThan(nif.Blocks.Count, $"bone {i} of '{newName}' must reference a real block");
                NiNode bone = nif.GetBlock(boneIds[i]).Should().BeAssignableTo<NiNode>().Subject;
                bone.Name.Should().NotBeNull();
                bone.Name!.String.Should().Be(boneNames[i]);
            }

            List<BSVertexDataSSE> vertData = ((BSTriShape)shape).VertexDataSSE;
            vertData.Should().NotBeNullOrEmpty();
            vertData.Take(200).Any(v => Enumerable.Range(0, 4).Any(k => (float)v.BoneWeights[k] > 0f))
                .Should().BeTrue($"'{newName}' needs nonzero GPU skin weights, else every vertex skins to nothing");
        }

        var nodeNames = nif.Blocks.OfType<NiNode>().Select(n => n.Name?.String ?? "").Where(n => n.Length > 0).ToList();
        nodeNames.Count(n => n.StartsWith("BDOr_H_PPW22", StringComparison.OrdinalIgnoreCase)).Should().BeGreaterThan(100, "the SMP bone chains are cloned with the scene");
        nodeNames.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).Should()
            .BeEmpty("duplicate node names dark-face the NPC; the bake grafts chains onto existing nodes");

        NifHandler.GetPhysicsXmlPathsFromNif(faceGen).Should().Contain(NewPhysicsXmlRelPath);
        NifHandler.GetExtraTexturesFromNif(faceGen).Should().Contain(t => t.Contains(@"wig\meyvet\13a", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BakedFaceGenLoadsThroughTheRendererMeshSurvey()
    {
        if (FoxGlove(output, FoxGloveFaceGen) is not { } source || FoxGlove(output, FoxGloveWig) is not { } wig)
        {
            return;
        }

        using var tmp = new TempDir();
        (string faceGen, Dictionary<string, string> renames, int baked) = BakeOntoTemp(tmp, source, wig, (f, r) => FoxGloveBake(f, wig, r));
        baked.Should().Be(13);

        NifMeshBuilder.NifSurveyResult survey = new NifMeshBuilder(new NullRenderLogger(), new RenderLogGate()).SurveyNif(faceGen);

        survey.LoadOk.Should().BeTrue(survey.Error);
        var surveyed = survey.Shapes.Select(s => s.ShapeName).ToList();
        surveyed.Should().Contain(renames.Values.First()).And.Contain("FoxGloveHead");
    }

    [Fact]
    public void SmpXmlRewriterRenamesTheSpecimenShapeEntriesAndLeavesCollisionAlone()
    {
        if (FoxGlove(output, FoxGloveWigXml) is not { } xml)
        {
            return;
        }

        using var tmp = new TempDir();
        string dest = tmp.Combine("FoxGlove_Wig.xml");

        SmpXmlRewriter.RewriteShapeNames(xml, dest, BuildRenames(RenamePrefix, "01a", "01L", "01b", "F", "Hl")).Should().Be(3, "22a.xml has entries for 01a, 01b and F only");

        string content = File.ReadAllText(dest);
        content.Should().Contain(RenamePrefix + "01a").And.Contain(RenamePrefix + "01b").And.Contain(RenamePrefix + "F");
        content.Should().NotContain("name=\"01a\"");
        content.Should().Contain("VirtualGroundBDO").And.Contain("colWigMiniBDO").And.Contain("colHeadBDO");
    }

    [Fact]
    public void RemoveShapesByNameStripsTheBakedHairAndKeepsTheRest()
    {
        if (FoxGlove(output, FoxGloveFaceGen) is not { } source)
        {
            return;
        }

        using var tmp = new TempDir();
        string path = Stage(tmp, source);
        string[] names = ["FoxGloveHairMesh", "FoxGloveHairlineMesh"];

        NifHandler.RemoveShapesByName(path, names).Should().Be(2);

        var nif = new NifFile();
        nif.Load(path).Should().Be(0, "the stripped NIF must remain loadable");
        var remaining = nif.GetShapes().Select(s => s.Name?.String ?? "").ToList();
        remaining.Should().NotContain(names);
        remaining.Should().Contain(["FoxGloveHead", "FoxGloveEyeMesh", "FoxGloveHairScalp"]);
        NifHandler.RemoveShapesByName(path, names).Should().Be(0);
    }

    [Fact]
    public void GetFaceGenHairTintReadsTheCkBakedHairColor()
    {
        if (Hpno(output, HpnoBaldFaceGen) is not { } faceGen)
        {
            return;
        }

        (float R, float G, float B)? tint = NifHandler.GetFaceGenHairTint(faceGen);

        tint.Should().NotBeNull();
        Approximately(tint!.Value, FaceGenHairTint).Should().BeTrue($"got {tint}");
    }

    [Theory]
    [InlineData(WigHairTintMode.Auto)]
    [InlineData(WigHairTintMode.Always)]
    public void PlaceholderTintWigTakesTheFaceGensOwnHairColorEvenWhenTheRecordDisagrees(WigHairTintMode mode)
    {
        if (Hpno(output, HpnoBaldFaceGen) is not { } faceGen || Hph(output, HphAnchor) is not { } wig)
        {
            return;
        }

        List<(float R, float G, float B)> tints = BakeAndReadWigTints(faceGen, wig, [], mode, RecordHairColor);

        tints.Should().NotBeEmpty();
        tints.Should().NotContain(t => Approximately(t, RecordHairColor), "the FaceGen's own color beats a record that disagrees with it");
        tints.Should().OnlyContain(t => Approximately(t, FaceGenHairTint), "a placeholder tint is what RaceMenu would have replaced in game");
    }

    [Fact]
    public void NeverLeavesThePlaceholderTintUntouched()
    {
        if (Hpno(output, HpnoBaldFaceGen) is not { } faceGen || Hph(output, HphAnchor) is not { } wig)
        {
            return;
        }

        List<(float R, float G, float B)> tints = BakeAndReadWigTints(faceGen, wig, [], WigHairTintMode.Never, RecordHairColor);

        tints.Should().NotBeEmpty();
        tints.Should().OnlyContain(t => Approximately(t, PlaceholderTint));
    }

    [Fact]
    public void NoHairColorRecordStillUsesTheFaceGenHairTint()
    {
        if (Hpno(output, HpnoBaldFaceGen) is not { } faceGen || Hph(output, HphAnchor) is not { } wig)
        {
            return;
        }

        List<(float R, float G, float B)> tints = BakeAndReadWigTints(faceGen, wig, [], WigHairTintMode.Auto, null);

        tints.Should().NotBeEmpty();
        tints.Should().OnlyContain(t => Approximately(t, FaceGenHairTint));
    }

    [Fact]
    public void AutoLeavesTheFoxGloveNeutralTintUntouchedButAlwaysOverwritesIt()
    {
        if (FoxGlove(output, FoxGloveFaceGen) is not { } faceGen || FoxGlove(output, FoxGloveWig) is not { } wig)
        {
            return;
        }

        List<(float R, float G, float B)> auto = BakeAndReadWigTints(faceGen, wig, FoxGloveDonorHair, WigHairTintMode.Auto, RecordHairColor);
        List<(float R, float G, float B)> always = BakeAndReadWigTints(faceGen, wig, FoxGloveDonorHair, WigHairTintMode.Always, RecordHairColor);

        auto.Should().NotBeEmpty();
        auto.Should().OnlyContain(t => Approximately(t, NeutralTint), "a neutral tint is a no-op multiply over a pre-colored texture");
        always.Should().NotBeEmpty();
        always.Should().OnlyContain(t => Approximately(t, FaceGenHairTint), "Always mirrors skee64, which tints every hair-slot HairTint item");
    }

    [Fact]
    public void AlwaysDoesNotRetintTheFaceGensOwnHairTintShapes()
    {
        if (Hpno(output, HpnoBaldFaceGen) is not { } source || Hph(output, HphAnchor) is not { } wig)
        {
            return;
        }

        using var tmp = new TempDir();
        (string faceGen, Dictionary<string, string> renames, _) = BakeOntoTemp(tmp, source, wig, TintBake(wig, [], WigHairTintMode.Always, RecordHairColor));

        List<(float R, float G, float B)> donorTints = ReadHairTints(faceGen, n => !renames.ContainsValue(n));

        donorTints.Should().NotBeEmpty("the FaceGen carries HairTint brows and hair shapes");
        donorTints.Should().OnlyContain(t => Approximately(t, FaceGenHairTint));
    }

    [Fact]
    public void RewriteTexturePathsRewritesOneSlotOfTheRealFaceGenAndLeavesTheRest()
    {
        if (FoxGlove(output, FoxGloveFaceGen) is not { } source)
        {
            return;
        }

        using var tmp = new TempDir();
        string path = Stage(tmp, source);
        List<string> before = Textures(path);
        before.Should().NotBeEmpty();
        string victim = before[0];
        string isolated = AssetHandler.InsertIsolationPrefix(victim, "IsolationTest");

        NifHandler.RewriteTexturePaths(path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [victim] = isolated }).Should().BeGreaterThan(0);

        List<string> after = Textures(path);
        after.Should().Contain(p => string.Equals(p, isolated, StringComparison.OrdinalIgnoreCase));
        after.Should().NotContain(p => string.Equals(p, victim, StringComparison.OrdinalIgnoreCase));
        foreach (string untouched in before.Skip(1))
        {
            after.Should().Contain(p => string.Equals(p, untouched, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void RewriteCopiedFaceTintPathRepointsTheRealDonorTintAcrossSlashSpellings()
    {
        if (FoxGlove(output, FoxGloveFaceGen) is not { } source)
        {
            return;
        }

        using var tmp = new TempDir();
        string path = Stage(tmp, source);
        List<string> before = Textures(path);
        string donorTint = before.Should().ContainSingle(p => p.Replace('/', '\\').Contains(@"\facegendata\facetint\", StringComparison.OrdinalIgnoreCase)).Subject;
        string stored = donorTint.Replace('\\', '/');
        if (stored != donorTint)
        {
            NifHandler.RewriteTexturePaths(path, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [donorTint] = stored }).Should().BeGreaterThan(0);
        }

        string normalized = donorTint.Replace('/', '\\');
        string targetTint = normalized[..(normalized.LastIndexOf('\\') + 1)] + "00013b99.dds";

        AssetHandler.RewriteCopiedFaceTintPath(path, donorTint, targetTint).Should().BeGreaterThan(0);

        List<string> after = Textures(path);
        after.Should().Contain(p => string.Equals(p, targetTint, StringComparison.OrdinalIgnoreCase));
        after.Should().NotContain(p => string.Equals(p, stored, StringComparison.OrdinalIgnoreCase));
        foreach (string untouched in before.Where(p => !string.Equals(p, donorTint, StringComparison.OrdinalIgnoreCase)))
        {
            after.Should().Contain(p => string.Equals(p, untouched, StringComparison.OrdinalIgnoreCase), "only the tint slot may change");
        }
    }

    [Fact]
    public void FaceGenHairAtZeroMaterialAlphaIsNotDrawnInGame()
    {
        if (Hpno(output, HpnoVictorianFaceGen) is not { } faceGen)
        {
            return;
        }

        IReadOnlyList<(string ShapeName, IReadOnlyList<string> TexturePaths, bool DrawnInGame)> byShape = NifHandler.GetTexturesByShape(faceGen);

        byShape.Should().NotBeEmpty();
        foreach (string hairShape in new[] { "0Victorian", "0VictorianHL" })
        {
            (string ShapeName, IReadOnlyList<string> TexturePaths, bool DrawnInGame) shape = byShape.SingleOrDefault(s => s.ShapeName == hairShape);
            shape.ShapeName.Should().Be(hairShape, $"the specimen must still contain '{hairShape}'");
            shape.TexturePaths.Should().Contain(p => p.Contains("victorian", StringComparison.OrdinalIgnoreCase));
            shape.DrawnInGame.Should().BeFalse($"'{hairShape}' sits at material alpha 0 under an NiAlphaProperty; the wig supplies the visible hair");
        }

        byShape.Single(s => s.ShapeName == "00KLH_FemaleHeadImperial").DrawnInGame.Should().BeTrue("the opaque face must stay reportable");
    }

    [Fact]
    public void WornWigShapesAreDrawnInGame()
    {
        if (Hph(output, HphJackdaw) is not { } wig)
        {
            return;
        }

        IReadOnlyList<(string ShapeName, IReadOnlyList<string> TexturePaths, bool DrawnInGame)> byShape = NifHandler.GetTexturesByShape(wig);

        byShape.Should().NotBeEmpty();
        foreach (string wigShape in new[] { "Hair", "HairLine" })
        {
            byShape.Should().ContainSingle(s => s.ShapeName == wigShape).Which.DrawnInGame.Should()
                .BeTrue($"'{wigShape}' is worn geometry at full material alpha; transparency machinery alone must never suppress a shape");
        }
    }

    private static List<string> Textures(string path) => NifHandler.GetTexturesByShape(path).SelectMany(s => s.TexturePaths).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static List<(float R, float G, float B)> BakeAndReadWigTints(string faceGenSource, string wig, string[] donorHair, WigHairTintMode mode, (float R, float G, float B)? record)
    {
        using var tmp = new TempDir();
        (string faceGen, Dictionary<string, string> renames, int baked) = BakeOntoTemp(tmp, faceGenSource, wig, TintBake(wig, donorHair, mode, record));
        baked.Should().BeGreaterThan(0);
        return ReadHairTints(faceGen, renames.ContainsValue);
    }
}
