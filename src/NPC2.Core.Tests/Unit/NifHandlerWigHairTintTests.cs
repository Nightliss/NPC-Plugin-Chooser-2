using FluentAssertions;
using NiflySharp;
using NiflySharp.Enums;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;
using static NPC2.Core.Tests.NifFixtures;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// The hair-tint leg of <see cref="NifHandler.BakeWigIntoFaceGen"/> (<see cref="WigHairTintMode"/>): baking a wig
/// takes it out of RaceMenu's reach, so its placeholder tint would freeze unless the NPC's hair color is written in.
/// </summary>
public class NifHandlerWigHairTintTests
{
    private static readonly (float R, float G, float B) FaceGenHairTint = (0.5176f, 0.4157f, 0.3529f);
    private static readonly (float R, float G, float B) PlaceholderTint = (0.1333f, 0.1333f, 0.1333f);
    private static readonly (float R, float G, float B) NeutralTint = (1f, 1f, 1f);
    private static readonly (float R, float G, float B) RecordHairColor = (0.75f, 0.25f, 0.10f);

    private static bool Approximately((float R, float G, float B) a, (float R, float G, float B) b) =>
        Math.Abs(a.R - b.R) < 0.002f && Math.Abs(a.G - b.G) < 0.002f && Math.Abs(a.B - b.B) < 0.002f;

    private static string BrowsFaceGen(TempDir tmp) => BuildFaceGenNif(tmp, "facegen.nif",
        new ShapeSpec("Head"), new ShapeSpec("Brows", HairTint: FaceGenHairTint));

    private static string Wig(TempDir tmp, (float R, float G, float B) tint) =>
        BuildShapesNif(tmp, "wig.nif", new ShapeSpec("Hair", HairTint: tint));

    private static List<(float R, float G, float B)> BakedWigTints(TempDir tmp, string faceGen, string wig,
        WigHairTintMode mode, (float R, float G, float B)? record)
    {
        int baked = NifHandler.BakeWigIntoFaceGen(new NifHandler.WigBakeInstruction(faceGen, wig,
            BuildRenames("NPC2Wig_", "Hair"), [], null,
            SynthesizeHairPartitionIfNoDonor: true, HairTintMode: mode, HairTintRgb: record));
        baked.Should().BeGreaterThan(0);
        return ReadHairTints(faceGen, n => n == "NPC2Wig_Hair");
    }

    private static List<(float R, float G, float B)> ReadHairTints(string path, Func<string, bool> nameFilter)
    {
        var nif = new NifFile();
        nif.Load(path).Should().Be(0);
        return nif.GetShapes()
            .Where(s => nameFilter(s.Name!.String))
            .Select(s => nif.GetBlock<NiflySharp.Blocks.BSLightingShaderProperty>(s.ShaderPropertyRef))
            .Where(p => p is { ShaderType_SK_FO4: BSLightingShaderType.HairTint })
            .Select(p => (p!.HairTintColor.R, p.HairTintColor.G, p.HairTintColor.B))
            .ToList();
    }

    [Theory]
    [InlineData(WigHairTintMode.Auto)]
    [InlineData(WigHairTintMode.Always)]
    public void PlaceholderTintIsOverwrittenWithTheFaceGensOwnHairColorEvenWhenTheRecordDisagrees(WigHairTintMode mode)
    {
        using var tmp = new TempDir();

        List<(float R, float G, float B)> tints = BakedWigTints(tmp, BrowsFaceGen(tmp), Wig(tmp, PlaceholderTint), mode, RecordHairColor);

        tints.Should().ContainSingle().Which.Should().Match<(float R, float G, float B)>(t => Approximately(t, FaceGenHairTint));
    }

    [Fact]
    public void NeverLeavesPlaceholderTintUntouched()
    {
        using var tmp = new TempDir();

        BakedWigTints(tmp, BrowsFaceGen(tmp), Wig(tmp, PlaceholderTint), WigHairTintMode.Never, RecordHairColor)
            .Should().ContainSingle().Which.Should().Match<(float R, float G, float B)>(t => Approximately(t, PlaceholderTint));
    }

    [Fact]
    public void NoFaceGenHairShapeFallsBackToTheRecordColorDoubled()
    {
        using var tmp = new TempDir();
        string bald = BuildFaceGenNif(tmp, "bald.nif", new ShapeSpec("Head"));

        BakedWigTints(tmp, bald, Wig(tmp, PlaceholderTint), WigHairTintMode.Auto, RecordHairColor)
            .Should().ContainSingle().Which.Should().Match<(float R, float G, float B)>(t => Approximately(t, NifHandler.HclrToFaceGenTint(RecordHairColor)));
    }

    [Fact]
    public void AutoLeavesNeutralWhiteTintUntouchedButAlwaysOverwritesIt()
    {
        using var tmp = new TempDir();
        string wig = Wig(tmp, NeutralTint);
        string auto = BrowsFaceGen(tmp);
        BakedWigTints(tmp, auto, wig, WigHairTintMode.Auto, RecordHairColor)
            .Should().ContainSingle().Which.Should().Match<(float R, float G, float B)>(t => Approximately(t, NeutralTint));

        using var tmp2 = new TempDir();
        BakedWigTints(tmp2, BrowsFaceGen(tmp2), Wig(tmp2, NeutralTint), WigHairTintMode.Always, RecordHairColor)
            .Should().ContainSingle().Which.Should().Match<(float R, float G, float B)>(t => Approximately(t, FaceGenHairTint));
    }

    [Fact]
    public void AlwaysDoesNotRetintTheFaceGensOwnHairTintShapes()
    {
        using var tmp = new TempDir();
        string faceGen = BrowsFaceGen(tmp);
        BakedWigTints(tmp, faceGen, Wig(tmp, PlaceholderTint), WigHairTintMode.Always, RecordHairColor);

        ReadHairTints(faceGen, n => n == "Brows").Should().ContainSingle()
            .Which.Should().Match<(float R, float G, float B)>(t => Approximately(t, FaceGenHairTint));
    }

    [Fact]
    public void HclrToFaceGenTintDoublesAndClamps()
    {
        Approximately(NifHandler.HclrToFaceGenTint((56 / 255f, 59 / 255f, 44 / 255f)), (112 / 255f, 118 / 255f, 88 / 255f)).Should().BeTrue();
        NifHandler.HclrToFaceGenTint((0.9f, 0.5f, 0.1f)).Should().Be((1f, 1f, 0.2f), "channels saturate rather than exceed 1");
    }

    [Fact]
    public void GetFaceGenHairTintReadsTheBakedHairColorAndIsNullForAMissingFile()
    {
        using var tmp = new TempDir();

        Approximately(NifHandler.GetFaceGenHairTint(BrowsFaceGen(tmp))!.Value, FaceGenHairTint).Should().BeTrue();
        NifHandler.GetFaceGenHairTint(tmp.Combine("no-such-facegen.nif")).Should().BeNull();
    }
}
