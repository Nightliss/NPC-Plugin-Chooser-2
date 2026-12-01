using System.Reactive.Disposables;
using Autofac;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Integration;

/// <summary>
/// A <see cref="ModSettingViewModel"/> subscribes to the SingleInstance <c>SettingsViewModel</c>, so
/// dropping one from <see cref="ModsViewModel"/>'s list without disposing it leaves it rooted for the
/// life of the app. Every removal path must dispose the removed entry.
/// </summary>
[Collection(StaticStateGroup.Name)]
public sealed class ModSettingDisposalTests : IDisposable
{
    private readonly GuiHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static bool IsDisposed(ModSettingViewModel vm) =>
        Reflect.GetField<CompositeDisposable>(vm, "_disposables").IsDisposed;

    private (ModsViewModel Mods, ModSettingViewModel Entry) AddProbeEntry(string displayName)
    {
        ModsViewModel mods = _harness.Build().Resolve<ModsViewModel>();
        return (mods, _harness.AddMod(mods, displayName));
    }

    [AvaloniaFact]
    public void RemoveModSettingDisposesTheRemovedVm()
    {
        (ModsViewModel mods, ModSettingViewModel entry) = AddProbeEntry("Disposal Probe");
        IsDisposed(entry).Should().BeFalse("an entry still in the list must not be disposed");

        mods.RemoveModSetting(entry).Should().BeTrue();
        mods.AllModSettings.Should().NotContain(entry);
        IsDisposed(entry).Should().BeFalse("the caller may be inside one of the entry's own commands");
        Dispatcher.UIThread.RunJobs();

        IsDisposed(entry).Should().BeTrue("an undisposed entry stays rooted by its singleton subscriptions");
    }

    [AvaloniaFact]
    public void RemoveThenReAddBeforeTheTickLeavesTheVmAlive()
    {
        (ModsViewModel mods, ModSettingViewModel entry) = AddProbeEntry("Re-add Probe");

        mods.RemoveModSetting(entry).Should().BeTrue();
        Reflect.GetField<List<ModSettingViewModel>>(mods, "_allModSettingsInternal").Add(entry);
        Dispatcher.UIThread.RunJobs();

        IsDisposed(entry).Should().BeFalse("the deferred dispose re-checks list membership");
    }
}
