using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using Autofac;
using Avalonia.Headless.XUnit;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Integration;

/// <summary>
/// Each tile subscribes to the SingleInstance <c>NpcConsistencyProvider</c>, which roots it for the life of
/// the app, so browsing away from an NPC must dispose that NPC's tiles. Asserts the disposal contract
/// rather than reachability: a tile's initial image load keeps it reachable regardless.
/// </summary>
[Collection(StaticStateGroup.Name)]
public sealed class NpcBrowseDisposalTests : IDisposable
{
    private readonly GuiHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static bool IsTileDisposed(NpcsMenuMugshotViewModel tile) =>
        Reflect.GetField<CompositeDisposable>(tile, "_disposables").IsDisposed;

    private static ObservableCollection<NpcsMenuMugshotViewModel> WaitForTiles(NpcSelectionBarViewModel bar, ObservableCollection<NpcsMenuMugshotViewModel>? previous)
    {
        GuiHarness.WaitUntil(() => bar.CurrentNpcAppearanceMods != null && !ReferenceEquals(bar.CurrentNpcAppearanceMods, previous)).Should().BeTrue();
        return bar.CurrentNpcAppearanceMods!;
    }

    [AvaloniaFact]
    public void BrowsingAwayDisposesThePreviousNpcsTiles()
    {
        IContainer container = _harness.Build();
        NpcSelectionBarViewModel bar = container.Resolve<NpcSelectionBarViewModel>();
        ModsViewModel mods = container.Resolve<ModsViewModel>();
        NpcsMenuSelectionViewModel richNpc = _harness.NewNpc(bar, "Lydia", 0xA2C8E);
        NpcsMenuSelectionViewModel otherNpc = _harness.NewNpc(bar, "Ulfric", 0x13BBF);
        foreach (string name in new[] { "Mod One", "Mod Two", "Mod Three" })
        {
            richNpc.AppearanceMods.Add(_harness.AddMod(mods, name));
        }

        bar.SelectedNpc = richNpc;
        ObservableCollection<NpcsMenuMugshotViewModel> richTiles = WaitForTiles(bar, null);
        NpcsMenuMugshotViewModel[] tiles = richTiles.ToArray();
        tiles.Should().HaveCountGreaterThan(1);
        tiles.Should().OnlyContain(t => !IsTileDisposed(t), "the displayed NPC's tiles must stay live");

        bar.SelectedNpc = otherNpc;
        WaitForTiles(bar, richTiles);

        tiles.Should().OnlyContain(t => IsTileDisposed(t));
    }
}
