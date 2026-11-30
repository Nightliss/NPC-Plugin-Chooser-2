using System.Collections.ObjectModel;
using System.Reactive;
using NPC2.Core.Services.Ui;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

/// <summary>One checkable NPC row of the post-scan switch-suggestion dialog.</summary>
public sealed class PluginSwitchProposalItemViewModel : ReactiveObject
{
    public PluginSwitchProposalItemViewModel(ModIssuesViewModel.PluginSwitchProposal proposal)
    {
        Proposal = proposal;
        SwitchText = $"'{proposal.CurrentPluginFileName}'  →  '{proposal.TargetPluginFileName}'";
    }

    public ModIssuesViewModel.PluginSwitchProposal Proposal { get; }
    [Reactive] public bool IsChecked { get; set; } = true;
    public string NpcDisplayName => Proposal.NpcDisplayName;
    public string NpcFormKeyText => Proposal.NpcFormKey.ToString();
    public string SwitchText { get; }
}

/// <summary>One mod's collapsible group in the dialog.</summary>
public sealed class PluginSwitchModGroupViewModel
{
    public PluginSwitchModGroupViewModel(string modDisplayName, IEnumerable<PluginSwitchProposalItemViewModel> items)
    {
        ModDisplayName = modDisplayName;
        Items = new ObservableCollection<PluginSwitchProposalItemViewModel>(items);
        HeaderText = $"{ModDisplayName}  ({Items.Count} NPC{(Items.Count == 1 ? "" : "s")})";
    }

    public string ModDisplayName { get; }
    public ObservableCollection<PluginSwitchProposalItemViewModel> Items { get; }
    public string HeaderText { get; }
}

/// <summary>
/// Backs the post-scan "switchable dark faces" dialog: per-mod collapsible groups of
/// NPCs whose CURRENT source plugin grades dark-face while a sibling plugin of the
/// same mod grades clean. The caller (<see cref="ModIssuesViewModel"/>) applies
/// <see cref="CheckedProposals"/> when <see cref="Confirmed"/>.
/// </summary>
public sealed class PluginSwitchSuggestionsViewModel : IDialogViewModel
{
    public PluginSwitchSuggestionsViewModel(IReadOnlyList<ModIssuesViewModel.PluginSwitchProposal> proposals)
    {
        Groups = new ObservableCollection<PluginSwitchModGroupViewModel>(proposals
            .GroupBy(p => p.ModDisplayName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PluginSwitchModGroupViewModel(g.Key,
                g.OrderBy(p => p.NpcDisplayName, StringComparer.OrdinalIgnoreCase)
                    .Select(p => new PluginSwitchProposalItemViewModel(p)))));

        SummaryText =
            $"{proposals.Count} NPC{(proposals.Count == 1 ? "" : "s")} across {Groups.Count} " +
            $"mod{(Groups.Count == 1 ? "" : "s")} currently draw{(proposals.Count == 1 ? "s" : "")} from a " +
            "plugin whose records don't match the mod's own FaceGen (the dark-face bug), while another " +
            "plugin of the same mod matches. Applying changes only each NPC's source-plugin selection — " +
            "no rescan is needed, and you can change any of them back from the NPC's mugshot in the Mods tab.";

        CheckAllCommand = ReactiveCommand.Create(() => SetAll(true));
        UncheckAllCommand = ReactiveCommand.Create(() => SetAll(false));
        ApplyCommand = ReactiveCommand.Create(() => Close(true));
        CloseCommand = ReactiveCommand.Create(() => Close(false));
    }

    public event Action? RequestClose;

    public bool Confirmed { get; private set; }

    public ReactiveCommand<Unit, Unit> CheckAllCommand { get; }
    public ReactiveCommand<Unit, Unit> UncheckAllCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseCommand { get; }

    public ObservableCollection<PluginSwitchModGroupViewModel> Groups { get; }
    public string SummaryText { get; }

    public IEnumerable<ModIssuesViewModel.PluginSwitchProposal> CheckedProposals() =>
        Groups.SelectMany(g => g.Items).Where(i => i.IsChecked).Select(i => i.Proposal);

    private void SetAll(bool isChecked)
    {
        foreach (PluginSwitchProposalItemViewModel? item in Groups.SelectMany(g => g.Items))
        {
            item.IsChecked = isChecked;
        }
    }

    private void Close(bool confirmed)
    {
        Confirmed = confirmed;
        RequestClose?.Invoke();
    }
}
