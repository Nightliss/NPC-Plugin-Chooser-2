using FluentAssertions;
using NPC2.Core.Models;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Core.Tests.GoldenOutput;

/// <summary>
/// End-to-end smoke test: runs the headless patcher for a single combo and verifies it produces an output
/// plugin, a token file and assets. Proves the full pipeline (env -&gt; screening -&gt; RunPatchingLogic -&gt;
/// asset copy -&gt; save) works headlessly before the full comparison suite relies on it.
/// </summary>
[Collection("CaseInsensitivePath")]
public class GoldenPatchSmokeTests
{
    private readonly ITestOutputHelper _output;
    public GoldenPatchSmokeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task CreateAndPatchIncludeProducesPluginTokenAndAssets()
    {
        if (!GoldenOutputConfig.TryLoad(out GoldenOutputConfig? config, out string? skip))
        {
            _output.WriteLine("SKIPPED: " + skip);
            return;
        }

        List<string> missingMods = config!.MissingSelectionMods();
        if (missingMods.Count > 0)
        {
            _output.WriteLine($"SKIPPED: mod(s) not installed: {string.Join(", ", missingMods)}.");
            return;
        }

        GoldenCombo combo = GoldenCombos.All.First(c => c.Index == 2); // CreateAndPatch / Include / non-SkyPatcher
        string outDir = Path.Combine(Path.GetTempPath(), "NpcGoldenSmoke_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);

        try
        {
            if (!GoldenEnvironmentBuilder.TryBuild(config!, outDir, "NPC", out GoldenEnvironment? env, out string? envSkip))
            {
                _output.WriteLine("SKIPPED: " + envSkip);
                return;
            }

            using GoldenEnvironment goldenEnv = env!;

            Settings settings = GoldenComboSettingsBuilder.Build(config!, combo, outDir);
            GoldenPatchResult result = await GoldenPatchRunner.RunAsync(goldenEnv.Provider, settings);

            _output.WriteLine($"Outcome {result.Outcome}; {result.InvalidSelections.Count} invalid.");
            foreach (string inv in result.InvalidSelections)
            {
                _output.WriteLine("  INVALID: " + inv);
            }

            string pluginPath = Path.Combine(outDir, "NPC.esp");
            string tokenPath = Path.Combine(outDir, "NPC_Token.json");

            File.Exists(pluginPath).Should().BeTrue("the output plugin must be written. Log tail:\n" + Tail(result.Log));
            File.Exists(tokenPath).Should().BeTrue("the token file must be written");


            int meshes = Directory.Exists(Path.Combine(outDir, "meshes"))
                ? Directory.GetFiles(Path.Combine(outDir, "meshes"), "*", SearchOption.AllDirectories).Length : 0;
            int textures = Directory.Exists(Path.Combine(outDir, "textures"))
                ? Directory.GetFiles(Path.Combine(outDir, "textures"), "*", SearchOption.AllDirectories).Length : 0;
            _output.WriteLine($"Assets: {meshes} meshes, {textures} textures.");
            (meshes + textures).Should().BeGreaterThan(0, "appearance assets should have been copied");

            result.Log.Should().NotContain("FATAL SAVE ERROR");
        }
        finally
        {
            try { if (Directory.Exists(outDir)) { Directory.Delete(outDir, true); } } catch { /* best effort */ }
        }
    }

    private static string Tail(string log)
    {
        string[] lines = log.Split('\n');
        return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 25)));
    }
}
