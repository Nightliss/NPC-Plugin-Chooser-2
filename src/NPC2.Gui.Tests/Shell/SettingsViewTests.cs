using System.Reactive.Subjects;
using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using ReactiveUI;
using Xunit;

namespace NPC2.Gui.Tests.Shell;

[Collection(StaticStateGroup.Name)]
public sealed class SettingsViewTests : IDisposable
{
    private GuiHarness? _harness;
    private Window? _window;

    public void Dispose()
    {
        _window?.Close();
        _harness?.Dispose();
    }

    private (SettingsView View, SettingsViewModel Vm) Open()
    {
        _harness = new GuiHarness();
        IContainer container = _harness.Build();
        SettingsViewModel vm = container.Resolve<SettingsViewModel>();
        var view = (SettingsView)container.Resolve<IViewFor<SettingsViewModel>>();
        foreach (SettingsSectionViewModel section in typeof(SettingsViewModel).GetProperties()
                     .Where(p => p.PropertyType == typeof(SettingsSectionViewModel))
                     .Select(p => (SettingsSectionViewModel)p.GetValue(vm)!))
        {
            section.IsExpanded = true;
        }

        view.ViewModel = vm;
        _window = new Window { Content = view, Width = 1000, Height = 800 };
        _window.Show();
        for (int i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            _window.UpdateLayout();
        }

        return (view, vm);
    }

    [AvaloniaFact]
    public void BindingsResolveWithoutErrors() => BindingAssert.AssertNoBindingErrors(() => Open());

    [AvaloniaFact]
    public void PriorityListShowsTheViewModelItems()
    {
        (SettingsView view, SettingsViewModel vm) = Open();

        ListBox list = view.GetVisualDescendants().OfType<ListBox>().Single(l => ReferenceEquals(l.ItemsSource, vm.MugshotSourcePriority));

        vm.MugshotSourcePriority.Should().NotBeEmpty();
        list.ItemsPanelRoot!.Children.Select(c => c.DataContext).Should().Equal(vm.MugshotSourcePriority);
    }

    [AvaloniaFact]
    public async Task PriorityDropReordersThroughTheViewModel()
    {
        (_, SettingsViewModel vm) = Open();
        var target = (IReorderTarget)vm;
        MugshotSourcePriorityItemViewModel first = vm.MugshotSourcePriority[0];
        var request = new DropRequest { Data = first, TargetCollection = vm.MugshotSourcePriority, InsertIndex = vm.MugshotSourcePriority.Count };

        target.DragOver(request);
        request.Effect.Should().Be(DropEffect.Move);
        await target.Drop(request);

        vm.MugshotSourcePriority.Last().Should().BeSameAs(first);
    }

    [AvaloniaFact]
    public void ReorderingThePriorityListRequestsAThrottledSave()
    {
        (_, SettingsViewModel vm) = Open();
        Subject<System.Reactive.Unit> saves = Reflect.GetField<Subject<System.Reactive.Unit>>(vm, "_saveRequestSubject");
        int requested = 0;
        using IDisposable subscription = saves.Subscribe(_ => requested++);

        vm.MugshotSourcePriority.Move(0, 1);

        requested.Should().Be(1);
    }

    [AvaloniaFact]
    public void EnabledPriorityRowsHaveNoDisabledReason()
    {
        (_, SettingsViewModel vm) = Open();

        vm.MugshotSourcePriority.Where(i => i.IsEnabled).Should().OnlyContain(i => i.DisabledReason == null);
        vm.MugshotSourcePriority.Where(i => !i.IsEnabled).Should().OnlyContain(i => !string.IsNullOrEmpty(i.DisabledReason));
    }

    [AvaloniaFact]
    public void ThemePickerSwitchesTheThemeLive()
    {
        (SettingsView view, SettingsViewModel vm) = Open();

        ComboBox picker = view.GetVisualDescendants().OfType<ComboBox>().Single(c => ReferenceEquals(c.ItemsSource, vm.AvailableThemes));
        picker.SelectedItem.Should().Be(vm.SelectedThemeName);

        picker.SelectedItem = "Light";
        Dispatcher.UIThread.RunJobs();

        vm.SelectedThemeName.Should().Be("Light");
        Application.Current!.RequestedThemeVariant.Should().Be(ThemeVariant.Light);
    }

    [AvaloniaFact]
    public void SectionExpanderTogglesItsSectionViewModel()
    {
        (SettingsView view, SettingsViewModel vm) = Open();

        Expander expander = view.GetVisualDescendants().OfType<Expander>().Single(e => (string?)e.Header == "Settings Backup");
        expander.IsExpanded.Should().BeTrue();

        expander.IsExpanded = false;

        vm.SectionSettingsBackup.IsExpanded.Should().BeFalse();
    }

    [AvaloniaFact]
    public void NumericFieldsRoundTripThroughTheViewModel()
    {
        (SettingsView view, SettingsViewModel vm) = Open();
        vm.UseAutoGeneration = true;
        Dispatcher.UIThread.RunJobs();

        NumericUpDown parallel = view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "MaxParallelRendersBox");
        parallel.Value.Should().Be(vm.MaxParallelPortraitRenders);

        parallel.Value = 3;

        vm.MaxParallelPortraitRenders.Should().Be(3);
    }

    [AvaloniaFact]
    public void ClearingARequiredNumericFieldRestoresTheViewModelValueOnLostFocus()
    {
        (SettingsView view, SettingsViewModel vm) = Open();
        vm.UseAutoGeneration = true;
        Dispatcher.UIThread.RunJobs();
        NumericUpDown parallel = view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "MaxParallelRendersBox");
        parallel.Value = 3;

        parallel.Value = null;
        parallel.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));

        parallel.Value.Should().Be(3);
        vm.MaxParallelPortraitRenders.Should().Be(3);
    }

    [AvaloniaFact]
    public void OptionalSplitLimitKeepsNull()
    {
        (SettingsView view, SettingsViewModel vm) = Open();
        vm.SplitOutput = true;
        vm.SplitOutputMaxNpcs = 5;
        Dispatcher.UIThread.RunJobs();
        NumericUpDown limit = view.GetVisualDescendants().OfType<NumericUpDown>().Single(n => ReferenceEquals(n.Tag, null) && n.Value == 5);

        limit.Value = null;
        limit.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));

        limit.Value.Should().BeNull();
        vm.SplitOutputMaxNpcs.Should().BeNull();
    }
}
