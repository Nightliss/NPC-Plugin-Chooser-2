using Autofac;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using SkyRender.Character;
using Xunit;
using static NPC2.Gui.Tests.TestSupport.ViewHelpers;

namespace NPC2.Gui.Tests.Views;

[Collection(StaticStateGroup.Name)]
public sealed class DialogViewTests : IDisposable
{
    private readonly StaticStateGuard _guard = new();

    public void Dispose() => _guard.Dispose();

    private static T Capture<T>(T vm, out Func<int> closes) where T : IRequestClose
    {
        int count = 0;
        vm.RequestClose += () => count++;
        closes = () => count;
        return vm;
    }

    [AvaloniaFact]
    public void FavoriteBatchSelectorBindsModsAndConfirms()
    {
        FavoriteBatchModSelectorViewModel vm = Capture(new FavoriteBatchModSelectorViewModel(FavoriteBatchAction.Remove, [],
            [(MutagenFixtures.Fk("000801:A.esp"), "Alpha"), (MutagenFixtures.Fk("000802:A.esp"), "Alpha")]), out Func<int>? closes);
        FavoriteBatchModSelectorWindow window = Show(new FavoriteBatchModSelectorWindow { ViewModel = vm });

        window.Title.Should().Be("Remove All Favorites From Mod");
        Find<ComboBox>(window).Single().ItemCount.Should().Be(1);
        ButtonNamed(window, "Remove").Command!.CanExecute(null).Should().BeFalse();

        vm.SelectedMod = vm.AvailableMods[0];
        Press(window, "Remove");

        vm.Confirmed.Should().BeTrue();
        closes().Should().Be(1);
        window.Close();
    }

    [AvaloniaFact]
    public void FavoriteBatchSelectorCancelDoesNotConfirm()
    {
        FavoriteBatchModSelectorViewModel vm = Capture(new FavoriteBatchModSelectorViewModel(FavoriteBatchAction.Remove, [],
            [(MutagenFixtures.Fk("000801:A.esp"), "Alpha")]), out Func<int>? closes);
        FavoriteBatchModSelectorWindow window = Show(new FavoriteBatchModSelectorWindow { ViewModel = vm });

        Press(window, "Cancel");

        vm.Confirmed.Should().BeFalse();
        closes().Should().Be(1);
        window.Close();
    }

    [AvaloniaFact]
    public void NpcShareTargetSelectorListsNpcsAndShares()
    {
        NpcShareTargetSelectorViewModel vm = Capture(new NpcShareTargetSelectorViewModel([Npc("Lydia", "Lydia", "0A2C94:Skyrim.esm"), Npc("Amalee", "Am3D", "000D01:3DNPC.esp")]),
            out Func<int>? closes);
        NpcShareTargetSelectorView window = Show(new NpcShareTargetSelectorView { ViewModel = vm });

        Find<ListBox>(window).Single().ItemCount.Should().Be(2);
        ButtonNamed(window, "Share").Command!.CanExecute(null).Should().BeFalse();

        vm.SelectedNpc = vm.FilteredNpcs[0];
        Press(window, "Share");

        vm.ReturnStatus.Should().Be(ShareReturn.Share);
        vm.Confirmed.Should().BeTrue();
        closes().Should().Be(1);
        window.Close();
    }

    [AvaloniaFact]
    public void ModSelectorViewShowsModsWithCheckboxes()
    {
        var vm = new ModSelectorViewModel();
        ModKey a = MutagenFixtures.Mk("A.esp");
        ModKey b = MutagenFixtures.Mk("B.esp");
        vm.LoadFromModel([a, b], [b], [a, b]);
        Window host = Show(new Window { Content = new ModSelectorView { ViewModel = vm } });

        Find<ListBox>(host).Single().ItemCount.Should().Be(2);
        List<CheckBox> boxes = Find<CheckBox>(host);
        boxes.Select(c => c.IsChecked).Should().Equal(false, true);

        boxes[0].IsChecked = true;
        vm.SaveToModel().Should().BeEquivalentTo([a, b]);
        host.Close();
    }

