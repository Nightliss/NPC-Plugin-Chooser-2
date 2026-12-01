using NPC2.Core.Services;
using NPC2.Core.Tests.GoldenOutput;
using Xunit.Abstractions;

namespace NPC2.Core.Tests;

internal static class NifSpecimens
{
    internal const string FoxGloveFaceGen = @"meshes\actors\character\FaceGenData\FaceGeom\018auri.esp\00000D63.NIF";
    internal const string FoxGloveWig = @"meshes\actors\FoxGlove Auri\Wig\22a_1.nif";
    internal const string FoxGloveWigXml = @"meshes\actors\FoxGlove Auri\Wig\22a.xml";
    internal const string HphAnchor = @"meshes\Wigs\Female\Anchor.nif";
    internal const string HpnoBaldFaceGen = @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013261.NIF";
    internal const string HpnoVictorianFaceGen = @"meshes\actors\character\FaceGenData\FaceGeom\Skyrim.esm\00013BB9.NIF";
    internal const string HphJackdaw = @"meshes\Wigs\Female\Jackdaw.nif";

    internal static string? FoxGlove(ITestOutputHelper output, string relativePath) =>
        Resolve(output, relativePath, s => s.FoxGloveAuri);

    internal static string? Hph(ITestOutputHelper output, string relativePath) =>
        Resolve(output, relativePath, s => s.HphResources);

    internal static string? Hpno(ITestOutputHelper output, string relativePath) =>
        Resolve(output, relativePath, s => s.Hpno);

    internal static string Stage(TempDir tmp, string source)
    {
        string dest = tmp.Combine(Path.GetFileName(source));
        File.Copy(source, dest);
        return dest;
    }

    private static readonly Lazy<(GoldenOutputConfig.SpecimenPaths? Paths, string Skip)> Section = new(() =>
        GoldenOutputConfig.TryLoadSpecimens(out GoldenOutputConfig.SpecimenPaths? paths, out string skip) ? (paths, string.Empty) : (null, skip));

    private static string? Resolve(ITestOutputHelper output, string relativePath, Func<GoldenOutputConfig.SpecimenPaths, string> root)
    {
        if (Section.Value.Paths is not { } specimens)
        {
            output.WriteLine("SKIPPED: " + Section.Value.Skip);
            return null;
        }

        string? path = CaseInsensitivePath.ResolveFile(root(specimens), relativePath);
        if (path == null)
        {
            output.WriteLine($"SKIPPED: specimen '{relativePath}' not found under '{root(specimens)}'.");
        }

        return path;
    }
}
