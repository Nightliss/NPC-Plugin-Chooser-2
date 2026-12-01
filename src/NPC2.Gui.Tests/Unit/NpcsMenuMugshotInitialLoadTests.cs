using Autofac;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

[Collection(StaticStateGroup.Name)]
public sealed class NpcsMenuMugshotInitialLoadTests : IDisposable
{
    private readonly GuiHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [AvaloniaFact]
    public void SizesSetBeforeTheInitialLoadCompletesSurviveIt()
    {
        using var release = new ManualResetEventSlim();
        for (int i = 0; i < Environment.ProcessorCount * 4; i++)
        {
            Task.Run(release.Wait);
        }

        NpcSelectionBarViewModel.AppearanceModFactory factory = _harness.Build().Resolve<NpcSelectionBarViewModel.AppearanceModFactory>();
        FormKey key = new(ModKey.FromNameAndExtension("Skyrim.esm"), 0xA2C8E);
        NpcsMenuMugshotViewModel tile = factory("Some Mod", "Lydia", key, key, null, null);
        tile.ImageWidth = 200;
        tile.ImageHeight = 240;

        release.Set();
        GuiHarness.WaitUntil(() => tile.OriginalDipWidth > 0).Should().BeTrue("the initial load must have landed");
        Thread.Sleep(200);

        tile.ImageWidth.Should().Be(200);
        tile.ImageHeight.Should().Be(240);
    }
}
