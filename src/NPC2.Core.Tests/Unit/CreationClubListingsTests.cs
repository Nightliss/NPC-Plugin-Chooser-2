using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Skyrim.ccc discovery for installs Mutagen's registry/Steam locator can't find (moved drive,
/// renamed folder). Mutagen 0.54 builds the .ccc path from that locator even when given a target
/// Data folder, so without the injection the free CC plugins (ccBGSSSE001-Fish.esm, ...) drop out
/// of the load order and mods mastering them are skipped as having a missing master.
/// </summary>
public class CreationClubListingsTests : IDisposable
{
    private readonly TempDir _temp = new("ccc");
    private readonly string _gameDir;
    private readonly string _dataDir;

    public CreationClubListingsTests()
    {
        _gameDir = _temp.Path;
        _dataDir = _temp.Dir("Data");
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _temp.Dispose();
    }

    [Fact]
    public void FindNextToReturnsCccInDataFolderParent()
    {
        string ccc = Path.Combine(_gameDir, "Skyrim.ccc");
        File.WriteAllText(ccc, "ccBGSSSE001-Fish.esm\r\n");

        EnvironmentStateProvider.FindCreationClubListingsNextTo(_dataDir).Should().Be(ccc);
        EnvironmentStateProvider.FindCreationClubListingsNextTo(_dataDir + "\\").Should().Be(ccc);
    }

    [Fact]
    public void FindNextToReturnsNullWhenAbsentOrUnset()
    {
        EnvironmentStateProvider.FindCreationClubListingsNextTo(_dataDir).Should().BeNull();
        EnvironmentStateProvider.FindCreationClubListingsNextTo(null).Should().BeNull();
        EnvironmentStateProvider.FindCreationClubListingsNextTo("").Should().BeNull();
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public void GetCreationClubPluginsParsesEitherLineEnding(string newline)
    {
        string ccc = Path.Combine(_gameDir, "Skyrim.ccc");
        File.WriteAllText(ccc, string.Join(newline,
            "ccBGSSSE001-Fish.esm", "ccQDRSSE001-SurvivalMode.esl", "ccBGSSSE025-AdvDSGS.esm", ""));

        var provider = new EnvironmentStateProvider() { CreationClubListingsFilePath = ccc };

        provider.GetCreationClubPlugins().Should().BeEquivalentTo(new[]
        {
            ModKey.FromFileName("ccBGSSSE001-Fish.esm"),
            ModKey.FromFileName("ccQDRSSE001-SurvivalMode.esl"),
            ModKey.FromFileName("ccBGSSSE025-AdvDSGS.esm"),
        });
    }

    /// <summary>
    /// End-to-end against Mutagen's real builder. The probe plugin's name is one no real
    /// Skyrim.ccc lists, so on a machine whose registry DOES locate a Skyrim install the control
    /// build still can't pick it up; only the injected .ccc can put it in the load order.
    /// </summary>
    [Fact]
    public void InjectedCccPutsCcPluginIntoLoadOrder()
    {
        var probe = ModKey.FromFileName("ccNPC2Test001-Probe.esm");
        WriteEmptyPlugin("Skyrim.esm");
        WriteEmptyPlugin(probe.FileName);
        string ccc = Path.Combine(_gameDir, "Skyrim.ccc");
        File.WriteAllText(ccc, probe.FileName + "\n");

        GameEnvironmentBuilder<ISkyrimMod, ISkyrimModGetter> NewBuilder() =>
            GameEnvironment.Typical.Builder<ISkyrimMod, ISkyrimModGetter>(GameRelease.SkyrimSE)
                .WithTargetDataFolder(_dataDir);

        using (IGameEnvironment<ISkyrimMod, ISkyrimModGetter> control = NewBuilder().Build())
        {
            control.LoadOrder.ContainsKey(probe).Should().BeFalse(
                "Mutagen's own .ccc lookup ignores the target Data folder");
        }

        using IGameEnvironment<ISkyrimMod, ISkyrimModGetter> env = EnvironmentStateProvider
            .WithCreationClubListingsPath(NewBuilder(), EnvironmentStateProvider.FindCreationClubListingsNextTo(_dataDir))
            .Build();

        env.LoadOrder.ContainsKey(probe).Should().BeTrue();
        ((string?)env.CreationClubListingsFilePath).Should().Be(ccc);
    }

    private void WriteEmptyPlugin(string fileName)
    {
        var mod = new SkyrimMod(ModKey.FromFileName(fileName), SkyrimRelease.SkyrimSE);
        mod.BeginWrite.ToPath(Path.Combine(_dataDir, fileName))
            .WithLoadOrderFromHeaderMasters().WithNoDataFolder().Write();
    }
}
