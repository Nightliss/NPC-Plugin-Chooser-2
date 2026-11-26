using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Records;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services;
using NPC2.Gui.Tests.TestSupport;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// The diagnostics that turn Mutagen's opaque "A referenced mod was not present on the load
/// order being sorted against" save failure into something actionable. Mutagen's
/// <c>EnumerateFormLinks</c> flattens a record to bare FormKeys with no field names, so the
/// patcher names the offending fields two ways:
///
/// <list type="bullet">
/// <item><c>EnumerateNamedAppearanceLinks</c> — the exact set of links the appearance copy
/// writes, used at copy time so the failing NPC is reported while it is being patched.</item>
/// <item><see cref="RecordFieldPathMapper.MapFieldNames"/> — a reflection walk over an arbitrary
/// output record, used at save time to say WHICH field on the offending record dangles. Shared
/// with the pre-run screening dialog, which needs it for the same reason; see
/// <see cref="RecordFieldPathMapperTests"/> for the walk's own coverage.</item>
/// </list>
///
/// Both are failure-path-only and must never throw; the walk degrades to "(field unknown)".
/// </summary>
public class PatcherDanglingMasterDiagnosticsTests
{
    private static IReadOnlyList<(string Field, FormKey Key)> NamedAppearanceLinks(INpcGetter npc, bool includeOutfit)
        => Reflect.InvokeStatic<IEnumerable<(string Field, FormKey Key)>>(
            typeof(Patcher), "EnumerateNamedAppearanceLinks", npc, includeOutfit)!.ToList();

    private static Dictionary<FormKey, List<string>> FieldNames(IMajorRecordGetter record, params FormKey[] wanted)
        => RecordFieldPathMapper.MapFieldNames(record, new HashSet<FormKey>(wanted));

    [Fact]
    public void NamedAppearanceLinks_LabelEveryCopiedField_AndIndexHeadParts()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Named.esp");
        Race race = MutagenFixtures.NewRace(mod, "TestRace");
        Armor armor = mod.Armors.AddNew();
        HeadPart headPart0 = mod.HeadParts.AddNew();
        HeadPart headPart1 = mod.HeadParts.AddNew();
        ColorRecord hairColor = mod.Colors.AddNew();
        TextureSet headTexture = mod.TextureSets.AddNew();
        Outfit outfit = mod.Outfits.AddNew();

        Npc npc = MutagenFixtures.NewNpc(mod, "TestNpc", race: race);
        npc.WornArmor.SetTo(armor);
        npc.HeadParts.Add(headPart0.ToLink());
        npc.HeadParts.Add(headPart1.ToLink());
        npc.HairColor.SetTo(hairColor);
        npc.HeadTexture.SetTo(headTexture);
        npc.DefaultOutfit.SetTo(outfit);

        IReadOnlyList<(string Field, FormKey Key)> withOutfit = NamedAppearanceLinks(npc, includeOutfit: true);

        withOutfit.Should().Contain(("Race", race.FormKey));
        withOutfit.Should().Contain(("WornArmor(skin)", armor.FormKey));
        withOutfit.Should().Contain(("HeadTexture", headTexture.FormKey));
        withOutfit.Should().Contain(("HairColor", hairColor.FormKey));
        withOutfit.Should().Contain(("DefaultOutfit", outfit.FormKey));

        // Head parts are indexed so a specific offending entry can be pointed at.
        withOutfit.Should().Contain(("HeadParts[0]", headPart0.FormKey));
        withOutfit.Should().Contain(("HeadParts[1]", headPart1.FormKey));

