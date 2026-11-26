using System.Reactive.Subjects; // For Subject
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models; // For Settings (to load/save)

namespace NPC2.Core.Services;

// Arguments for the selection changed event
public class NpcSelectionChangedEventArgs : EventArgs
{
    public FormKey NpcFormKey { get; }
    public string? SelectedModName { get; }
    public FormKey SourceNpcFormKey { get; } // Can be .Null

    public NpcSelectionChangedEventArgs(FormKey npcFormKey, string? selectedModName, FormKey sourceNpcFormKey)
    {
        NpcFormKey = npcFormKey;
        SelectedModName = selectedModName;
        SourceNpcFormKey = sourceNpcFormKey;
    }
}

// Manages the state of which mod is selected for each NPC
public class NpcConsistencyProvider : IDisposable
{
    private readonly Settings _settingsModel;
    private readonly Dictionary<FormKey, (string ModName, FormKey NpcFormKey)> _selectedMods; // Internal cache
    private readonly Lazy<ISettingsSaveRequester> _lazyVmSettings;

    // Observable to notify when a selection changes
    private readonly Subject<NpcSelectionChangedEventArgs> _npcSelectionChanged = new();
    public IObservable<NpcSelectionChangedEventArgs> NpcSelectionChanged => _npcSelectionChanged;

    public NpcConsistencyProvider(Settings settings, Lazy<ISettingsSaveRequester> lazyVmSettings)
    {
        _settingsModel = settings;
        _lazyVmSettings = lazyVmSettings;
        _selectedMods = new Dictionary<FormKey, (string, FormKey)>(_settingsModel.SelectedAppearanceMods ?? new());
    }

    public void Dispose()
    {
        _npcSelectionChanged.Dispose();
        GC.SuppressFinalize(this);
    }

    public void SetSelectedMod(FormKey npcFormKey, string selectedMod, FormKey sourceNpcFormKey, bool suppressSaveRequest = false)
    {
        if (string.IsNullOrEmpty(selectedMod))
        {
            return;
        }

        bool changed = false;
        (string ModName, FormKey NpcFormKey) newSelection = (ModName: selectedMod, NpcFormKey: sourceNpcFormKey);
        if (!_selectedMods.TryGetValue(npcFormKey, out (string ModName, FormKey NpcFormKey) currentSelection) ||
            !currentSelection.Equals(newSelection))
        {
            _selectedMods[npcFormKey] = newSelection;
            _settingsModel.SelectedAppearanceMods[npcFormKey] = newSelection;
            changed = true;
        }

        if (changed)
        {
            _npcSelectionChanged.OnNext(new NpcSelectionChangedEventArgs(npcFormKey, selectedMod,
                sourceNpcFormKey));
            if (!suppressSaveRequest)
            {
                _lazyVmSettings.Value?.RequestThrottledSave();
            }
        }
    }

    public void ClearSelectedMod(FormKey npcFormKey)
    {
        bool changed = _selectedMods.Remove(npcFormKey);
        if (changed)
        {
            _settingsModel.SelectedAppearanceMods.Remove(npcFormKey);
        }

        if (changed)
        {
            _npcSelectionChanged.OnNext(new NpcSelectionChangedEventArgs(npcFormKey, null, FormKey.Null));
            _lazyVmSettings.Value?.RequestThrottledSave();
        }
    }

    public void ClearAllSelections()
    {
        var keysToClear = new List<FormKey>(_selectedMods.Keys);

        _selectedMods.Clear();
        _settingsModel.SelectedAppearanceMods.Clear();

        foreach (FormKey npcFormKey in keysToClear)
        {
            _npcSelectionChanged.OnNext(new NpcSelectionChangedEventArgs(npcFormKey, null, FormKey.Null));
        }

        _lazyVmSettings.Value?.RequestThrottledSave();
    }

    public (string? ModName, FormKey SourceNpcFormKey) GetSelectedMod(FormKey npcFormKey)
    {
        if (_selectedMods.TryGetValue(npcFormKey, out (string ModName, FormKey NpcFormKey) selectedMod))
        {
            return (selectedMod.ModName, selectedMod.NpcFormKey);
        }

        return (null, FormKey.Null);
    }

    public bool IsModSelected(FormKey npcFormKey, string modToCheck, FormKey sourceNpcFormKey)
    {
        (string? selectedModName, FormKey selectedSourceKey) = GetSelectedMod(npcFormKey);
        return selectedModName == modToCheck && selectedSourceKey.Equals(sourceNpcFormKey);
    }

    public bool DoesNpcHaveSelection(FormKey npcFormKey)
    {
        return _selectedMods.ContainsKey(npcFormKey);
    }

    public void RestoreSelections(Dictionary<FormKey, (string ModName, FormKey NpcFormKey)> selectionBackup)
    {
        ClearAllSelections(); // Clear current state before restoring
        foreach (KeyValuePair<FormKey, (string ModName, FormKey NpcFormKey)> selection in selectionBackup)
        {
            // Use the version that suppresses individual save requests
            SetSelectedMod(selection.Key, selection.Value.ModName, selection.Value.NpcFormKey, suppressSaveRequest: true);
        }
        _lazyVmSettings.Value?.RequestThrottledSave(); // Request a single save at the end
    }
}
