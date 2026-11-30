using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Linq;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services.Ui;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public sealed class SelectableMasterViewModel : ReactiveObject
{
    public ModKey ModKey { get; }
    public string FileName => ModKey.FileName;
    [Reactive] public bool IsSelected { get; set; } = true;

    public SelectableMasterViewModel(ModKey modKey) => ModKey = modKey;
}

public sealed class MasterSelectionWindowViewModel : ReactiveObject, IDialogViewModel
{
    public string TargetPluginFileName { get; }
    public ObservableCollection<SelectableMasterViewModel> Masters { get; } = new();
    [ObservableAsProperty] public string? StatusText { get; }
    [ObservableAsProperty] public bool CanAnalyze { get; }

    public ReactiveCommand<Unit, Unit> SelectAllCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectNoneCommand { get; }
    public ReactiveCommand<Unit, Unit> AnalyzeCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }

    public event Action? RequestClose;

    public bool Confirmed { get; private set; }

    public List<ModKey> SelectedMasters => Masters.Where(m => m.IsSelected).Select(m => m.ModKey).ToList();

    public MasterSelectionWindowViewModel(string targetPluginPath, IEnumerable<ModKey> masters)
    {
        TargetPluginFileName = Path.GetFileName(targetPluginPath);
        foreach (ModKey master in masters)
        {
            Masters.Add(new SelectableMasterViewModel(master));
        }

        IObservable<int> selectedCount = Masters
            .Select(m => m.WhenAnyValue(x => x.IsSelected))
            .CombineLatest()
            .Select(flags => flags.Count(selected => selected))
            .StartWith(Masters.Count);

        selectedCount
            .Select(count => $"{count} of {Masters.Count} master(s) selected for analysis.")
            .ToPropertyEx(this, x => x.StatusText);
        selectedCount.Select(count => count > 0).ToPropertyEx(this, x => x.CanAnalyze);

        SelectAllCommand = ReactiveCommand.Create(() => SetAll(true));
        SelectNoneCommand = ReactiveCommand.Create(() => SetAll(false));
        AnalyzeCommand = ReactiveCommand.Create(() =>
        {
            Confirmed = true;
            RequestClose?.Invoke();
        }, this.WhenAnyValue(x => x.CanAnalyze));
        CancelCommand = ReactiveCommand.Create(() =>
        {
            Confirmed = false;
            RequestClose?.Invoke();
        });
    }

    private void SetAll(bool selected)
    {
        foreach (SelectableMasterViewModel master in Masters)
        {
            master.IsSelected = selected;
        }
    }
}
