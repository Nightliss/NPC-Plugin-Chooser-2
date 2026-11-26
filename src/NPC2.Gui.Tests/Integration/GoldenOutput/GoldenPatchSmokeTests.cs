using System.IO;
using FluentAssertions;
using NPC2.Core.Models;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Gui.Tests.Integration.GoldenOutput;

/// <summary>
/// End-to-end smoke test: runs the headless patcher for a single combo and verifies it produces an output
/// plugin, a token file and assets. Proves the full pipeline (env -&gt; screening -&gt; RunPatchingLogic -&gt;
/// asset copy -&gt; save) works headlessly before the full comparison suite relies on it.
/// </summary>
[Collection(NpcChooserIntegrationCollection.Name)]
public class GoldenPatchSmokeTests
{
    private readonly ITestOutputHelper _output;
    public GoldenPatchSmokeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task CreateAndPatch_Include_ProducesPluginTokenAndAssets()
    {
        if (!GoldenOutputConfig.TryLoad(out GoldenOutputConfig? config, out string? skip))
        {
            _output.WriteLine("SKIPPED: " + skip);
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

            Settings settings = GoldenComboSettingsBuilder.Build(config!, combo, outDir);
            GoldenPatchResult result = await GoldenPatchRunner.RunAsync(env!.Provider, settings);

            _output.WriteLine($"Patched {result.PatchedTargets.Count} targets; {result.InvalidSelections.Count} invalid.");
            foreach (string inv in result.InvalidSelections)
            {
                _output.WriteLine("  INVALID: " + inv);
            }

            string pluginPath = Path.Combine(outDir, "NPC.esp");
            string tokenPath = Path.Combine(outDir, "NPC_Token.json");

            File.Exists(pluginPath).Should().BeTrue("the output plugin must be written. Log tail:\n" + Tail(result.Log));
            File.Exists(tokenPath).Should().BeTrue("the token file must be written");

            // CreateAndPatch keeps all 8 selections (no validator drop).
            result.PatchedTargets.Should().HaveCount(8);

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

    /// <summary>
    /// The NPC_Token.json marker is the self-output guard ModsViewModel keys on to skip this app's own output
    /// folder during appearance-mod scanning. It is written up front by RunPatchingLogic (not only at the
    /// end), so a crash or swallowed save failure between the plugin write and the final unified-token write
    /// cannot leave partial output on disk without the marker. Here we skip the final unified write to
    /// reproduce that interrupted state and assert the bootstrap marker is present regardless.
    /// </summary>
    [Fact]
    public async Task BootstrapTokenMarker_IsWritten_EvenWithoutFinalUnifiedWrite()
    {
        if (!GoldenOutputConfig.TryLoad(out GoldenOutputConfig? config, out string? skip))
        {
            _output.WriteLine("SKIPPED: " + skip);
            return;
        }

        GoldenCombo combo = GoldenCombos.All.First(c => c.Index == 2); // CreateAndPatch / Include / non-SkyPatcher
        string outDir = Path.Combine(Path.GetTempPath(), "NpcGoldenBootstrap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);

        try
        {
            if (!GoldenEnvironmentBuilder.TryBuild(config!, outDir, "NPC", out GoldenEnvironment? env, out string? envSkip))
            {
                _output.WriteLine("SKIPPED: " + envSkip);
                return;
            }

            Settings settings = GoldenComboSettingsBuilder.Build(config!, combo, outDir);
            GoldenPatchResult result = await GoldenPatchRunner.RunAsync(env!.Provider, settings, writeUnifiedToken: false);

            string tokenPath = Path.Combine(outDir, "NPC_Token.json");
            File.Exists(tokenPath).Should().BeTrue(
                "the bootstrap NPC_Token.json marker must exist even when the final unified write never runs, " +
                "so the app never consumes its own partial output. Log tail:\n" + Tail(result.Log));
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
