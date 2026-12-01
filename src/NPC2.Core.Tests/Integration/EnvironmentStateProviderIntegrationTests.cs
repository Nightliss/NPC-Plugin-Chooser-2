using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services;
using NPC2.Core.Tests.GoldenOutput;
using Xunit;

namespace NPC2.Core.Tests.Integration;

[Collection(StaticStateGroup.Name)]
public class EnvironmentStateProviderIntegrationTests(GoldenEnvFixture fixture) : IClassFixture<GoldenEnvFixture>
{
    [Fact]
    public void TryGetPluginIndexUnknownPluginReturnsFalse()
    {
        if (!fixture.Available)
        {
            Console.WriteLine("SKIPPED: " + fixture.SkipReason);
            return;
        }

        fixture.Env!.Provider.TryGetPluginIndex(ModKey.FromFileName("ZZZ_DoesNotExist_123.esp"), out _).Should().BeFalse();
    }

    [Fact]
    public void InvalidProviderReportsInvalidStatusAndEmptyLoadOrder()
    {
        EnvironmentStateProvider p = MutagenFixtures.InvalidEnv();
        p.Status.Should().Be(EnvironmentStateProvider.EnvironmentStatus.Invalid);
        p.LinkCache.Should().BeNull();
        p.LoadOrder!.ListedOrder.Should().BeEmpty();
    }
}
