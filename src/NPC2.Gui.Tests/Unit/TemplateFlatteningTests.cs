using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// Template flattening (Settings.TemplateHandlingMode = GiveEachNpcOwnCopy): the shared field
/// copier <see cref="Auxilliary.CopyInheritedAppearance"/> — lifted from SkyPatcherInterface so
/// record mode and SkyPatcher mode flatten identically — and the Patcher's gate that decides
/// whether a terminus record is resolved for flattening at all
/// (<c>Patcher.ResolveAppearanceTerminusRecord</c>).
///
/// The ladder-side consequences of flattening (destination = own path, WinnerInPlace → Winner)
/// are covered in <c>FaceGenLadderTests</c>; the SkyPatcher surrogate overlay is covered
/// in <c>PatcherTemplateInheritanceTests</c>.
/// </summary>
public class TemplateFlatteningTests
{
    // ---- Auxilliary.CopyInheritedAppearance --------------------------------------------------

    /// <summary>A terminus with every Traits-governed field populated distinctly.</summary>
    private static Npc FullTerminus(SkyrimMod mod)
    {
        Npc terminus = MutagenFixtures.NewNpc(mod, "Terminus", female: true,
            race: MutagenFixtures.NewRace(mod, "TerminusRace"));
        terminus.HeadTexture.SetTo(mod.TextureSets.AddNew().FormKey);
        terminus.HairColor.SetTo(mod.Colors.AddNew().FormKey);
        terminus.WornArmor.SetTo(mod.Armors.AddNew().FormKey);
        terminus.Height = 1.05f;
        terminus.Weight = 42f;
        terminus.TextureLighting = System.Drawing.Color.FromArgb(10, 20, 30);
        terminus.HeadParts.Add(mod.HeadParts.AddNew().FormKey.ToLink<IHeadPartGetter>());
        terminus.HeadParts.Add(mod.HeadParts.AddNew().FormKey.ToLink<IHeadPartGetter>());
        terminus.FaceMorph = new NpcFaceMorph { BrowsForwardVsBack = 0.5f };
        terminus.FaceParts = new NpcFaceParts();
        terminus.TintLayers.Add(new TintLayer { Index = 3 });
        return terminus;
    }

    [Fact]
    public void CopyInheritedAppearanceCopiesEveryTraitsGovernedField()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc terminus = FullTerminus(mod);
        Npc target = MutagenFixtures.NewNpc(mod, "Target");

        Auxilliary.CopyInheritedAppearance(target, terminus);

