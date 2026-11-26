using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

public class GuestAppearanceReconcilerTests
{
    private static readonly FormKey TargetA = FormKey.Factory("000801:Skyrim.esm");
    private static readonly FormKey TargetB = FormKey.Factory("000802:Skyrim.esm");
    private static readonly FormKey DonorLive = FormKey.Factory("000D01:Chooey.esp");
    private static readonly FormKey DonorGone = FormKey.Factory("000D02:Chooey.esp");
    private static readonly FormKey DonorEnv = FormKey.Factory("000D03:Foundation.esp");

    private const string Mod = "Chooey's Replacer";
    private const string OtherMod = "Other Mod";

    private static GuestAppearanceReconciler MakeReconciler(Settings settings) =>
        new(settings, new NpcConsistencyProvider(settings, new Lazy<ISettingsSaveRequester>(() => new NoOpSettingsSaveRequester())));

    private static void AddGuest(Settings s, FormKey target, string modName, FormKey donor, string display)
    {
        if (!s.GuestAppearances.TryGetValue(target, out HashSet<(string ModName, FormKey NpcFormKey, string NpcDisplayName)>? set))
        {
            set = new HashSet<(string, FormKey, string)>();
            s.GuestAppearances[target] = set;
        }
        set.Add((modName, donor, display));
    }

    private static HashSet<FormKey> Set(params FormKey[] keys) => keys.ToHashSet();

