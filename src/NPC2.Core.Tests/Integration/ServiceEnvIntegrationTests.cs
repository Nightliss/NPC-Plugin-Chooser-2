using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Tests.GoldenOutput;
using Xunit;

namespace NPC2.Core.Tests.Integration;

/// <summary>Backend plugin resolution driven against the golden-map game; skips without it.</summary>
[Collection(StaticStateGroup.Name)]
public class ServiceEnvIntegrationTests(GoldenEnvFixture fixture) : IClassFixture<GoldenEnvFixture>
{
    private static readonly ModKey Skyrim = ModKey.FromFileName("Skyrim.esm");
    private static readonly ModKey Dawnguard = ModKey.FromFileName("Dawnguard.esm");

    private PluginProvider? NewProvider()
    {
        if (fixture.Available)
        {
            return new PluginProvider(fixture.Env!.Provider, new Settings());
        }

        Console.WriteLine("SKIPPED: " + fixture.SkipReason);
        return null;
    }

    [Fact]
    public void PluginProviderTryGetPluginResolvesVanillaPluginFromDataFolder()
    {
        using PluginProvider? provider = NewProvider();
        if (provider == null)
        {
            return;
        }

        provider.TryGetPlugin(Skyrim, null, out ISkyrimModGetter? plugin, out string? path, asReadOnly: true)
            .Should().BeTrue("Skyrim.esm lives in the Data folder");
        plugin!.ModKey.Should().Be(Skyrim);
        path.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void PluginProviderGetMasterPluginsReturnsDeclaredMasters()
    {
        using PluginProvider? provider = NewProvider();
        provider?.GetMasterPlugins(Dawnguard, null).Should().Contain(Skyrim);
    }

    [Fact]
    public void PluginProviderTryGetPluginUnresolvablePluginReturnsFalse()
    {
        using PluginProvider? provider = NewProvider();
        if (provider == null)
        {
            return;
        }

        provider.TryGetPlugin(ModKey.FromFileName("ZZZ_NoSuchPlugin_987.esp"), null, out ISkyrimModGetter? plugin, out _).Should().BeFalse();
        plugin.Should().BeNull();
    }
}