    [AvaloniaFact]
    public void PluginSwitchSuggestionsGroupsCheckAllAndApply()
    {
        PluginSwitchSuggestionsViewModel vm = Capture(new PluginSwitchSuggestionsViewModel(
        [
            new ModIssuesViewModel.PluginSwitchProposal("ModA", MutagenFixtures.Fk("000801:A.esp"), "Lydia", "a.esp", "b.esp"),
            new ModIssuesViewModel.PluginSwitchProposal("ModA", MutagenFixtures.Fk("000802:A.esp"), "Irileth", "a.esp", "b.esp"),
        ]), out Func<int>? closes);
        PluginSwitchSuggestionWindow window = Show(new PluginSwitchSuggestionWindow { ViewModel = vm });

        Find<Expander>(window).Should().ContainSingle();
        Find<CheckBox>(window).Should().HaveCount(2).And.OnlyContain(c => c.IsChecked == true);

        Press(window, "Uncheck All");
        Find<CheckBox>(window).Should().OnlyContain(c => c.IsChecked == false);
        vm.CheckedProposals().Should().BeEmpty();

        Press(window, "Check All");
        Press(window, "Apply Selected");

        vm.Confirmed.Should().BeTrue();
        vm.CheckedProposals().Should().HaveCount(2);
        closes().Should().Be(1);
        window.Close();
    }

    [AvaloniaFact]
    public void PluginSwitchSuggestionsCloseIsNotConfirmed()
    {
        PluginSwitchSuggestionsViewModel vm = Capture(new PluginSwitchSuggestionsViewModel([]), out Func<int>? closes);
        PluginSwitchSuggestionWindow window = Show(new PluginSwitchSuggestionWindow { ViewModel = vm });

        Press(window, "Close");

        vm.Confirmed.Should().BeFalse();
        closes().Should().Be(1);
        window.Close();
    }

    [AvaloniaFact]
    public void OverrideRootSelectorBindsFieldsAndResets()
    {
        using var vm = new OverrideRootSelectorViewModel(NpcRootFieldCatalog.Defaults, "Mod");
        int closes = 0;
        vm.RequestClose += () => closes++;
        OverrideRootSelectorWindow window = Show(new OverrideRootSelectorWindow { ViewModel = vm });

        Find<CheckBox>(window).Should().HaveCount(NpcRootFieldCatalog.All.Count);
        Press(window, "Uncheck All");
        vm.GetSelection().Should().BeEmpty();
        Find<CheckBox>(window).Should().OnlyContain(c => c.IsChecked == false);

        Press(window, "Reset to Defaults");
        vm.IsAtDefaults.Should().BeTrue();

        Press(window, "OK");
        vm.Confirmed.Should().BeTrue();
        closes.Should().Be(1);
        window.Close();
    }

    private static ValidationScopeWindowViewModel Scope() => new(
    [
        new ValidationScopeItemViewModel(MutagenFixtures.Fk("000801:A.esp"), "Lydia", "ModA"),
        new ValidationScopeItemViewModel(MutagenFixtures.Fk("000802:A.esp"), "Irileth", "ModB"),
    ]);

    [AvaloniaFact]
    public void ValidationScopeCheckingAnNpcSwitchesToSubsetAndValidates()
    {
        using ValidationScopeWindowViewModel vm = Capture(Scope(), out Func<int>? closes);
        ValidationScopeWindow window = Show(new ValidationScopeWindow { ViewModel = vm });

        Find<ListBox>(window).Single().ItemCount.Should().Be(2);
        vm.ScopeAllSelected.Should().BeTrue();

        Find<CheckBox>(window).First().IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        vm.ScopeSubset.Should().BeTrue();
        vm.GetChosenFormKeys().Should().ContainSingle();

        Press(window, "Validate");
        vm.Confirmed.Should().BeTrue();
        closes().Should().Be(1);
        window.Close();
    }

    private static ResourcePluginSelectorViewModel ResourceSelector()
    {
        ModKey npc = MutagenFixtures.Mk("Npc.esp");
        ModKey res = MutagenFixtures.Mk("Res.esp");
        var owner = new ModSetting
        {
            DisplayName = "Mod",
            CorrespondingModKeys = [npc, res],
            ResourceOnlyModKeys = [res],
            NpcFormKeys = [MutagenFixtures.Fk("000801:Npc.esp")],
        };
        return new ResourcePluginSelectorViewModel(owner.CorrespondingModKeys, [res], owner);
    }