        // Same gating as GetAppearanceFormLinks: the outfit is excluded when not copied.
        NamedAppearanceLinks(npc, includeOutfit: false)
            .Select(l => l.Key).Should().NotContain(outfit.FormKey);
    }

    [Fact]
    public void NamedAppearanceLinks_SkipUnsetFields()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Sparse.esp");
        Race race = MutagenFixtures.NewRace(mod, "TestRace");
        Npc npc = MutagenFixtures.NewNpc(mod, "Sparse", race: race);

        IReadOnlyList<(string Field, FormKey Key)> links = NamedAppearanceLinks(npc, includeOutfit: true);

        links.Should().ContainSingle().Which.Should().Be(("Race", race.FormKey));
        links.Select(l => l.Key).Should().NotContain(FormKey.Null);
    }

    [Fact]
    public void NamedAppearanceLinks_IncludeTheTemplate()
    {
        // TPLT is written too — by SyncTemplateInheritance in record mode and by the surrogate's
        // DeepCopyIn in SkyPatcher mode — and it fails the save exactly like a head part does.
        // Omitting it let 98 surrogates carrying a TPLT into a plugin outside the load order reach
        // the save with no per-NPC warning at all.
        SkyrimMod mod = MutagenFixtures.NewMod("Templated.esp");
        Race race = MutagenFixtures.NewRace(mod, "TestRace");
        Npc template = MutagenFixtures.NewNpc(mod, "TheTemplate");
        Npc npc = MutagenFixtures.NewNpc(mod, "Inheritor", race: race, template: template);

        NamedAppearanceLinks(npc, includeOutfit: false)
            .Should().Contain(("Template", template.FormKey));
    }

    [Fact]
    public void NamedAppearanceLinks_SkipAnUnsetTemplate()
    {
        // The overwhelmingly common case: no TPLT at all, and no bogus FormKey.Null entry.
        SkyrimMod mod = MutagenFixtures.NewMod("Untemplated.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, "Plain", race: MutagenFixtures.NewRace(mod, "R"));

        NamedAppearanceLinks(npc, includeOutfit: true)
            .Select(l => l.Field).Should().NotContain("Template");
    }

    [Fact]
    public void FieldNames_NameTheNpcFieldHoldingADanglingLink()
    {
        // The real-world shape: an NPC patched from an appearance mod whose Race and head
        // parts live in a plugin that is not in the load order.
        ModKey missing = MutagenFixtures.Mk("Project ja-Kha'jay- Khajiit Diversity.esp");
        var danglingRace = FormKey.Factory($"0008C4:{missing.FileName}");
        var danglingHeadPart = FormKey.Factory($"0008A0:{missing.FileName}");

        SkyrimMod mod = MutagenFixtures.NewMod("Output.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, "DA05Hunter11_04Melee_Ahjisi");
        npc.Race.SetTo(danglingRace);
        npc.HeadParts.Add(new FormLink<IHeadPartGetter>(danglingHeadPart));

        Dictionary<FormKey, List<string>> names = FieldNames(npc, danglingRace, danglingHeadPart);

        names.Should().ContainKey(danglingRace);
        names[danglingRace].Should().Contain("Race");

        names.Should().ContainKey(danglingHeadPart);
        names[danglingHeadPart].Should().Contain("HeadParts[0]");
    }

    [Fact]
    public void FieldNames_NameNestedFieldsOnNonNpcRecords()
    {
        // Non-NPC records dangle too (an armor merged in as an appearance dependency whose
        // armature points at a missing plugin). The link sits one level down, inside a list.
        ModKey missing = MutagenFixtures.Mk("MissingDependency.esp");
        var danglingArmature = FormKey.Factory($"000801:{missing.FileName}");

        SkyrimMod mod = MutagenFixtures.NewMod("Output2.esp");
        Armor armor = mod.Armors.AddNew();
        armor.EditorID = "SomeMergedArmor";
        armor.Armature.Add(new FormLink<IArmorAddonGetter>(danglingArmature));

        Dictionary<FormKey, List<string>> names = FieldNames(armor, danglingArmature);

        names.Should().ContainKey(danglingArmature);
        names[danglingArmature].Should().Contain(n => n.StartsWith("Armature", StringComparison.Ordinal));
    }

    [Fact]
    public void FieldNames_IgnoreLinksThatWereNotAskedAbout()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Output3.esp");
        Race race = MutagenFixtures.NewRace(mod, "PresentRace");
        Npc npc = MutagenFixtures.NewNpc(mod, "Fine", race: race);

        // Nothing dangles, so nothing is named — the caller prints no reference lines.
        FieldNames(npc).Should().BeEmpty();
        FieldNames(npc, FormKey.Factory("000ABC:Unrelated.esp")).Should().BeEmpty();
    }

    [Fact]
    public void FieldNames_ReturnEmptyRatherThanThrowOnAnEmptyRecord()
    {
        // Guard the contract that matters most: this runs inside the catch block of a save
        // failure, so it must degrade to "(field unknown)" instead of masking the real error.
        SkyrimMod mod = MutagenFixtures.NewMod("Output4.esp");
        Npc npc = mod.Npcs.AddNew();

        Action act = () => FieldNames(npc, FormKey.Factory("000123:Missing.esp"));

        act.Should().NotThrow();
    }
}
