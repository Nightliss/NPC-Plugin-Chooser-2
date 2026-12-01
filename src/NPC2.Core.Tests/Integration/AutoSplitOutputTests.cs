using Autofac;
using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Analysis;
using Mutagen.Bethesda.Skyrim;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Integration;

/// <summary>
/// End-to-end coverage for Mutagen's automatic master-splitting (the <c>AutoSplitOutput</c>
/// feature) at the write + discovery layer, without needing a real Skyrim install.
///
/// The over-limit scenario is synthesised the way a heavy SkyPatcher run produces it: an output
/// plugin "NPCTest.esp" with <see cref="MasterCount"/> new NPCs, each carrying a single distinct
/// master dependency (a Race FormLink into "Master{i}.esp"). That is &gt; 255 masters, so the exact
/// builder chain the patcher uses (<c>BeginWrite.ToPath(..).WithLoadOrder(..).WithAutoSplit()</c>)
/// splits it into "NPCTest.esp" + "NPCTest_2.esp" (+ ...). Each new NPC clusters with its master,
/// so surrogate-style records spread across the sibling files exactly as real ones would.
///
/// Joins the integration collection so it runs serially with the other environment-touching tests.
/// </summary>
[Collection(StaticStateGroup.Name)]
public class AutoSplitOutputTests
{
    private const int MasterCount = 300; // comfortably over the 255-master limit -> forces a split

    private static ModKey OutputKey => ModKey.FromName("NPCTest", ModType.Plugin);

    /// <summary>
    /// Builds an output mod that masters to <see cref="MasterCount"/> distinct plugins by giving each
    /// of that many new NPCs a Race FormLink into a distinct "Master{i}.esp". Returns the master keys
    /// (the load order the write needs for master ordering).
    /// </summary>
    private static SkyrimMod BuildOverLimitOutput(out List<ModKey> masters)
    {
        var mod = new SkyrimMod(OutputKey, SkyrimRelease.SkyrimSE);
        masters = new List<ModKey>();
        for (int i = 0; i < MasterCount; i++)
        {
            var master = ModKey.FromName($"Master{i}", ModType.Plugin);
            masters.Add(master);
            Npc npc = mod.Npcs.AddNew();
            npc.EditorID = $"Surrogate{i}";
            npc.Race.SetTo(new FormKey(master, 0x800)); // exactly one master dependency per record
        }
        return mod;
    }

    private static async Task WriteWithAutoSplitAsync(SkyrimMod mod, string path, IEnumerable<ModKey> masters,
        ModKey[]? extraMasters = null)
    {
        // Mirror src/NPC2.Core/Services/Patcher.cs's write chain. WithLoadOrder must be given LOADED mods (not bare
        // ModKeys) so the builder knows each master's style without a data folder - matching how the
        // patcher passes the environment's real load order. Empty stand-ins are enough here.
        // extraMasters mirrors the runtime-asset-dependency masters the patcher unions in via
        // WithExtraIncludedMasters (an empty array is the patcher's common no-dependency case).
        ISkyrimModGetter[] loadOrder = masters
            .Select(mk => (ISkyrimModGetter)new SkyrimMod(mk, SkyrimRelease.SkyrimSE))
            .ToArray();
        await mod.BeginWrite
            .ToPath(path)
            .WithLoadOrder(loadOrder)
            .WithExtraIncludedMasters(extraMasters ?? System.Array.Empty<ModKey>())
            .WithAutoSplit()
            .WriteAsync();
    }

    [Fact]
    public async Task BuildSplitFormKeyRemapMapsMovedRecordsToTrueFilesAgainstGroundTruth()
    {
        using var tmp = new TempDir();
        SkyrimMod mod = BuildOverLimitOutput(out List<ModKey>? masters);
        string path = Path.Combine(tmp.Path, mod.ModKey.FileName);
        await WriteWithAutoSplitAsync(mod, path, masters);

        // Ground truth: for every non-base sibling, each record mastered to that sibling was
        // originally "NPCTest.esp|ID" (same local id) and now lives at "<sibling>|ID".
        var expected = new Dictionary<FormKey, FormKey>();
        foreach (Noggog.FilePath fp in MultiModFileAnalysis.GetSplitModFiles(new ModPath(mod.ModKey, path)))
        {
            var fileModKey = ModKey.FromFileName(Path.GetFileName((string)fp));
            if (fileModKey.Equals(mod.ModKey))
            {
                continue; // base file keeps the original key -> no remap
            }

            using ISkyrimModDisposableGetter cluster = SkyrimMod.CreateFromBinaryOverlay((string)fp, SkyrimRelease.SkyrimSE);
            foreach (Mutagen.Bethesda.Plugins.Records.IMajorRecordGetter rec in cluster.EnumerateMajorRecords())
            {
                if (!rec.FormKey.ModKey.Equals(fileModKey))
                {
                    continue; // skip overrides; new records only
                }

                expected[new FormKey(mod.ModKey, rec.FormKey.ID)] = rec.FormKey;
            }
        }
        expected.Should().NotBeEmpty("the splitter must place some records into numbered siblings");

        // Exercise the REAL private helper on a Patcher (Invalid env is enough: the helper only reads
        // OutputMod.ModKey + SkyrimVersion).
        EnvironmentStateProvider env = MutagenFixtures.InvalidEnv(outputPluginName: "NPCTest");
        env.OutputMod = new SkyrimMod(OutputKey, SkyrimRelease.SkyrimSE);
        using Autofac.IContainer container = CliComposition.Build(new Settings(), env, new ConsolePatchHost(verbose: false, strict: false));
        Patcher patcher = container.Resolve<Patcher>();

        IReadOnlyDictionary<FormKey, FormKey>? actual = Reflect.Invoke<IReadOnlyDictionary<FormKey, FormKey>?>(patcher, "BuildSplitFormKeyRemap", path);

        actual.Should().NotBeNull("a split occurred, so the helper must return a remap");
        actual!.Should().BeEquivalentTo(expected, "the helper must map every moved record to its true file");
        // Sanity: ids preserved, and nothing points back at the base plugin.
        foreach ((FormKey orig, FormKey mapped) in actual!)
        {
            mapped.ID.Should().Be(orig.ID);
            mapped.ModKey.Should().NotBe(mod.ModKey);
        }
    }

    [Fact]
    public async Task BuildSplitFormKeyRemapWhenNotSplitReturnsNull()
    {
        // A small mod that never trips the master limit: no split files, so no remap.
        using var tmp = new TempDir();
        var mod = new SkyrimMod(OutputKey, SkyrimRelease.SkyrimSE);
        Npc npc = mod.Npcs.AddNew();
        npc.EditorID = "Solo";
        string path = Path.Combine(tmp.Path, mod.ModKey.FileName);
        await WriteWithAutoSplitAsync(mod, path, System.Array.Empty<ModKey>());

        EnvironmentStateProvider env = MutagenFixtures.InvalidEnv(outputPluginName: "NPCTest");
        env.OutputMod = new SkyrimMod(OutputKey, SkyrimRelease.SkyrimSE);
        using Autofac.IContainer container = CliComposition.Build(new Settings(), env, new ConsolePatchHost(verbose: false, strict: false));

        Reflect.Invoke<IReadOnlyDictionary<FormKey, FormKey>?>(container.Resolve<Patcher>(), "BuildSplitFormKeyRemap", path)
            .Should().BeNull("a single-file output needs no remap");
    }
}
