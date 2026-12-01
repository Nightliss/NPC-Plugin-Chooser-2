using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Locks the effective-mode resolution matrix shared by the patcher
/// (<see cref="Settings.GetEffectiveWigMode"/>) and the renderer/staleness
/// side (<see cref="Settings.GetEffectiveRenderWigMode"/>): active in
/// Create-and-Patch record mode and in SkyPatcher mode (either PatchingMode),
/// inert in plain Create record mode or without detections; per-mod override
/// beats the global default; the harness-only render override forces the
/// depicted mode when (and only when) the mod has detections.
/// </summary>
public class WigHandlingModeResolutionTests
{
    private static readonly FormKey WigKey = MutagenFixtures.Fk("000808:FoxGloveAuri.esp");
    private static readonly FormKey AntlerKey = MutagenFixtures.Fk("000A0C:FoxGloveAuri.esp");

    private static ModSetting ModWithWig(WigHandlingMode? perMod = null) => new()
    {
        DisplayName = "FoxGlove",
        DetectedWigArmors = { WigKey },
        ModWigHandlingMode = perMod,
    };

    private static ModSetting ModWithAntler(AntlerHandlingMode? perMod = null) => new()
    {
        DisplayName = "FoxGlove",
        DetectedAntlerArmors = { AntlerKey },
        ModAntlerHandlingMode = perMod,
    };

    private static Settings NewSettings(PatchingMode mode, bool skyPatcher = false,
        WigHandlingMode globalDefault = WigHandlingMode.ForwardToSkin,
        AntlerHandlingMode antlerDefault = AntlerHandlingMode.ForwardToSkin) => new()
        {
            PatchingMode = mode,
            OutputBackend = skyPatcher ? OutputBackend.SkyPatcher : OutputBackend.ESP,
            DefaultWigHandlingMode = globalDefault,
            DefaultAntlerHandlingMode = antlerDefault,
        };

    [Fact]
    public void NoDetectionsIsAlwaysNone()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        var mod = new ModSetting { DisplayName = "Plain" };