    [AvaloniaFact]
    public void ResourcePluginSelectorBindsRowsAndConfirms()
    {
        using ResourcePluginSelectorViewModel vm = Capture(ResourceSelector(), out Func<int>? closes);
        ResourcePluginSelectorWindow window = Show(new ResourcePluginSelectorWindow { ViewModel = vm });

        List<CheckBox> boxes = Find<CheckBox>(window);
        boxes.Should().HaveCount(4);
        boxes.Select(b => b.IsChecked).Where((_, i) => i % 2 == 0).Should().Equal(false, true);
        boxes.Select(b => b.IsEnabled).Should().Equal(true, false, true, true);

        Press(window, "OK");
        vm.Confirmed.Should().BeTrue();
        closes().Should().Be(1);
        window.Close();
    }

    [AvaloniaFact]
    public void MasterSelectionTracksSelectionAndAnalyzes()
    {
        MasterSelectionWindowViewModel vm = Capture(new MasterSelectionWindowViewModel("/x/Plugin.esp", [MutagenFixtures.Mk("A.esm"), MutagenFixtures.Mk("B.esm")]), out Func<int>? closes);
        MasterSelectionWindow window = Show(new MasterSelectionWindow { ViewModel = vm });

        Find<CheckBox>(window).Should().HaveCount(2).And.OnlyContain(c => c.IsChecked == true);
        Find<TextBlock>(window).Select(t => t.Text).Should().Contain("Plugin.esp").And.Contain("2 of 2 master(s) selected for analysis.");

        Press(window, "Select None");
        Find<CheckBox>(window).Should().OnlyContain(c => c.IsChecked == false);
        ButtonNamed(window, "Analyze").Command!.CanExecute(null).Should().BeFalse();

        Press(window, "Select All");
        Press(window, "Analyze");
        vm.Confirmed.Should().BeTrue();
        vm.SelectedMasters.Should().HaveCount(2);
        closes().Should().Be(1);
        window.Close();
    }

    private static KeywordSelectionViewModel Keywords() =>
        new(new RecordingDialogService(), "ModA", ["beta", "alpha"], ["gamma", "alpha", "delta"]);

    [AvaloniaFact]
    public void KeywordSelectionAddsFromOthersAndConfirms()
    {
        using KeywordSelectionViewModel vm = Capture(Keywords(), out Func<int>? closes);
        KeywordSelectionWindow window = Show(new KeywordSelectionWindow { ViewModel = vm });

        List<ListBox> lists = Find<ListBox>(window);
        lists[0].ItemCount.Should().Be(2);
        lists[1].ItemCount.Should().Be(2);

        vm.SelectedOtherKeyword = "delta";
        Press(window, "<< Add");
        vm.CurrentKeywords.Should().Equal("alpha", "beta", "delta");
        lists[1].ItemCount.Should().Be(1);

        vm.SelectedCurrentKeyword = "alpha";
        Press(window, "Remove Selected");
        vm.CurrentKeywords.Should().Equal("beta", "delta");

        Press(window, "OK");
        vm.Confirmed.Should().BeTrue();
        closes().Should().Be(1);
        window.Close();
    }

    private static readonly Dictionary<string, (string CancelLabel, Func<(Window Window, IDialogViewModel Vm)> Make)> Cases = BuildCases();

    public static IEnumerable<object[]> CancelCases() => Cases.Keys.Select(k => new object[] { k });

