using Autofac;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using SkyRender.Avalonia.Character;
using SkyRender.Character;
using Xunit;
using static NPC2.Gui.Tests.TestSupport.ViewHelpers;

namespace NPC2.Gui.Tests.Views;

[Collection(StaticStateGroup.Name)]
public sealed class CharacterViewerPanelTests : IDisposable
{
    private readonly GuiHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private (T Panel, VM_CharacterViewer Vm) ShowPanel<T>() where T : Control, new()
    {
        VM_CharacterViewer vm = _harness.Build().Resolve<VM_CharacterViewer>();
        var panel = new T { DataContext = vm };
        Show(new Window { Width = 1400, Height = 600, Content = panel });
        return (panel, vm);
    }

    [AvaloniaFact]
    public void LightingLayoutComboListsViewModelLayouts()
    {
        (LightingPanel panel, VM_CharacterViewer vm) = ShowPanel<LightingPanel>();

        Find<ComboBox>(panel).Select(c => c.ItemCount).Should().Contain(vm.LightingLayouts.Count);
    }

    [AvaloniaFact]
    public void LightingToggleWritesViewModel()
    {
        (LightingPanel panel, VM_CharacterViewer vm) = ShowPanel<LightingPanel>();
        bool before = vm.KeyLightEnabled;

        Find<CheckBox>(panel).Single(c => (c.Content as string) == "Key").IsChecked = !before;
        Dispatcher.UIThread.RunJobs();

        vm.KeyLightEnabled.Should().Be(!before);
    }

    [AvaloniaFact]
    public void SelectedLightIndexShowsExactlyOneEditor()
    {
        (LightingPanel panel, VM_CharacterViewer vm) = ShowPanel<LightingPanel>();
        vm.ShowLightControls = true;

        foreach (int index in new[] { 1, 2, 3 })
        {
            vm.SelectedLightIndex = index;
            Dispatcher.UIThread.RunJobs();
            Find<NumericUpDown>(panel).Count(n => n.IsEffectivelyVisible).Should().Be(1, $"index {index}");
            Find<ColorPicker>(panel).Count(n => n.IsEffectivelyVisible).Should().Be(1, $"index {index}");
        }

        vm.SelectedLightIndex = 0;
        Dispatcher.UIThread.RunJobs();
        Find<NumericUpDown>(panel).Count(n => n.IsEffectivelyVisible).Should().Be(0);
    }

    [AvaloniaFact]
    public void RenderPanelToggleWritesViewModelAndTroubleshootingRevealsRows()
    {
        (RenderPanel panel, VM_CharacterViewer vm) = ShowPanel<RenderPanel>();
        bool before = vm.EnableShadows;

        Find<CheckBox>(panel).Single(c => (c.Content as string) == "Shadows").IsChecked = !before;
        Dispatcher.UIThread.RunJobs();
        vm.EnableShadows.Should().Be(!before);

        int collapsed = Find<ComboBox>(panel).Count(c => c.IsEffectivelyVisible);
        Find<CheckBox>(panel).Single(c => (c.Content as string) == "Shader Troubleshooting").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Find<ComboBox>(panel).Count(c => c.IsEffectivelyVisible).Should().BeGreaterThan(collapsed);
    }
}