    [Fact]
    public void StaleDonorShareRemovedAndEmptyTargetEntryDropped()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorGone, "Chooey");
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        removed.Should().Be(1);
        s.GuestAppearances.Should().NotContainKey(TargetA,
            "the last share for the target was pruned, so the whole entry should go");
    }

    [Fact]
    public void LiveDonorShareKept()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorLive, "Chooey");
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        removed.Should().Be(0);
        s.GuestAppearances[TargetA].Should().ContainSingle()
            .Which.Should().Be((Mod, DonorLive, "Chooey"));
    }

    [Fact]
    public void FreshIniDonorShareKeptEvenWhenNotAmongModOwnNpcs()
    {
        // An ini donor can resolve via the load order (environment editor-ID map) without
        // being one of the mod's own NPC records — the fresh set must protect it.
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorEnv, "Amalee");
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set(DonorEnv));

        removed.Should().Be(0);
        s.GuestAppearances[TargetA].Should().Contain((Mod, DonorEnv, "Amalee"));
    }

    [Fact]
    public void OtherModsSharesUntouchedEvenForSameDonorKey()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorGone, "Chooey");
        AddGuest(s, TargetB, OtherMod, DonorGone, "Chooey");
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        removed.Should().Be(1);
        s.GuestAppearances.Should().NotContainKey(TargetA);
        s.GuestAppearances[TargetB].Should().ContainSingle()
            .Which.Should().Be((OtherMod, DonorGone, "Chooey"));
    }

    [Fact]
    public void ModNameMatchIsCaseInsensitive()
    {
        var s = new Settings();
        AddGuest(s, TargetA, "CHOOEY'S REPLACER", DonorGone, "Chooey");
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        removed.Should().Be(1);
        s.GuestAppearances.Should().NotContainKey(TargetA);
    }

    [Fact]
    public void SameStaleDonorSharedToMultipleTargetsAllRemoved()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorGone, "Chooey");
        AddGuest(s, TargetB, Mod, DonorGone, "Chooey");
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        removed.Should().Be(2);
        s.GuestAppearances.Should().BeEmpty();
    }

    [Fact]
    public void EmptyLiveAndFreshSetsSweepEveryShareFromThatMod()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorLive, "Chooey");
        AddGuest(s, TargetB, Mod, DonorGone, "Chooey");
        AddGuest(s, TargetB, OtherMod, DonorEnv, "Amalee");
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(), Set());

        removed.Should().Be(2);
        s.GuestAppearances.Should().NotContainKey(TargetA);
        s.GuestAppearances[TargetB].Should().ContainSingle()
            .Which.Should().Be((OtherMod, DonorEnv, "Amalee"));
    }

    [Fact]
    public void SelectionPointingAtPrunedShareIsClearedOthersUntouched()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorGone, "Chooey");
        s.SelectedAppearanceMods[TargetA] = (Mod, DonorGone); // guest selection about to go stale
        s.SelectedAppearanceMods[TargetB] = (Mod, TargetB);   // own-face selection, same mod
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        s.SelectedAppearanceMods.Should().NotContainKey(TargetA,
            "a selection referencing the pruned share would dangle");
        s.SelectedAppearanceMods.Should().ContainKey(TargetB);
    }

    [Fact]
    public void RandomizedShareSubsetStaysInSync()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorGone, "Chooey");
        s.RandomizedGuestAppearances[TargetA] =
            new HashSet<(string, FormKey, string)> { (Mod, DonorGone, "Chooey") };
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        s.RandomizedGuestAppearances.Should().NotContainKey(TargetA);
    }

    [Fact]
    public void TemplateFlagDroppedWhenLastShareReferencingDonorIsPruned()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorGone, "Chooey");
        s.CachedSkyPatcherTemplates.Add(DonorGone);
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        s.CachedSkyPatcherTemplates.Should().NotContain(DonorGone,
            "an unreferenced flag would hide the FormKey from the NPC list forever");
    }

    [Fact]
    public void TemplateFlagKeptWhileAnotherModsShareStillReferencesDonor()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorGone, "Chooey");
        AddGuest(s, TargetB, OtherMod, DonorGone, "Chooey");
        s.CachedSkyPatcherTemplates.Add(DonorGone);
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        s.CachedSkyPatcherTemplates.Should().Contain(DonorGone);
    }

    [Fact]
    public void TemplateFlagOfDonorWithNoPrunedShareUntouched()
    {
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorLive, "Chooey");
        s.CachedSkyPatcherTemplates.Add(DonorLive);
        s.CachedSkyPatcherTemplates.Add(DonorEnv); // no share references this one at all
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set());

        s.CachedSkyPatcherTemplates.Should().Contain(DonorLive);
        s.CachedSkyPatcherTemplates.Should().Contain(DonorEnv,
            "the sweep only reconsiders flags whose shares it just removed");
    }

    private static HashSet<(FormKey, FormKey)> Pairs(params (FormKey Target, FormKey Donor)[] pairs) =>
        pairs.ToHashSet();

    [Fact]
    public void ShiftedCarrierOldShareRemovedItsSelectionClearedNewShareKept()
    {
        // Before regeneration TargetA <- DonorLive ("Camilla"). Afterwards DonorLive is
        // Gerdur's carrier (TargetB) and Camilla's carrier is DonorEnv. DonorLive still
        // exists, so donor existence alone kept the old share drawing Gerdur's face.
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorLive, "Camilla");
        AddGuest(s, TargetA, Mod, DonorEnv, "Camilla");  // re-registered by this scan
        AddGuest(s, TargetB, Mod, DonorLive, "Gerdur");  // re-registered by this scan
        s.CachedSkyPatcherTemplates.Add(DonorLive);
        s.CachedSkyPatcherTemplates.Add(DonorEnv);
        s.SelectedAppearanceMods[TargetA] = (Mod, DonorLive);
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive, DonorEnv), Set(DonorLive, DonorEnv),
            Pairs((TargetA, DonorEnv), (TargetB, DonorLive)));

        removed.Should().Be(1);
        s.GuestAppearances[TargetA].Should().ContainSingle().Which.Should().Be((Mod, DonorEnv, "Camilla"));
        s.GuestAppearances[TargetB].Should().ContainSingle().Which.Should().Be((Mod, DonorLive, "Gerdur"));
        s.SelectedAppearanceMods.Should().NotContainKey(TargetA,
            "the selection pointed at a carrier that now holds a different NPC");
        s.CachedSkyPatcherTemplates.Should().Contain(DonorLive, "TargetB's share still uses it");
    }

    [Fact]
    public void ManualShareOfNonCarrierDonorOnScannedTargetKept()
    {
        // The pair rule only covers carrier donors; an ordinary own-NPC donor shared by hand onto
        // a target the ini also covers is the user's curation, not an import to reconcile.
        var s = new Settings();
        AddGuest(s, TargetA, Mod, DonorLive, "Chooey");
        AddGuest(s, TargetA, Mod, DonorEnv, "Amalee");
        s.CachedSkyPatcherTemplates.Add(DonorEnv);
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set(DonorEnv),
            Pairs((TargetA, DonorEnv)));

        removed.Should().Be(0);
        s.GuestAppearances[TargetA].Should().HaveCount(2);
    }

    [Fact]
    public void CarrierShareOnTargetTheScanNoLongerCoversKeptWhileDonorExists()
    {
        // Without a fresh pair for the target the scan says nothing about it; fall back to the
        // donor-existence rule rather than guessing.
        var s = new Settings();
        AddGuest(s, TargetB, Mod, DonorLive, "Chooey");
        s.CachedSkyPatcherTemplates.Add(DonorLive);
        GuestAppearanceReconciler reconciler = MakeReconciler(s);

        int removed = reconciler.PruneStaleGuestAppearances(Mod, Set(DonorLive), Set(),
            Pairs((TargetA, DonorEnv)));

        removed.Should().Be(0);
    }
}
