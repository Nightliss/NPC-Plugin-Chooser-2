using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Core.Tests.GoldenOutput;

/// <summary>
/// Verifies the <see cref="GoldenEnvironmentBuilder"/> reproduces the reference-generation environment:
/// the active extras (USSEP, AI Overhaul) are loaded from their mod folders and participate in conflict
/// resolution, and the prior <c>NPC.esp</c> output is trimmed out. Skips gracefully when the local map
/// or a Skyrim SE install is unavailable.
/// </summary>
[Collection(StaticStateGroup.Name)]
public class GoldenEnvironmentTests : IClassFixture<GoldenEnvFixture>
{
    private readonly GoldenEnvFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GoldenEnvironmentTests(GoldenEnvFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    // Riverwood NPC: Dorthe (the RS Children Overhaul target). Stable vanilla FormKey.
    private static readonly FormKey Dorthe = FormKey.Factory("013477:Skyrim.esm");
    private static readonly ModKey Skyrim = ModKey.FromFileName("Skyrim.esm");

    [Fact]
    public void BuildInjectsActiveExtrasAndResolvesValidEnvironment()
    {
        if (!_fixture.Available)
        {
            _output.WriteLine("SKIPPED: " + _fixture.SkipReason);
            return;
        }

        GoldenEnvironment env = _fixture.Env!;
        EnvironmentStateProvider p = env.Provider;
        p.Status.Should().Be(EnvironmentStateProvider.EnvironmentStatus.Valid);
        p.LoadOrder!.ContainsKey(Skyrim).Should().BeTrue();

        var loaded = p.LoadOrder.ListedOrder.Select(l => l.ModKey).ToHashSet();
        GoldenOutputConfig config = _fixture.Config!;
        foreach (GoldenOutputConfig.EnvironmentPluginEntry entry in config.EnvironmentPlugins)
        {
            loaded.Should().Contain(ModKey.FromFileName(entry.Plugin));
        }

        env.InjectedExtraKeys.Should().HaveCount(config.EnvironmentPlugins.Count);
        if (env.MissingKeys.Count > 0)
        {
            _output.WriteLine("Missing (non-fatal) vanilla/CC keys: " +
                string.Join(", ", env.MissingKeys.Select(k => k.FileName.String)));
        }

        _output.WriteLine($"Resolved load order has {p.LoadOrder.ListedOrder.Count()} plugins.");
    }

    [Fact]
    public void PriorNpcEspIsTrimmedFromTheEnvironment()
    {
        if (!_fixture.Available)
        {
            _output.WriteLine("SKIPPED: " + _fixture.SkipReason);
            return;
        }

        GoldenEnvironment env = _fixture.Env!;
        EnvironmentStateProvider p = env.Provider;
        // The output mod is added by WithOutputMod; it must be the empty in-memory one, proving the
        // active on-disk NPC.esp (a prior output) was trimmed rather than mapped into the link cache.
        p.OutputMod.ModKey.Should().Be(env.OutputKey);
        p.OutputMod.Npcs.Count.Should().Be(0, "the prior NPC.esp output must be trimmed, not loaded");

        // The writable output is held in OutputMod (asserted above), not as a listing. Crucially the
        // prior on-disk NPC.esp contributes NO listing to the resolved order, so its stale records can
        // never win conflict resolution during patching.
        int staleNpcEspListings = p.LoadOrder!.ListedOrder.Count(l => l.ModKey == env.OutputKey);
        staleNpcEspListings.Should().Be(0, "the prior NPC.esp must be trimmed out of the resolved load order");
    }

    [Fact]
    public void DortheWinningOverrideComesFromTheLoadedOrderNotAStaleOutput()
    {
        if (!_fixture.Available)
        {
            _output.WriteLine("SKIPPED: " + _fixture.SkipReason);
            return;
        }

        GoldenEnvironment env = _fixture.Env!;
        EnvironmentStateProvider p = env.Provider;
        p.LinkCache!.TryResolveContext<INpc, INpcGetter>(Dorthe, out IModContext<ISkyrimMod, ISkyrimModGetter, INpc, INpcGetter>? ctx).Should().BeTrue(
            "Dorthe is a vanilla NPC present in the resolved load order");

        ModKey winner = ctx!.ModKey;
        _output.WriteLine($"Dorthe winning override source: {winner.FileName}");
        winner.Should().NotBe(env.OutputKey, "the winner must not be a stale NPC.esp output");

        var loaded = new HashSet<ModKey>(System.Linq.Enumerable.Select(p.LoadOrder!.ListedOrder, l => l.ModKey));
        loaded.Should().Contain(winner);
    }
}
