using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Mutagen.Bethesda.Plugins;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public class ModSelectorViewModel : ReactiveObject, IDisposable
{
    private List<SelectableModViewModel> _allMods = new();
    private List<ModKey> _masterSortOrder = new();
    private readonly CompositeDisposable _disposables = new();

    [Reactive] public string FilterText { get; set; } = string.Empty;
    public ObservableCollection<SelectableModViewModel> SelectableMods { get; } = new();

    public ModSelectorViewModel()
    {
        this.WhenAnyValue(x => x.FilterText)
            .Throttle(TimeSpan.FromMilliseconds(200), RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFilter()).DisposeWith(_disposables);
    }

    private void ApplyFilter()
    {
        SelectableMods.Clear();

        IEnumerable<SelectableModViewModel> filtered = string.IsNullOrWhiteSpace(FilterText)
            ? _allMods
            : _allMods.Where(vm => vm.DisplayText.Contains(FilterText, StringComparison.OrdinalIgnoreCase));

        var orderMap = _masterSortOrder
            .Select((modKey, index) => new { modKey, index })
            .ToDictionary(item => item.modKey, item => item.index);

        IOrderedEnumerable<SelectableModViewModel> sortedMods = filtered
            .OrderBy(vm => orderMap.TryGetValue(vm.ModKey, out int index) ? index : int.MaxValue)
            .ThenBy(vm => vm.ModKey.ToString());

        foreach (SelectableModViewModel? vm in sortedMods)
        {
            SelectableMods.Add(vm);
        }
    }

    /// <summary>
    /// Loads the selector with available mods, marking those currently selected.
    /// Sorts the final list based on orderByModKeys, with any others sorted alphabetically at the end.
    /// </summary>
    /// <param name="availableModKeys">All mods that should be displayed in the list.</param>
    /// <param name="initiallySelectedModKeys">Mods that should be checked initially.</param>
    /// <param name="orderByModKeys">A list defining the desired sort order.</param>
    public void LoadFromModel(IEnumerable<ModKey> availableModKeys, IEnumerable<ModKey> initiallySelectedModKeys,
        List<ModKey> orderByModKeys)
    {
        _allMods.Clear();

        // Handle null inputs gracefully
        List<ModKey> available = availableModKeys?.ToList() ?? new List<ModKey>();
        List<ModKey> initialSelected = initiallySelectedModKeys?.ToList() ?? new List<ModKey>();
        _masterSortOrder = orderByModKeys ?? new List<ModKey>();

        var selectedSet = new HashSet<ModKey>(initialSelected);
        var allModsList = new List<SelectableModViewModel>();

        // --- Step 1: Create VM for all available mods ---
        foreach (ModKey modKey in available)
        {
            bool isSelected = selectedSet.Contains(modKey);
            var vm = new SelectableModViewModel(modKey, isSelected, isMissing: false);
            allModsList.Add(vm);

            // Remove from set to later identify missing mods
            if (isSelected)
            {
                selectedSet.Remove(modKey);
            }
        }

        // --- Step 2: Create VM for selected mods that were not in the available list ---
        foreach (ModKey missingKey in selectedSet)
        {
            var vm = new SelectableModViewModel(missingKey, isSelected: true, isMissing: true);
            allModsList.Add(vm);
        }

        _allMods = allModsList;

        // --- Step 3: Populate the collection with the initial filter/sort ---
        ApplyFilter();
    }

    /// <summary>
    /// Returns a list of CorrespondingModKeys corresponding to the currently selected items.
    /// </summary>
    /// <returns>A List containing the CorrespondingModKeys of selected items.</returns>
    public List<ModKey> SaveToModel()
    {
        return _allMods
            .Where(vm => vm.IsSelected)
            .Select(vm => vm.ModKey)
            .ToList();
    }

    public void Dispose()
    {
        _disposables.Dispose();
        GC.SuppressFinalize(this);
    }
}