        target.Race.FormKey.Should().Be(terminus.Race.FormKey);
        target.HeadTexture.FormKey.Should().Be(terminus.HeadTexture.FormKey);
        target.HairColor.FormKey.Should().Be(terminus.HairColor.FormKey);
        target.WornArmor.FormKey.Should().Be(terminus.WornArmor.FormKey);
        target.Height.Should().Be(terminus.Height);
        target.Weight.Should().Be(terminus.Weight);
        target.TextureLighting.Should().Be(terminus.TextureLighting);
        target.HeadParts.Select(h => h.FormKey).Should()
            .Equal(terminus.HeadParts.Select(h => h.FormKey));
        target.FaceMorph!.BrowsForwardVsBack.Should().Be(0.5f);
        target.FaceParts.Should().NotBeNull();
        target.TintLayers.Should().ContainSingle().Which.Index.Should().Be((ushort)3);
    }

    [Fact]
    public void CopyInheritedAppearanceReplacesListsInsteadOfAppending()
    {
        // The target's own head parts / tint layers are the inert donor leftovers; keeping them
        // alongside the terminus's would hand the engine a head no FaceGen matches.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc terminus = FullTerminus(mod);
        Npc target = MutagenFixtures.NewNpc(mod, "Target");
        target.HeadParts.Add(mod.HeadParts.AddNew().FormKey.ToLink<IHeadPartGetter>());
        target.TintLayers.Add(new TintLayer { Index = 99 });

        Auxilliary.CopyInheritedAppearance(target, terminus);

        target.HeadParts.Select(h => h.FormKey).Should()
            .Equal(terminus.HeadParts.Select(h => h.FormKey));
        target.TintLayers.Should().ContainSingle().Which.Index.Should().Be((ushort)3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CopyInheritedAppearanceSexFollowsTheFaceBothDirections(bool terminusFemale)
    {
        // Sex drives which head parts and FaceGen the engine builds, so it must follow the
        // terminus in BOTH directions — clearing matters as much as setting.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc terminus = MutagenFixtures.NewNpc(mod, "Terminus", female: terminusFemale);
        Npc target = MutagenFixtures.NewNpc(mod, "Target", female: !terminusFemale);

        Auxilliary.CopyInheritedAppearance(target, terminus);

        target.Configuration.Flags.HasFlag(NpcConfiguration.Flag.Female)
            .Should().Be(terminusFemale);
    }

    [Fact]
    public void CopyInheritedAppearanceDoesNotTouchTheTraitsFlag()
    {
        // Clearing Traits is the CALLER's half of the flatten, kept at the decision site. The
        // copier changing it too would hide the decision and break callers that only want fields.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc terminus = MutagenFixtures.NewNpc(mod, "Terminus");
        Npc target = MutagenFixtures.NewNpc(mod, "Target", traitsTemplate: true, template: terminus);

        Auxilliary.CopyInheritedAppearance(target, terminus);

        target.Configuration.TemplateFlags.HasFlag(NpcConfiguration.TemplateFlag.Traits)
            .Should().BeTrue();
        target.Template.FormKey.Should().Be(terminus.FormKey,
            "the TPLT link also drives non-appearance inheritance and must survive");
    }

    // ---- Patcher.ResolveAppearanceTerminusRecord gating --------------------------------------
    //
    // The method needs the environment only on its POSITIVE path (resolving the terminus through
    // the link cache), so an uninitialised Patcher proves the gates: any gated-off input must
    // return null before the environment is ever touched — an NRE here means a gate was removed.

    private static INpcGetter? Resolve(FaceGenLadderDecision? decision) =>
        Reflect.Invoke<INpcGetter>(Reflect.Uninitialized<Patcher>(),
            "ResolveAppearanceTerminusRecord", decision, null, new HashSet<string>(), false);

    private static FaceGenLadderDecision Decision(FaceGenChainStatus chain, bool flatten) =>
        FaceGenLadder.Classify(new FaceGenLadderInputs(
            NpcIdentifier: "Test NPC",
            TargetFormKey: MutagenFixtures.Fk("083279:Skyrim.esm"),
            DonorFormKey: MutagenFixtures.Fk("083279:Skyrim.esm"),
            SubjectFormKey: MutagenFixtures.Fk("03DE70:Skyrim.esm"),
            ChainStatus: chain,
            ModName: "Some Mod",
            Mode: FaceGenDestinationMode.Record,
            SourceNif: FaceGenAssetPresence.LooseFile,
            SourceDds: FaceGenAssetPresence.LooseFile,
            SourceHasPluginRecord: true,
            OriginRecordExists: true,
            OriginNif: FaceGenAssetPresence.LooseFile,
            OriginDds: FaceGenAssetPresence.LooseFile,
            WinnerNifExists: true,
            WinnerNifOwner: null,
            WinnerDdsExists: true,
            OriginNifCompatible: null,
            WinnerNifCompatible: null,
            LegacyDonorNif: FaceGenAssetPresence.NotFound,
            LegacyDonorDds: FaceGenAssetPresence.NotFound,
            FlattenTemplateChain: flatten));

    [Fact]
    public void NoDecisionResolvesNothing()
    {
        Resolve(null).Should().BeNull();
    }

    [Fact]
    public void InheritModeNeverFlattensEvenWithAResolvedChain()
    {
        // The default setting: a resolved chain stays inherited, in SkyPatcher mode too — this
        // is the behaviour change from the previously unconditional SkyPatcher flatten.
        Resolve(Decision(FaceGenChainStatus.Resolved, flatten: false)).Should().BeNull();
    }

    [Theory]
    [InlineData(FaceGenChainStatus.NotTemplated)]
    [InlineData(FaceGenChainStatus.LeveledTerminus)]
    [InlineData(FaceGenChainStatus.Unfollowable)]
    public void OwnCopyModeOnlyAResolvedChainQualifies(FaceGenChainStatus chain)
    {
        // A levelled terminus has no fixed face to copy (the game picks an actor at runtime) and
        // an unfollowable chain has no terminus at all — both keep inheriting with the toggle on.
        Resolve(Decision(chain, flatten: true)).Should().BeNull();
    }

    // ---- Patcher.FlattenedFaceGenSubject ------------------------------------------------------
    //
    // The wig→HeadPart converter bakes into the FaceGen this NPC ends up wearing. Under a flatten
    // that mesh is the TERMINUS's, copied to the NPC's own path; otherwise it is the donor's own
    // (null = "use the donor"). Same gate as ResolveAppearanceTerminusRecord, so mesh, record and
    // bake cannot disagree about whose face this is.

    private static FormKey? Subject(FaceGenLadderDecision? decision) =>
        Reflect.InvokeStatic<Patcher, FormKey?>("FlattenedFaceGenSubject", decision);

    [Fact]
    public void FlattenedFaceGenSubjectIsTheTerminusWhenFlattening()
    {
        Subject(Decision(FaceGenChainStatus.Resolved, flatten: true))
            .Should().Be(MutagenFixtures.Fk("03DE70:Skyrim.esm"));
    }

    [Fact]
    public void FlattenedFaceGenSubjectIsTheDonorsOwnInInheritMode()
    {
        // An inheriting NPC receives no FaceGen at its own path, so there is no bake target and
        // the converter must go on declining exactly as before.
        Subject(Decision(FaceGenChainStatus.Resolved, flatten: false)).Should().BeNull();
    }

    [Theory]
    [InlineData(FaceGenChainStatus.NotTemplated)]
    [InlineData(FaceGenChainStatus.LeveledTerminus)]
    [InlineData(FaceGenChainStatus.Unfollowable)]
    public void FlattenedFaceGenSubjectIsTheDonorsOwnWhenNoChainIsFlattened(FaceGenChainStatus chain)
    {
        Subject(Decision(chain, flatten: true)).Should().BeNull();
    }

    // ---- Patcher.RecordOutfitIsInert ----------------------------------------------------------
    //
    // The Inventory template flag makes the engine read the NPC's inventory — default outfit
    // included — from its template, so a wig forwarded into DefaultOutfit is never worn. Measured
    // 2026-07-28 on Captain Hargar: identical head parts, skin and DefaultOutfit link to his
    // terminus, differing only in this flag, and only he came out bald.

    private static bool OutfitInert(Settings settings, INpcGetter winner, INpcGetter donor)
    {
        Patcher patcher = Reflect.Uninitialized<Patcher>();
        Reflect.SetField(patcher, "_settings", settings);
        return Reflect.Invoke<bool>(patcher, "RecordOutfitIsInert", winner, donor);
    }

    private static Npc InventoryTemplated(SkyrimMod mod, string editorId, INpcGetter template)
    {
        Npc npc = MutagenFixtures.NewNpc(mod, editorId);
        npc.Configuration.TemplateFlags |= NpcConfiguration.TemplateFlag.Inventory;
        npc.Template.SetTo(template);
        return npc;
    }

    [Theory]
    [InlineData(PatchingMode.CreateAndPatch)]
    [InlineData(PatchingMode.Create)]
    public void OutfitIsInertWhenTheWrittenRecordInheritsItsInventory(PatchingMode mode)
    {
        // Each mode writes a different record, so each has to read the flag off its own.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc plain = MutagenFixtures.NewNpc(mod, "Plain");
        Npc templated = InventoryTemplated(mod, "Templated", template);

        var settings = new Settings { PatchingMode = mode, OutputBackend = OutputBackend.ESP };
        (INpcGetter? winner, INpcGetter? donor) = mode == PatchingMode.CreateAndPatch
            ? ((INpcGetter)templated, (INpcGetter)plain)
            : (plain, templated);

        OutfitInert(settings, winner, donor).Should().BeTrue();
        OutfitInert(settings, plain, plain).Should().BeFalse("neither record inherits its inventory");
    }

    [Fact]
    public void OutfitIsNotInertWithoutATemplateToInheritFrom()
    {
        // The flag alone decides nothing: with no template link there is nowhere for the engine
        // to read an inventory from, so the record's own outfit stands.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, "Dangling");
        npc.Configuration.TemplateFlags |= NpcConfiguration.TemplateFlag.Inventory;

        OutfitInert(new Settings { PatchingMode = PatchingMode.CreateAndPatch }, npc, npc)
            .Should().BeFalse();
    }

    [Fact]
    public void OutfitIsNotInertInSkyPatcherMode()
    {
        // SkyPatcher applies the outfit at runtime with SetOutfit, which acts on the actor and
        // never consults the record's template flags — so nothing needs rerouting there.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc templated = InventoryTemplated(mod, "Templated", template);

        var settings = new Settings
        {
            PatchingMode = PatchingMode.CreateAndPatch,
            OutputBackend = OutputBackend.SkyPatcher,
        };

        OutfitInert(settings, templated, templated).Should().BeFalse();
    }

    [Fact]
    public void OutfitIsNotInertForTraitsTemplatingAlone()
    {
        // Traits governs the face, not the inventory. A flatten clears Traits and never touches
        // Inventory, so the two must not be conflated.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc traitsOnly = MutagenFixtures.NewNpc(mod, "TraitsOnly", traitsTemplate: true, template: template);

        OutfitInert(new Settings { PatchingMode = PatchingMode.CreateAndPatch }, traitsOnly, traitsOnly)
            .Should().BeFalse();
    }

    // ---- Mugshot template badge (NpcSelectionBarViewModel.ShouldTreatTemplateAsPerNpc) --------------
    //
    // Decides whether the issue "!" stays red ("whichever mod you pick, this NPC shows the
    // template's face") or drops to the warning colour ("this mod's copy of that face lands on
    // this NPC's own record"). Must agree with the patcher's own flatten gate — see
    // Patcher.ResolveAppearanceTerminusRecord, which requires mode AND a resolved chain.

    private static bool PerNpc(TemplateHandlingMode mode, bool hasTemplate = true, bool levelled = false) =>
        NpcSelectionBarViewModel.ShouldTreatTemplateAsPerNpc(mode, hasTemplate, levelled);

    [Fact]
    public void TemplateBadgeIsPerNpcOnlyInOwnCopyMode()
    {
        PerNpc(TemplateHandlingMode.GiveEachNpcOwnCopy).Should().BeTrue();
        PerNpc(TemplateHandlingMode.InheritFromTemplate).Should().BeFalse(
            "the default mode really does ignore the mod picked here");
    }

    [Fact]
    public void TemplateBadgeStaysInheritedForALevelledChainEvenInOwnCopyMode()
    {
        // The game picks the actor at runtime, so the chain is never flattened whatever the mode
        // says. Whole classes of generic vanilla actors land here, so claiming per-NPC control
        // for them would be wrong on a large population.
        PerNpc(TemplateHandlingMode.GiveEachNpcOwnCopy, levelled: true).Should().BeFalse();
    }

    [Fact]
    public void TemplateBadgeStaysInheritedWithNoTemplateToFollow()
    {
        PerNpc(TemplateHandlingMode.GiveEachNpcOwnCopy, hasTemplate: false).Should().BeFalse();
    }

    [Fact]
    public void PerNpcTemplateTooltipReplacesTheInheritWordingAndStaysReadable()
    {
        // It REPLACES the scan-time message (which states the opposite rule) rather than being
        // appended to it, so it has to stand alone: name the mod, name the setting that caused
        // this, and carry none of the jargon or FormKeys the stored message uses.
        string text = NpcSelectionBarViewModel.BuildPerNpcTemplateTooltip("Some Appearance Mod");

        text.Should().Contain("Some Appearance Mod", "the user needs to know whose face they get");
        text.Should().Contain(HandlingModeDisplay.ToDisplayString(TemplateHandlingMode.GiveEachNpcOwnCopy),
            "the setting has to be findable from the tooltip");
        text.Should().NotContain("Traits", "'the Traits flag' means nothing to most users");
        text.Should().NotContain(":", "a FormKey would leak in as 'xxxxxx:Plugin.esp'");
    }

    // ---- NPC-list red ! on a template source (NpcSelectionBarViewModel.SelectTemplateConflicts) -------
    //
    // A user picked a different mod for a templated NPC than for its template, under "Give each
    // NPC its own copy", and still got the red "template relationship may cause appearance issues"
    // mark: the indicator predated the mode and never consulted it. A flattened chain means the
    // template's selection no longer reaches the referencing NPC, so there is nothing to clash.

    private static readonly FormKey TemplateUserA = FormKey.Factory("000801:AppearanceA.esp");
    private static readonly FormKey TemplateUserB = FormKey.Factory("000802:AppearanceB.esp");

    private static List<(string ModName, FormKey NpcFormKey, string NpcDisplayName)> TemplateRefs() => new()
    {
        ("Mod A", TemplateUserA, "Bandit A"),
        ("Mod B", TemplateUserB, "Bandit B"),
        ("Template Mod", FormKey.Factory("000803:Template.esp"), "Same Mod"),
    };

    [Fact]
    public void TemplateConflictInheritModeFlagsEveryDifferentMod()
    {
        List<(string ModName, FormKey NpcFormKey, string NpcDisplayName)> conflicts = NpcSelectionBarViewModel.SelectTemplateConflicts("template mod", TemplateRefs(), _ => false);

        conflicts.Select(c => c.NpcFormKey).Should().BeEquivalentTo(new[] { TemplateUserA, TemplateUserB },
            "an inheriting NPC really does wear the template's face, not its own pick; the same " +
            "mod (case-insensitively) is no clash");
    }

    [Fact]
    public void TemplateConflictOwnCopyModeFlagsNothing()
    {
        NpcSelectionBarViewModel.SelectTemplateConflicts("Template Mod", TemplateRefs(), _ => true)
            .Should().BeEmpty("each referencing NPC gets its own mod's face, whatever the template has selected");
    }

    [Fact]
    public void TemplateConflictPerModOverrideOnlyClearsThatMod()
    {
        List<(string ModName, FormKey NpcFormKey, string NpcDisplayName)> conflicts = NpcSelectionBarViewModel.SelectTemplateConflicts("Template Mod", TemplateRefs(),
            modName => modName == "Mod A");

        conflicts.Select(c => c.NpcFormKey).Should().Equal(TemplateUserB);
    }

    [Fact]
    public void TemplateConflictTooltipStatesTheOutcomeAndNamesTheSetting()
    {
        string text = NpcSelectionBarViewModel.BuildTemplateConflictTooltip("Template Mod",
            new[] { ("Mod A", TemplateUserA, "Bandit A") });

        text.Should().Contain("Bandit A").And.Contain("[Mod A]").And.Contain("[Template Mod]");
        text.Should().Contain(HandlingModeDisplay.ToDisplayString(TemplateHandlingMode.GiveEachNpcOwnCopy),
            "the remedy setting has to be findable from the tooltip");
        text.Should().NotContain("may cause", "the outcome is certain while the mark shows, so say it");
    }

    // ---- Randomize's inherited-template note (NpcSelectionBarViewModel.BuildInheritedTemplateRandomizeNote)
    //
    // Randomize used to list every templated NPC it could not assign under "had no candidate that
    // passed validation", which reads as breakage: those NPCs have no face of their own, so an
    // unassigned one still shows its template's face in game exactly as intended. They are counted
    // and summarised by this note instead. The same gate as the badge decides which side an NPC
    // lands on, so under GiveEachNpcOwnCopy a real miss keeps its individual entry.

    [Fact]
    public void InheritedTemplateNoteReadsAsAnOutcomeNotAFailure()
    {
        string text = NpcSelectionBarViewModel.BuildInheritedTemplateRandomizeNote(570);

        text.Should().Contain("570");
        text.Should().NotContainAny("failed", "invalid", "could not", "error");
        text.Should().NotContain("Traits", "'the Traits flag' means nothing to most users");
    }

    [Fact]
    public void InheritedTemplateNoteDoesNotSendTheUserToTheTemplateSetting()
    {
        // Deliberate: the outcome is already correct, so naming a mode switch the user never asked
        // about is noise on a message most of them will only skim.
        NpcSelectionBarViewModel.BuildInheritedTemplateRandomizeNote(5)
            .Should().NotContain(HandlingModeDisplay.ToDisplayString(TemplateHandlingMode.GiveEachNpcOwnCopy));
    }

    // ---- Randomize's cleared-selection note (NpcSelectionBarViewModel.BuildClearedSelectionsRandomizeNote)
    //
    // An NPC randomize could not place ends the run unselected instead of keeping the pick it
    // arrived with. That is the one destructive thing a run does that the confirmation dialog does
    // not enumerate up front (it counts selections to be replaced, not removed), so the summary has
    // to own up to it plainly.

    [Fact]
    public void ClearedSelectionsNoteSaysSelectionsWereRemoved()
    {
        string text = NpcSelectionBarViewModel.BuildClearedSelectionsRandomizeNote(91);

        text.Should().Contain("91");
        text.Should().ContainAny("removed", "unselected");
        text.Should().NotContain("Traits", "'the Traits flag' means nothing to most users");
    }

    // ---- Randomize's out-of-load-order warning (NpcSelectionBarViewModel.BuildNotInLoadOrderRandomizeNote)
    //
    // Randomize only randomizes NPCs whose base record resolves in the current load order,
    // mirroring the Validator's "Base NPC not found in load order" screen. NPCs excluded by that
    // gate keep whatever selection they arrived with — the one survival path a run leaves open —
    // and that surviving selection is exactly what pre-patch validation later rejects, so the
    // completion dialog has to warn about it rather than skip them silently.

    [Fact]
    public void NotInLoadOrderNoteExplainsTheSkipAndTheSurvivingSelection()
    {
        string text = NpcSelectionBarViewModel.BuildNotInLoadOrderRandomizeNote(4);

        text.Should().Contain("4");
        text.Should().Contain("load order", "the reason has to match what the Validator will later report");
        // The note must own up to the selection that survives the run.
        text.Should().ContainAny("left unchanged", "kept", "untouched");
        text.Should().Contain("validation", "the user needs to know this will resurface at patch time");
        text.Should().NotContain("Traits", "'the Traits flag' means nothing to most users");
    }

    [Fact]
    public void InheritedTemplateNoteDoesNotClaimTheNpcsWereLeftUntouched()
    {
        // These NPCs are cleared like any other unplaced NPC; only the reason they could not be
        // placed differs. Saying "left unchanged" would describe the older behaviour, under which
        // a stale selection survived the run and later showed up in the output validator paired
        // against a template that had been randomized to a different mod.
        NpcSelectionBarViewModel.BuildInheritedTemplateRandomizeNote(570)
            .Should().NotContainAny("unchanged", "untouched", "kept");
    }

    [Theory]
    [InlineData(null, TemplateHandlingMode.GiveEachNpcOwnCopy, TemplateHandlingMode.GiveEachNpcOwnCopy)]
    [InlineData(TemplateHandlingMode.InheritFromTemplate, TemplateHandlingMode.GiveEachNpcOwnCopy, TemplateHandlingMode.InheritFromTemplate)]
    [InlineData(TemplateHandlingMode.GiveEachNpcOwnCopy, TemplateHandlingMode.InheritFromTemplate, TemplateHandlingMode.GiveEachNpcOwnCopy)]
    public void ResolveTemplateHandlingModeMatchesTheModelSideResolver(
        TemplateHandlingMode? perMod, TemplateHandlingMode global, TemplateHandlingMode expected)
    {
        // The badge reads the override off the VM, the patcher reads it off the model; both must
        // land on the same answer or the tooltip would promise something the run does not do.
        var settings = new Settings { TemplateHandlingMode = global };

        settings.ResolveTemplateHandlingMode(perMod).Should().Be(expected);
        settings.GetEffectiveTemplateHandlingMode(new ModSetting
        {
            DisplayName = "Some Mod",
            ModTemplateHandlingMode = perMod,
        }).Should().Be(expected);
    }

    // ---- Per-mod override resolution (Settings.GetEffectiveTemplateHandlingMode) -------------
    //
    // Mirrors the wig/antler per-mod pattern: null = fall back to the global setting. Unlike
    // those resolvers there is deliberately no detection or output-mode gate — see the
    // resolver's doc for why a stale override on a template-less mod is inert.

    [Theory]
    [InlineData(null, TemplateHandlingMode.InheritFromTemplate, TemplateHandlingMode.InheritFromTemplate)]
    [InlineData(null, TemplateHandlingMode.GiveEachNpcOwnCopy, TemplateHandlingMode.GiveEachNpcOwnCopy)]
    [InlineData(TemplateHandlingMode.GiveEachNpcOwnCopy, TemplateHandlingMode.InheritFromTemplate, TemplateHandlingMode.GiveEachNpcOwnCopy)]
    [InlineData(TemplateHandlingMode.InheritFromTemplate, TemplateHandlingMode.GiveEachNpcOwnCopy, TemplateHandlingMode.InheritFromTemplate)]
    public void EffectiveModePerModOverrideWinsNullFallsBackToGlobal(
        TemplateHandlingMode? perMod, TemplateHandlingMode global, TemplateHandlingMode expected)
    {
        var settings = new Settings { TemplateHandlingMode = global };
        var mod = new ModSetting { DisplayName = "Some Mod", ModTemplateHandlingMode = perMod };

        settings.GetEffectiveTemplateHandlingMode(mod).Should().Be(expected);
    }

    [Fact]
    public void EffectiveModeNullModSettingFallsBackToGlobal()
    {
        var settings = new Settings { TemplateHandlingMode = TemplateHandlingMode.GiveEachNpcOwnCopy };

        settings.GetEffectiveTemplateHandlingMode(null)
            .Should().Be(TemplateHandlingMode.GiveEachNpcOwnCopy);
    }

    [Fact]
    public void HasTemplatedNpcsTracksTheScannedTemplateNotifications()
    {
        // The dropdown's visibility gate: derived from the persisted per-NPC notification map
        // (same lifecycle as the wig detection sets), specifically the Template entries — a mod
        // with only FaceGen-only notifications is not a templated-NPC mod.
        FormKey npc = MutagenFixtures.Fk("083279:Skyrim.esm");
        var mod = new ModSetting { DisplayName = "Some Mod" };

        mod.HasTemplatedNpcs.Should().BeFalse("no notifications at all");

        mod.NpcFormKeysToNotifications[npc] = (NpcIssueType.FaceGenOnly, "facegen only", null);
        mod.HasTemplatedNpcs.Should().BeFalse("FaceGen-only notifications are not template ones");

        mod.NpcFormKeysToNotifications[npc] = (NpcIssueType.Template, "templated", null);
        mod.HasTemplatedNpcs.Should().BeTrue();
    }
}