    private static Dictionary<string, (string, Func<(Window, IDialogViewModel)>)> BuildCases()
    {
        var cases = new Dictionary<string, (string, Func<(Window, IDialogViewModel)>)>();
        cases["FavoriteBatch"] = ("Cancel", () =>
        {
            var vm = new FavoriteBatchModSelectorViewModel(FavoriteBatchAction.Remove, [], [(MutagenFixtures.Fk("000801:A.esp"), "Alpha")]);
            return (new FavoriteBatchModSelectorWindow { ViewModel = vm }, vm);
        }
        );
        cases["NpcShareTarget"] = ("Cancel", () =>
        {
            var vm = new NpcShareTargetSelectorViewModel([Npc("Lydia", "Lydia", "0A2C94:Skyrim.esm")]);
            return (new NpcShareTargetSelectorView { ViewModel = vm }, vm);
        }
        );
        cases["PluginSwitch"] = ("Close", () =>
        {
            var vm = new PluginSwitchSuggestionsViewModel([]);
            return (new PluginSwitchSuggestionWindow { ViewModel = vm }, vm);
        }
        );
        cases["OverrideRoot"] = ("Cancel", () =>
        {
            var vm = new OverrideRootSelectorViewModel(NpcRootFieldCatalog.Defaults, "Mod");
            return (new OverrideRootSelectorWindow { ViewModel = vm }, vm);
        }
        );
        cases["ValidationScope"] = ("Cancel", () =>
        {
            ValidationScopeWindowViewModel vm = Scope();
            return (new ValidationScopeWindow { ViewModel = vm }, vm);
        }
        );
        cases["ResourcePlugin"] = ("Cancel", () =>
        {
            ResourcePluginSelectorViewModel vm = ResourceSelector();
            return (new ResourcePluginSelectorWindow { ViewModel = vm }, vm);
        }
        );
        cases["MasterSelection"] = ("Cancel", () =>
        {
            var vm = new MasterSelectionWindowViewModel("/x/Plugin.esp", [MutagenFixtures.Mk("A.esm")]);
            return (new MasterSelectionWindow { ViewModel = vm }, vm);
        }
        );
        cases["KeywordSelection"] = ("Cancel", () =>
        {
            KeywordSelectionViewModel vm = Keywords();
            return (new KeywordSelectionWindow { ViewModel = vm }, vm);
        }
        );
        return cases;
    }

    [AvaloniaTheory]
    [MemberData(nameof(CancelCases))]
    public void CancelIsNotConfirmed(string name)
    {
        (string cancelLabel, Func<(Window Window, IDialogViewModel Vm)> make) = Cases[name];
        (Window window, IDialogViewModel vm) = make();
        int closes = 0;
        vm.RequestClose += () => closes++;
        Show(window);

        Press(window, cancelLabel);

        vm.Confirmed.Should().BeFalse(name);
        closes.Should().Be(1, name);
        window.Close();
    }

    [AvaloniaFact]
    public void NamePromptOkConfirmsWithText()
    {
        var vm = new NamePromptViewModel("Save", "Name:", "Default");
        NamePromptWindow window = Show(new NamePromptWindow { ViewModel = vm });

        Find<TextBox>(window).Single().Text.Should().Be("Default");
        Find<TextBox>(window).Single().Text = "Mine";
        Press(window, "OK");

        vm.Confirmed.Should().BeTrue();
        vm.Text.Should().Be("Mine");
    }

    [AvaloniaFact]
    public void NamePromptCancelDoesNotConfirm()
    {
        var vm = new NamePromptViewModel("Save", "Name:", "Default");
        NamePromptWindow window = Show(new NamePromptWindow { ViewModel = vm });

        Press(window, "Cancel");

        vm.Confirmed.Should().BeFalse();
    }

    [AvaloniaFact]
    public void CharacterViewerDialogsPromptReturnsTextOnOk()
    {
        using var harness = new GuiHarness();
        ICharacterViewerDialogs dialogs = harness.Build().Resolve<ICharacterViewerDialogs>();
        AnswerWhenShown<NamePromptViewModel>(harness.Windows, vm =>
        {
            vm.Text = "Mine";
            vm.OKCommand.Execute().Subscribe();
        });

        dialogs.PromptForName("Save", "Name:", "Default").Should().Be("Mine");
    }

    [AvaloniaFact]
    public void CharacterViewerDialogsPromptReturnsNullOnCancel()
    {
        using var harness = new GuiHarness();
        ICharacterViewerDialogs dialogs = harness.Build().Resolve<ICharacterViewerDialogs>();
        AnswerWhenShown<NamePromptViewModel>(harness.Windows, vm => vm.CancelCommand.Execute().Subscribe());

        dialogs.PromptForName("Save", "Name:", "Default").Should().BeNull();
    }
}
