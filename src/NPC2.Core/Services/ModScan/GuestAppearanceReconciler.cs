using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public sealed record GuestPrune(FormKey Target, string ModName, FormKey Donor, string DonorDisplay, bool SelectionCleared);

public sealed class GuestAppearanceReconciler
{
    private readonly Settings _settings;
    private readonly NpcConsistencyProvider _consistencyProvider;

    public GuestAppearanceReconciler(Settings settings, NpcConsistencyProvider consistencyProvider)
    {
        _settings = settings;
        _consistencyProvider = consistencyProvider;
    }

    /// <summary>An NPC is never a guest of itself: that entry duplicates its own appearance, could never be unshared, and would flag the NPC as a template donor, hiding a real NPC from the list.</summary>
    public static bool AddGuestAppearance(Settings settings, FormKey targetNpcKey, string guestModName, FormKey guestNpcKey, string guestDisplayStr)
    {
        if (targetNpcKey.Equals(guestNpcKey))
        {
            return false;
        }

        if (!settings.GuestAppearances.TryGetValue(targetNpcKey, out HashSet<(string ModName, FormKey NpcFormKey, string NpcDisplayName)>? guestSet))
        {
            guestSet = new HashSet<(string, FormKey, string)>();
            settings.GuestAppearances[targetNpcKey] = guestSet;
        }

        return guestSet.Add((guestModName, guestNpcKey, guestDisplayStr));
    }

    public bool RemoveGuestAppearance(FormKey targetNpcKey, string guestModName, FormKey guestNpcKey, string guestDisplayStr)
    {
        if (_settings.RandomizedGuestAppearances.TryGetValue(targetNpcKey, out HashSet<(string ModName, FormKey NpcFormKey, string NpcDisplayName)>? randomizedSet)
            && randomizedSet.Remove((guestModName, guestNpcKey, guestDisplayStr))
            && randomizedSet.Count == 0)
        {
            _settings.RandomizedGuestAppearances.Remove(targetNpcKey);
        }

        if (!_settings.GuestAppearances.TryGetValue(targetNpcKey, out HashSet<(string ModName, FormKey NpcFormKey, string NpcDisplayName)>? guestSet)
            || !guestSet.Remove((guestModName, guestNpcKey, guestDisplayStr)))
        {
            return false;
        }

        (string? ModName, FormKey SourceNpcFormKey) currentSelection = _consistencyProvider.GetSelectedMod(targetNpcKey);
        if (currentSelection.ModName == guestModName && currentSelection.SourceNpcFormKey.Equals(guestNpcKey))
        {
            _consistencyProvider.ClearSelectedMod(targetNpcKey);
        }

        if (guestSet.Count == 0)
        {
            _settings.GuestAppearances.Remove(targetNpcKey);
        }

        return true;
    }

    public int PruneStaleGuestAppearances(string modName, IReadOnlySet<FormKey> liveDonorKeys,
        IReadOnlySet<FormKey> freshDonorKeys,
        IReadOnlySet<(FormKey Target, FormKey Donor)>? freshImportPairs = null, ICollection<GuestPrune>? pruned = null)
    {
        var freshImportTargets = freshImportPairs?.Select(p => p.Target).ToHashSet();

        // Snapshot first: removal mutates GuestAppearances, so it cannot run mid-enumeration.
        var staleGuests = new List<(FormKey TargetKey, string ModName, FormKey DonorKey, string DonorDisplay)>();
        foreach ((FormKey targetKey, HashSet<(string ModName, FormKey NpcFormKey, string NpcDisplayName)> guestSet) in _settings.GuestAppearances)
        {
            foreach ((string guestModName, FormKey donorKey, string donorDisplay) in guestSet)
            {
                if (!guestModName.Equals(modName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool donorExists = liveDonorKeys.Contains(donorKey) || freshDonorKeys.Contains(donorKey);
                bool carrierRepointed = freshImportPairs != null
                                        && freshImportTargets!.Contains(targetKey)
                                        && _settings.CachedSkyPatcherTemplates.Contains(donorKey)
                                        && !freshImportPairs.Contains((targetKey, donorKey));
                if (donorExists && !carrierRepointed)
                {
                    continue;
                }

                staleGuests.Add((targetKey, guestModName, donorKey, donorDisplay));
            }
        }

        foreach ((FormKey targetKey, string guestModName, FormKey donorKey, string donorDisplay) in staleGuests)
        {
            // Read before removal: removing a share clears a selection pointing at it, which is how SelectionCleared is derived.
            string? selectedBefore = _consistencyProvider.GetSelectedMod(targetKey).ModName;
            RemoveGuestAppearance(targetKey, guestModName, donorKey, donorDisplay);
            pruned?.Add(new GuestPrune(targetKey, guestModName, donorKey, donorDisplay,
                selectedBefore != null && _consistencyProvider.GetSelectedMod(targetKey).ModName == null));
        }

        // The template flag hides a donor-only NPC while shares point at it; once the last share is gone it would hide the FormKey indefinitely.
        foreach (FormKey donorKey in staleGuests.Select(g => g.DonorKey).Distinct())
        {
            bool stillReferenced = _settings.GuestAppearances.Values
                .Any(set => set.Any(g => g.NpcFormKey.Equals(donorKey)));
            if (!stillReferenced)
            {
                _settings.CachedSkyPatcherTemplates.Remove(donorKey);
            }
        }

        return staleGuests.Count;
    }
}
