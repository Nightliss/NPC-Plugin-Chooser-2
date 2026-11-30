using Avalonia.Headless.XUnit;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// The forced-re-render latch behind the AG mugshot-source button
/// (NpcSelectionBarViewModel.ArmForcedAutoGenRegeneration and friends).
///
/// The regression these pin: clicking AG only promoted AutoGeneration in the
/// source priority, and the renderer skips a PNG the staleness checker calls
/// fresh. Freshness is judged from stamped render SETTINGS, which say nothing
/// about the mod's asset scope — so after a user fixed a mod by adding the
/// folder holding its missing meshes/textures, AG reused (or faithfully
/// re-rendered) the same asset-less image, and only a restart picked the assets
/// up. The latch is what makes the click mean "render this now".
///
/// Two properties matter and neither is obvious from the call sites:
/// ONE-SHOT — the tile rebuild the override triggers must get its forced render,
/// but the re-kicks TriggerAsyncMugshotGeneration fires at the SAME tile objects
/// must not each cost another ~5s render; and CONSUME-ON-SUCCESS — a render
/// cancelled by startup/layout churn must NOT burn the tile's one attempt, or
/// the re-kick quietly serves the stale PNG again and the bug is back.
///
/// The latch touches only its own three fields, so the VM is built uninitialised
/// with those injected — the real constructor drags in a game install.
/// </summary>
public class ForcedAutoGenRegenerationTests
{
    private static NpcSelectionBarViewModel MakeBar()
    {
        NpcSelectionBarViewModel bar = Reflect.Uninitialized<NpcSelectionBarViewModel>();
        Reflect.SetField(bar, "_forcedAutoGenLock", new object());
        Reflect.SetField(bar, "_forcedAutoGenTilesServed", new HashSet<NpcsMenuMugshotViewModel>());
        Reflect.SetField(bar, "_forcedAutoGenPending", false);
        return bar;
    }

    // Tiles are used purely as identity keys (NpcsMenuMugshotViewModel doesn't override
    // Equals), so an uninitialised instance is a faithful stand-in.
    private static NpcsMenuMugshotViewModel MakeTile() => Reflect.Uninitialized<NpcsMenuMugshotViewModel>();

    // Arming runs the ModsViewModel -> Settings.ModSettings sync, which throws on this
    // uninitialised instance and is swallowed by design (a sync failure must not
    // block the render). Set the field directly to isolate the latch semantics.
    private static void Arm(NpcSelectionBarViewModel bar) =>
        Reflect.SetField(bar, "_forcedAutoGenPending", true);

    [AvaloniaFact]
    public void NotPendingUntilArmed()
    {
        NpcSelectionBarViewModel bar = MakeBar();
        bar.IsForcedAutoGenRegenerationPending(MakeTile()).Should().BeFalse();
    }

    [AvaloniaFact]
    public void ArmedIsPendingForEveryTile()
    {
        NpcSelectionBarViewModel bar = MakeBar();
        Arm(bar);

        // The whole rebuilt row must force, not just the first tile consulted.
        bar.IsForcedAutoGenRegenerationPending(MakeTile()).Should().BeTrue();
        bar.IsForcedAutoGenRegenerationPending(MakeTile()).Should().BeTrue();
    }

    [AvaloniaFact]
    public void ProbingDoesNotConsume()
    {
        NpcSelectionBarViewModel bar = MakeBar();
        Arm(bar);
        NpcsMenuMugshotViewModel tile = MakeTile();

        // LoadInitialImageAsync probes before TryAutoGenerationSourceAsync does;
        // if the probe consumed, the render itself would never see the force.
        bar.IsForcedAutoGenRegenerationPending(tile).Should().BeTrue();
        bar.IsForcedAutoGenRegenerationPending(tile).Should().BeTrue();
    }

    [AvaloniaFact]
    public void ServedTileStopsForcingButOtherTilesStillDo()
    {
        NpcSelectionBarViewModel bar = MakeBar();
        Arm(bar);
        NpcsMenuMugshotViewModel rendered = MakeTile();
        NpcsMenuMugshotViewModel other = MakeTile();

        bar.MarkForcedAutoGenRegenerationServed(rendered);

        bar.IsForcedAutoGenRegenerationPending(rendered).Should().BeFalse();
        bar.IsForcedAutoGenRegenerationPending(other).Should().BeTrue();
    }

    [AvaloniaFact]
    public void UnservedTileStillForcesAfterACancelledRender()
    {
        NpcSelectionBarViewModel bar = MakeBar();
        Arm(bar);
        NpcsMenuMugshotViewModel tile = MakeTile();

        // A cancelled render reports Generated=false, so the caller never marks
        // it served — the re-kick must still force.
        bar.IsForcedAutoGenRegenerationPending(tile).Should().BeTrue();
        bar.IsForcedAutoGenRegenerationPending(tile).Should().BeTrue();
    }

    [AvaloniaFact]
    public void ClearingDropsPendingAndServeHistory()
    {
        NpcSelectionBarViewModel bar = MakeBar();
        Arm(bar);
        NpcsMenuMugshotViewModel tile = MakeTile();
        bar.MarkForcedAutoGenRegenerationServed(tile);

        Reflect.InvokeVoid(bar, "ClearForcedAutoGenRegeneration");

        bar.IsForcedAutoGenRegenerationPending(tile).Should().BeFalse();

        // Re-arming after a clear (AG toggled off, then on again) must give the
        // same tile object a fresh forced render rather than remembering it.
        Arm(bar);
        bar.IsForcedAutoGenRegenerationPending(tile).Should().BeTrue();
    }