        settings.GetEffectiveWigMode(mod).Should().Be(WigHandlingMode.None);
        settings.GetEffectiveWigMode(null).Should().Be(WigHandlingMode.None);
        settings.GetEffectiveRenderWigMode(mod).Should().Be(WigHandlingMode.None);
    }




    // The wig and antler classes share one resolution matrix; mode names are compared as strings so one theory covers both enums.
    private static string Effective(Settings settings, bool antler, string? perMod = null) => antler
        ? settings.GetEffectiveAntlerMode(ModWithAntler(perMod == null ? null : Enum.Parse<AntlerHandlingMode>(perMod))).ToString()
        : settings.GetEffectiveWigMode(ModWithWig(perMod == null ? null : Enum.Parse<WigHandlingMode>(perMod))).ToString();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlainCreateRecordModeIsInert(bool antler) =>
        Effective(NewSettings(PatchingMode.Create), antler).Should().Be("None");

    [Theory]
    [InlineData(false, "ForwardToOutfit")]
    [InlineData(true, "Remove")]
    public void CreateAndPatchUsesGlobalDefaultWhenPerModIsNull(bool antler, string globalDefault)
    {
        Settings settings = antler
            ? NewSettings(PatchingMode.CreateAndPatch, antlerDefault: Enum.Parse<AntlerHandlingMode>(globalDefault))
            : NewSettings(PatchingMode.CreateAndPatch, globalDefault: Enum.Parse<WigHandlingMode>(globalDefault));

        Effective(settings, antler).Should().Be(globalDefault);
    }

    [Theory]
    [InlineData(false, "None")]
    [InlineData(false, "ForwardToOutfit")]
    [InlineData(true, "None")]
    [InlineData(true, "Remove")]
    public void PerModOverrideBeatsGlobalDefault(bool antler, string perMod) =>
        Effective(NewSettings(PatchingMode.CreateAndPatch), antler, perMod).Should().Be(perMod);

    [Theory]
    [InlineData(false, "ForwardToSkin")]
    [InlineData(true, "Remove")]
    public void RenderOverrideForcesDepictedModeOnlyWithDetections(bool antler, string forced)
    {
        Settings settings = NewSettings(PatchingMode.Create); // patch-side inert
        var plain = new ModSetting { DisplayName = "Plain" };
        if (antler)
        {
            settings.InternalMugshot.AntlerModeOverride = Enum.Parse<AntlerHandlingMode>(forced);
        }
        else
        {
            settings.InternalMugshot.WigModeOverride = Enum.Parse<WigHandlingMode>(forced);
        }

        (antler ? settings.GetEffectiveRenderAntlerMode(ModWithAntler()).ToString() : settings.GetEffectiveRenderWigMode(ModWithWig()).ToString())
            .Should().Be(forced, "the harness override wins regardless of the output-mode gate");
        Effective(settings, antler).Should().Be("None", "the override must never leak into the patcher");
        (antler ? settings.GetEffectiveRenderAntlerMode(plain).ToString() : settings.GetEffectiveRenderWigMode(plain).ToString())
            .Should().Be("None", "detection is still required");
    }

    [Fact]
    public void SkyPatcherModeActivatesInEitherPatchingMode()
    {
        NewSettings(PatchingMode.Create, skyPatcher: true).GetEffectiveWigMode(ModWithWig())
            .Should().Be(WigHandlingMode.ForwardToSkin);
        NewSettings(PatchingMode.CreateAndPatch, skyPatcher: true).GetEffectiveWigMode(ModWithWig())
            .Should().Be(WigHandlingMode.ForwardToSkin);
    }


    [Fact]
    public void RenderModeMatchesPatchModeWhenNoOverride()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, globalDefault: WigHandlingMode.ForwardToOutfit);
        settings.GetEffectiveRenderWigMode(ModWithWig())
            .Should().Be(settings.GetEffectiveWigMode(ModWithWig()));
    }

    [Fact]
    public void ModSettingDetectionFlagsReflectTheirOwnSets()
    {
        new ModSetting().HasWigArmors.Should().BeFalse();
        new ModSetting().HasAntlers.Should().BeFalse();

        new ModSetting { DetectedWigArmors = { WigKey } }.HasWigArmors.Should().BeTrue();
        new ModSetting { DetectedWigArmors = { WigKey } }.HasAntlers.Should().BeFalse();

        // Antlers count from any of the three sources.
        new ModSetting { DetectedAntlerArmors = { AntlerKey } }.HasAntlers.Should().BeTrue();
        new ModSetting { DetectedAntlerArmatures = { AntlerKey } }.HasAntlers.Should().BeTrue();
        new ModSetting { DetectedAntlerHeadParts = { AntlerKey } }.HasAntlers.Should().BeTrue();
        new ModSetting { DetectedAntlerArmors = { AntlerKey } }.HasWigArmors.Should().BeFalse();
    }

    // ── Antler mode resolution (mirrors the wig matrix; independent gating) ──

    [Fact]
    public void AntlerNoDetectionsIsAlwaysNone()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.GetEffectiveAntlerMode(new ModSetting { DisplayName = "Plain" })
            .Should().Be(AntlerHandlingMode.None);
        settings.GetEffectiveAntlerMode(null).Should().Be(AntlerHandlingMode.None);
        // A wig-only mod resolves to no antler handling, and vice versa.
        settings.GetEffectiveAntlerMode(ModWithWig()).Should().Be(AntlerHandlingMode.None);
        settings.GetEffectiveWigMode(ModWithAntler()).Should().Be(WigHandlingMode.None);
    }




    [Fact]
    public void AntlerDefaultsToForwardToSkinPreservingPreSplitBehavior()
    {
        NewSettings(PatchingMode.CreateAndPatch).GetEffectiveAntlerMode(ModWithAntler())
            .Should().Be(AntlerHandlingMode.ForwardToSkin);
    }


    [Fact]
    public void WigOrAntlerHandlingActiveTrueWhenEitherClassActs()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.WigOrAntlerHandlingActive(ModWithWig()).Should().BeTrue();
        settings.WigOrAntlerHandlingActive(ModWithAntler()).Should().BeTrue();
        settings.WigOrAntlerHandlingActive(new ModSetting { DisplayName = "Plain" }).Should().BeFalse();

        // A mod with an antler set to None (and no wig) is inert.
        settings.WigOrAntlerHandlingActive(ModWithAntler(AntlerHandlingMode.None)).Should().BeFalse();

        // Plain Create record mode: inert even with detections.
        NewSettings(PatchingMode.Create).WigOrAntlerHandlingActive(ModWithAntler()).Should().BeFalse();
    }

    // ── Manually-designated antler head parts (the "Set Antler Head Parts" selector) ──

    private static readonly FormKey NpcA = MutagenFixtures.Fk("000D62:018Auri.esp");
    private static readonly FormKey NpcB = MutagenFixtures.Fk("000E71:018Auri.esp");

    [Fact]
    public void ManualDesignationActivatesHandlingAndResolvesModeForAScanUndetectedMod()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        var mod = new ModSetting { DisplayName = "FoxGlove" }; // no keyword detection at all

        settings.ModHasAntlers(mod).Should().BeFalse();
        settings.GetEffectiveAntlerMode(mod).Should().Be(AntlerHandlingMode.None);

        // The user designates head part "Antler01" on NpcA in FoxGlove.
        settings.AddManualAntlerHeadPart("Antler01", "FoxGlove", NpcA);

        settings.ModHasAntlers(mod).Should().BeTrue("a designation made in the mod counts as having antlers");
        settings.GetEffectiveAntlerMode(mod).Should().Be(AntlerHandlingMode.ForwardToSkin,
            "manual-only mod resolves to the global default until a per-mod mode is set");

        // IsAntlerHeadPart matches the designated EditorID (eligibility; removal still needs Remove).
        settings.IsAntlerHeadPart(mod, MutagenFixtures.Fk("000111:M.esp"), "Antler01", NpcA).Should().BeTrue();
        settings.IsAntlerHeadPart(mod, MutagenFixtures.Fk("000111:M.esp"), "NotAnAntler", NpcA).Should().BeFalse();

        mod.ModAntlerHandlingMode = AntlerHandlingMode.Remove;
        settings.GetEffectiveAntlerMode(mod).Should().Be(AntlerHandlingMode.Remove);
    }

    [Fact]
    public void IsAntlerHeadPartUnionsDetectedAndManual()
    {
        FormKey detected = MutagenFixtures.Fk("000111:M.esp");
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        var mod = new ModSetting { DisplayName = "M", DetectedAntlerHeadParts = { detected } };
        settings.AddManualAntlerHeadPart("ManualAntler", "M", NpcA);

        settings.IsAntlerHeadPart(mod, detected, "AnyEid", NpcA).Should().BeTrue("keyword-detected by FormKey");
        settings.IsAntlerHeadPart(mod, MutagenFixtures.Fk("000999:M.esp"), "ManualAntler", NpcA)
            .Should().BeTrue("manually designated by EditorID");
    }

    [Fact]
    public void BlockScopeAllNpcsBlocksTheEditorIdEverywhere()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.ManualAntlerBlockScope = AntlerBlockScope.AllNpcs;
        settings.AddManualAntlerHeadPart("Antler01", "FoxGlove", NpcA);

        settings.IsManualAntlerHeadPart("Antler01", "FoxGlove", NpcA).Should().BeTrue();
        settings.IsManualAntlerHeadPart("Antler01", "OtherMod", NpcB).Should().BeTrue("All NPCs = any mod, any NPC");
        settings.IsManualAntlerHeadPart("antler01", "OtherMod", NpcB).Should().BeTrue("EditorID match is case-insensitive");
    }

    [Fact]
    public void BlockScopeSameModBlocksOnlyWithinTheDesignatingMod()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.ManualAntlerBlockScope = AntlerBlockScope.SameMod;
        settings.AddManualAntlerHeadPart("Antler01", "FoxGlove", NpcA);

        settings.IsManualAntlerHeadPart("Antler01", "FoxGlove", NpcB).Should().BeTrue("same mod, any NPC");
        settings.IsManualAntlerHeadPart("Antler01", "OtherMod", NpcA).Should().BeFalse("different mod");
    }

    [Fact]
    public void BlockScopeSpecificNpcBlocksOnlyOnTheDesignatedNpc()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.ManualAntlerBlockScope = AntlerBlockScope.SpecificNpc;
        settings.AddManualAntlerHeadPart("Antler01", "FoxGlove", NpcA);

        settings.IsManualAntlerHeadPart("Antler01", "OtherMod", NpcA).Should().BeTrue("same NPC, regardless of source mod");
        settings.IsManualAntlerHeadPart("Antler01", "FoxGlove", NpcB).Should().BeFalse("different NPC");
    }

    [Fact]
    public void RemoveManualAntlerHeadPartDropsOnlyThatSource()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.ManualAntlerBlockScope = AntlerBlockScope.SpecificNpc;
        settings.AddManualAntlerHeadPart("Antler01", "FoxGlove", NpcA);
        settings.AddManualAntlerHeadPart("Antler01", "FoxGlove", NpcB);

        settings.RemoveManualAntlerHeadPart("Antler01", "FoxGlove", NpcA);

        settings.IsManualAntlerHeadPart("Antler01", "FoxGlove", NpcA).Should().BeFalse("its source was removed");
        settings.IsManualAntlerHeadPart("Antler01", "FoxGlove", NpcB).Should().BeTrue("the other NPC's source survives");

        settings.RemoveManualAntlerHeadPart("Antler01", "FoxGlove", NpcB);
        settings.ManualAntlerHeadParts.Should().BeEmpty("the entry is dropped when its last source is gone");
    }

    // ── Skin-carried (WNAM) wig armatures: gating + IsWigArmature matrix ──

    private static readonly FormKey ArmaKey = MutagenFixtures.Fk("000B10:HPNO.esp");

    private static ModSetting ModWithWigArmature() => new()
    {
        DisplayName = "HPNO",
        DetectedWigArmatures = { ArmaKey },
    };

    [Fact]
    public void WnamOnlyModActivatesWigHandling()
    {
        // The coarse gate must fold DetectedWigArmatures — a mod with only
        // skin-carried wigs (no outfit wig ARMOs) still gets a wig mode.
        Settings settings = NewSettings(PatchingMode.CreateAndPatch,
            globalDefault: WigHandlingMode.ConvertToHeadParts);

        settings.GetEffectiveWigMode(ModWithWigArmature())
            .Should().Be(WigHandlingMode.ConvertToHeadParts);
        settings.GetEffectiveRenderWigMode(ModWithWigArmature())
            .Should().Be(WigHandlingMode.ConvertToHeadParts);
    }

    [Fact]
    public void ManualPositiveDesignationOnlyActivatesWigHandling()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        var mod = new ModSetting { DisplayName = "HPNO" }; // no scan detections

        settings.ModHasWigs(mod).Should().BeFalse();
        settings.GetEffectiveWigMode(mod).Should().Be(WigHandlingMode.None);

        settings.AddManualWigArmature("0Sky205Addon", "HPNO", NpcA, isWig: true);

        settings.ModHasWigs(mod).Should().BeTrue("a positive designation made in the mod counts");
        settings.GetEffectiveWigMode(mod).Should().Be(WigHandlingMode.ForwardToSkin,
            "manual-only mod resolves to the global default until a per-mod mode is set");
    }

    [Fact]
    public void NegativeDesignationDoesNotDeactivateTheCoarseGateButVetoesTheArma()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        ModSetting mod = ModWithWigArmature();

        settings.IsWigArmature(mod, ArmaKey, "0Sky205Addon", NpcA).Should().BeTrue("scan-detected");

        settings.AddManualWigArmature("0Sky205Addon", "HPNO", NpcA, isWig: false);

        settings.IsWigArmature(mod, ArmaKey, "0Sky205Addon", NpcA)
            .Should().BeFalse("the veto suppresses the detection");
        settings.ModHasWigs(mod).Should().BeTrue(
            "the coarse gate stays open (the detection set is unchanged; only eligibility is refined)");
    }

    [Fact]
    public void IsWigArmaturePositivePromotionWinsOverNoDetection()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        var mod = new ModSetting { DisplayName = "HPNO" };

        settings.IsWigArmature(mod, ArmaKey, "0Sky205Addon", NpcA).Should().BeFalse();
        settings.AddManualWigArmature("0Sky205Addon", "HPNO", NpcA, isWig: true);
        settings.IsWigArmature(mod, ArmaKey, "0Sky205Addon", NpcA).Should().BeTrue();
    }

    [Fact]
    public void AddManualWigArmatureSwitchingDirectionRemovesTheOppositeEntry()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);

        settings.AddManualWigArmature("0Sky205Addon", "HPNO", NpcA, isWig: false);
        settings.ManualNonWigArmatures.Should().ContainSingle();

        settings.AddManualWigArmature("0Sky205Addon", "HPNO", NpcA, isWig: true);

        settings.ManualWigArmatures.Should().ContainSingle();
        settings.ManualNonWigArmatures.Should().BeEmpty(
            "a designation is a single checkbox — never both directions at once");
    }

    [Fact]
    public void WigScopeMatrixAppliesToBothDirections()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.AddManualWigArmature("Addon01", "HPNO", NpcA, isWig: true);
        settings.AddManualWigArmature("Veto01", "HPNO", NpcA, isWig: false);

        settings.ManualWigBlockScope = AntlerBlockScope.AllNpcs;
        settings.IsManualWigArmature("Addon01", "OtherMod", NpcB).Should().BeTrue();
        settings.IsManualNonWigArmature("Veto01", "OtherMod", NpcB).Should().BeTrue();
        settings.IsManualWigArmature("addon01", "OtherMod", NpcB).Should().BeTrue("case-insensitive");

        settings.ManualWigBlockScope = AntlerBlockScope.SameMod;
        settings.IsManualWigArmature("Addon01", "HPNO", NpcB).Should().BeTrue("same mod, any NPC");
        settings.IsManualWigArmature("Addon01", "OtherMod", NpcA).Should().BeFalse("different mod");
        settings.IsManualNonWigArmature("Veto01", "OtherMod", NpcA).Should().BeFalse();

        settings.ManualWigBlockScope = AntlerBlockScope.SpecificNpc;
        settings.IsManualWigArmature("Addon01", "OtherMod", NpcA).Should().BeTrue("same NPC, any mod");
        settings.IsManualWigArmature("Addon01", "HPNO", NpcB).Should().BeFalse("different NPC");
    }

    [Fact]
    public void RemoveManualWigArmatureDropsOnlyThatSourceAndDirection()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch);
        settings.ManualWigBlockScope = AntlerBlockScope.SpecificNpc;
        settings.AddManualWigArmature("Addon01", "HPNO", NpcA, isWig: true);
        settings.AddManualWigArmature("Addon01", "HPNO", NpcB, isWig: true);

        settings.RemoveManualWigArmature("Addon01", "HPNO", NpcA, isWig: true);

        settings.IsManualWigArmature("Addon01", "HPNO", NpcA).Should().BeFalse();
        settings.IsManualWigArmature("Addon01", "HPNO", NpcB).Should().BeTrue();

        settings.RemoveManualWigArmature("Addon01", "HPNO", NpcB, isWig: true);
        settings.ManualWigArmatures.Should().BeEmpty("the entry is dropped when its last source is gone");
    }

    // --- Converted-wig hair tint (Settings.GetEffectiveWigHairTintMode) ---
    // Same override-beats-default shape as the handling modes, but deliberately
    // NOT gated on the output mode: it is only ever read by the wig→HeadPart
    // converter, which already runs behind GetEffectiveWigMode.

    [Fact]
    public void WigHairTintDefaultsToAuto()
    {
        new Settings().DefaultWigHairTintMode.Should().Be(WigHairTintMode.Auto);
        new Settings().GetEffectiveWigHairTintMode(ModWithWig()).Should().Be(WigHairTintMode.Auto);
    }

    [Fact]
    public void WigHairTintUsesGlobalDefaultWhenPerModIsNull()
    {
        var settings = new Settings { DefaultWigHairTintMode = WigHairTintMode.Always };

        settings.GetEffectiveWigHairTintMode(ModWithWig()).Should().Be(WigHairTintMode.Always);
    }

    [Fact]
    public void WigHairTintPerModOverrideBeatsGlobalDefault()
    {
        var settings = new Settings { DefaultWigHairTintMode = WigHairTintMode.Always };
        ModSetting mod = ModWithWig();
        mod.ModWigHairTintMode = WigHairTintMode.Never;

        settings.GetEffectiveWigHairTintMode(mod).Should().Be(WigHairTintMode.Never);
    }

    [Fact]
    public void WigHairTintFallsBackToTheGlobalDefaultWithoutAMod()
    {
        // A mod with no wigs (or none at all) can't carry a meaningful override,
        // so the global default answers — never None, since there is no
        // "inactive" state for a color choice.
        var settings = new Settings { DefaultWigHairTintMode = WigHairTintMode.Never };

        settings.GetEffectiveWigHairTintMode(null).Should().Be(WigHairTintMode.Never);
        settings.GetEffectiveWigHairTintMode(new ModSetting { DisplayName = "Plain" })
            .Should().Be(WigHairTintMode.Never);
    }

    [Fact]
    public void ModSettingHasWigSourcesReflectsEitherWigSet()
    {
        new ModSetting().HasWigSources.Should().BeFalse();
        new ModSetting { DetectedWigArmors = { WigKey } }.HasWigSources.Should().BeTrue();
        new ModSetting { DetectedWigArmatures = { ArmaKey } }.HasWigSources.Should().BeTrue();
        new ModSetting { DetectedWigArmatures = { ArmaKey } }.HasWigArmors
            .Should().BeFalse("HasWigArmors stays outfit-ARMO-only for its existing consumers");
    }

    // ── Per-NPC refinement: ForwardToOutfit → ConvertToHeadParts on an inert outfit field ──
    //
    // Whole vanilla NPC classes (generic Enc*/Treas*/Lvl* actors) take their whole inventory,
    // outfit included, from an Inventory template, so a forwarded outfit could never reach them.
    // The patcher converts the wig to head parts for those instead. The output validator read the
    // MOD-level mode and therefore did not know, and reported all 1,621 such conversions on the
    // measuring run as "HeadParts: extra [NPC2Wig_...]" appearance mismatches.

    private static Npc TemplatedNpc(SkyrimMod mod, NpcConfiguration.TemplateFlag flags)
    {
        Npc template = MutagenFixtures.NewNpc(mod, "Template");
        Npc npc = MutagenFixtures.NewNpc(mod, "Generic");
        npc.Configuration.TemplateFlags = flags;
        npc.Template.SetTo(template.FormKey);
        return npc;
    }

    [Fact]
    public void ForwardToOutfitInventoryTemplatedNpcResolvesToConvertToHeadParts()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc npc = TemplatedNpc(mod, NpcConfiguration.TemplateFlag.Inventory);
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, globalDefault: WigHandlingMode.ForwardToOutfit);

        settings.GetEffectiveWigModeForNpc(ModWithWig(), npc)
            .Should().Be(WigHandlingMode.ConvertToHeadParts,
                "a wig written into an outfit field the engine never reads would silently do nothing");
    }

    [Fact]
    public void ForwardToOutfitUntemplatedNpcStaysForwardToOutfit()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, "Named");
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, globalDefault: WigHandlingMode.ForwardToOutfit);

        settings.GetEffectiveWigModeForNpc(ModWithWig(), npc).Should().Be(WigHandlingMode.ForwardToOutfit);
    }

    [Fact]
    public void InventoryFlagWithoutATemplateIsNotInert()
    {
        // The flag alone changes nothing — the engine needs somewhere to take the inventory FROM.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, "Orphan");
        npc.Configuration.TemplateFlags = NpcConfiguration.TemplateFlag.Inventory;
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, globalDefault: WigHandlingMode.ForwardToOutfit);

        settings.OutfitFieldIsInert(npc).Should().BeFalse();
        settings.GetEffectiveWigModeForNpc(ModWithWig(), npc).Should().Be(WigHandlingMode.ForwardToOutfit);
    }

    [Fact]
    public void OtherTemplateFlagsDoNotMakeTheOutfitInert()
    {
        // Traits is the flag this app usually reasons about; it says nothing about inventory.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc npc = TemplatedNpc(mod, NpcConfiguration.TemplateFlag.Traits | NpcConfiguration.TemplateFlag.Stats);
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, globalDefault: WigHandlingMode.ForwardToOutfit);

        settings.OutfitFieldIsInert(npc).Should().BeFalse();
    }

    [Fact]
    public void SkyPatcherModeIsNeverInert()
    {
        // There the outfit is applied at runtime by directive, which bypasses record-level
        // template resolution entirely — so there is nothing to route around.
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc npc = TemplatedNpc(mod, NpcConfiguration.TemplateFlag.Inventory);
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, skyPatcher: true,
            globalDefault: WigHandlingMode.ForwardToOutfit);

        settings.OutfitFieldIsInert(npc).Should().BeFalse();
        settings.GetEffectiveWigModeForNpc(ModWithWig(), npc).Should().Be(WigHandlingMode.ForwardToOutfit);
    }

    [Theory]
    [InlineData(WigHandlingMode.ForwardToSkin)]
    [InlineData(WigHandlingMode.ConvertToHeadParts)]
    [InlineData(WigHandlingMode.None)]
    public void OtherModesAreUnaffectedByAnInertOutfit(WigHandlingMode mode)
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Test.esp");
        Npc npc = TemplatedNpc(mod, NpcConfiguration.TemplateFlag.Inventory);
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, globalDefault: mode);

        settings.GetEffectiveWigModeForNpc(ModWithWig(), npc)
            .Should().Be(settings.GetEffectiveWigMode(ModWithWig()),
                "the downgrade exists only to rescue ForwardToOutfit from a dead field");
    }

    [Fact]
    public void NullRecordFallsBackToTheModLevelMode()
    {
        Settings settings = NewSettings(PatchingMode.CreateAndPatch, globalDefault: WigHandlingMode.ForwardToOutfit);

        settings.OutfitFieldIsInert(null).Should().BeFalse();
        settings.GetEffectiveWigModeForNpc(ModWithWig(), null).Should().Be(WigHandlingMode.ForwardToOutfit);
    }
}