    [AvaloniaFact]
    public void ServeHistoryIsPerTileIdentityNotValueEquality()
    {
        NpcSelectionBarViewModel bar = MakeBar();
        Arm(bar);
        NpcsMenuMugshotViewModel a = MakeTile();
        NpcsMenuMugshotViewModel b = MakeTile();

        bar.MarkForcedAutoGenRegenerationServed(a);
        bar.MarkForcedAutoGenRegenerationServed(a); // idempotent

        bar.IsForcedAutoGenRegenerationPending(a).Should().BeFalse();
        bar.IsForcedAutoGenRegenerationPending(b).Should().BeTrue();
    }
}

/// <summary>
/// The second half of the AG force decision: the latch above only ARMS a
/// re-render — a tile also has to be one the user is plausibly trying to repair.
/// This is the predicate that decides that
/// (InternalMugshotMetadata.RecordsMissingInstallableAssets, reached from
/// NpcsMenuMugshotViewModel.ShouldForceAutoGenRegeneration via a PNG metadata read).
///
/// Without it an AG click re-rendered every tile in the row at seconds each,
/// including intact mugshots it could not improve. The line it draws is
/// "installable": a missing mesh or texture appears once the user adds the mod
/// folder holding it, whereas a broken physics-config link and a FaceGen/records
/// mismatch are not absent files — treating those as re-renderable would make a
/// correct render look repairable forever.
/// </summary>
public class ForcedRegenerationScopeTests
{
    private static readonly string[] Strings1 = new[] { @"meshes\actors\character\Chaconne\femalebody_1.nif" };
    private static readonly string[] Strings2 = new[] { @"textures\actors\character\Chaconne\femalebody_d.dds" };
    private static readonly string[] Strings3 = new[] { "Outfit texture not found: textures\\armor\\steel\\gauntlets_d.dds" };
    private static readonly string[] Strings4 = new[] { "SMP config not found: physics\\wig.xml" };

    private static readonly FormKey Npc = FormKey.Factory("000D67:EMCompViljaSkyrim.esp");

    private static string Json(
        IReadOnlyList<string>? missingMeshes = null,
        IReadOnlyList<string>? missingTextures = null,
        string? faceGenMismatch = null,
        IReadOnlyList<string>? physicsNotices = null,
        IReadOnlyList<string>? missingOutfitAssets = null) =>
        InternalMugshotMetadata.Build(
            Npc, new InternalMugshotSettings(),
            effectiveIncludeDefaultOutfit: false, effectiveIncludeHeadgear: false,
            effectiveOutfitIdentity: "none",
            missingMeshes: missingMeshes,
            missingTextures: missingTextures,
            faceGenMismatch: faceGenMismatch,
            physicsConfigNotices: physicsNotices,
            missingOutfitAssets: missingOutfitAssets);

    [AvaloniaFact]
    public void IntactRenderDoesNotForce()
    {
        InternalMugshotMetadata.RecordsMissingInstallableAssets(Json()).Should().BeFalse();
    }

    [AvaloniaFact]
    public void MissingMeshesForce()
    {
        string json = Json(missingMeshes: Strings1);
        InternalMugshotMetadata.RecordsMissingInstallableAssets(json).Should().BeTrue();
    }

    [AvaloniaFact]
    public void MissingTexturesForce()
    {
        string json = Json(missingTextures: Strings2);
        InternalMugshotMetadata.RecordsMissingInstallableAssets(json).Should().BeTrue();
    }

    [AvaloniaFact]
    public void MissingOutfitAssetsForce()
    {
        // Same user action fixes these — the folder that was never added.
        string json = Json(missingOutfitAssets: Strings3);
        InternalMugshotMetadata.RecordsMissingInstallableAssets(json).Should().BeTrue();
    }

    [AvaloniaFact]
    public void PhysicsNoticesDoNotForce()
    {
        // The render is correct; nothing the user installs changes it.
        string json = Json(physicsNotices: Strings4);
        InternalMugshotMetadata.RecordsMissingInstallableAssets(json).Should().BeFalse();
    }

    [AvaloniaFact]
    public void FaceGenMismatchDoesNotForce()
    {
        // A records-vs-FaceGen disagreement, not an absent file.
        string json = Json(faceGenMismatch: "FaceGen head parts differ from the NPC record");
        InternalMugshotMetadata.RecordsMissingInstallableAssets(json).Should().BeFalse();
    }

    [AvaloniaFact]
    public void AbsentOrUnreadableMetadataDoesNotForce()
    {
        // Hand-placed PNGs (no Parameters chunk) and unparseable stamps must not
        // be dragged into a re-render loop.
        InternalMugshotMetadata.RecordsMissingInstallableAssets(null).Should().BeFalse();
        InternalMugshotMetadata.RecordsMissingInstallableAssets("").Should().BeFalse();
        InternalMugshotMetadata.RecordsMissingInstallableAssets("{not json").Should().BeFalse();
    }
}
