using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Pure static Mutagen-record helpers on <see cref="Auxilliary"/> exercised against small
/// in-memory Skyrim records (no env, no game install, no clock/network). Covers gender/flag
/// predicates, templated-NPC validity, the NPC grouping key (sort + build), the log-string /
/// name fallbacks, and the appearance-record-type set.
/// </summary>
public class AuxilliaryRecordTests
{
    // ---- IsFemale / GetGender ---------------------------------------------------------------

    [Fact]
    public void IsFemaleFemaleFlagSetIsTrue()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Gender.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, female: true);
        Auxilliary.IsFemale(npc).Should().BeTrue();
    }

    [Fact]
    public void IsFemaleFemaleFlagUnsetIsFalse()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Gender.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, female: false);
        Auxilliary.IsFemale(npc).Should().BeFalse();
    }

    [Fact]
    public void IsFemaleOnlyChecksFemaleFlagNotOtherConfigFlags()
    {
        // Setting an unrelated configuration flag must not flip IsFemale.
        SkyrimMod mod = MutagenFixtures.NewMod("Gender.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, female: false);
        npc.Configuration.Flags |= NpcConfiguration.Flag.Essential;
        Auxilliary.IsFemale(npc).Should().BeFalse();

        npc.Configuration.Flags |= NpcConfiguration.Flag.Female;
        Auxilliary.IsFemale(npc).Should().BeTrue();
    }

    [Theory]
    [InlineData(true, Gender.Female)]
    [InlineData(false, Gender.Male)]
    public void GetGenderMapsFemaleFlagToGender(bool female, Gender expected)
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Gender.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, female: female);
        Auxilliary.GetGender(npc).Should().Be(expected);
    }

    // ---- HasTraitsFlag ----------------------------------------------------------------------

    [Fact]
    public void HasTraitsFlagTraitsTemplateFlagSetIsTrue()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Traits.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, traitsTemplate: true);
        Auxilliary.HasTraitsFlag(npc).Should().BeTrue();
    }

    [Fact]
    public void HasTraitsFlagNoTemplateFlagsIsFalse()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Traits.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, traitsTemplate: false);
        Auxilliary.HasTraitsFlag(npc).Should().BeFalse();
    }

    [Fact]
    public void HasTraitsFlagDifferentTemplateFlagOnlyIsFalse()
    {
        // A template flag other than Traits must not count as "has traits".
        SkyrimMod mod = MutagenFixtures.NewMod("Traits.esp");
        Npc npc = MutagenFixtures.NewNpc(mod);
        npc.Configuration.TemplateFlags |= NpcConfiguration.TemplateFlag.Stats;
        Auxilliary.HasTraitsFlag(npc).Should().BeFalse();
    }

    // ---- IsValidTemplatedNpc (all flag/template combos) -------------------------------------

    [Fact]
    public void IsValidTemplatedNpcNullNpcIsFalse()
    {
        Auxilliary.IsValidTemplatedNpc(null).Should().BeFalse();
    }

    [Fact]
    public void IsValidTemplatedNpcTraitsFlagAndTemplateSetIsTrue()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Tmpl.esp");
        Npc templateTarget = MutagenFixtures.NewNpc(mod, editorId: "TemplateTarget");
        Npc npc = MutagenFixtures.NewNpc(mod, traitsTemplate: true, template: templateTarget);
        Auxilliary.IsValidTemplatedNpc(npc).Should().BeTrue();
    }

    [Fact]
    public void IsValidTemplatedNpcTraitsFlagButNullTemplateIsFalse()
    {
        // Traits flag present but the template link is null -> not a valid templated NPC.
        SkyrimMod mod = MutagenFixtures.NewMod("Tmpl.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, traitsTemplate: true);
        npc.Template.IsNull.Should().BeTrue("no template was assigned");
        Auxilliary.IsValidTemplatedNpc(npc).Should().BeFalse();
    }

    [Fact]
    public void IsValidTemplatedNpcTemplateSetButNoTraitsFlagIsFalse()
    {
        // Template link present but Traits flag missing -> the template doesn't drive appearance.
        SkyrimMod mod = MutagenFixtures.NewMod("Tmpl.esp");
        Npc templateTarget = MutagenFixtures.NewNpc(mod, editorId: "TemplateTarget");
        Npc npc = MutagenFixtures.NewNpc(mod, traitsTemplate: false, template: templateTarget);
        Auxilliary.IsValidTemplatedNpc(npc).Should().BeFalse();
    }

    [Fact]
    public void IsValidTemplatedNpcNoFlagsNoTemplateIsFalse()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Tmpl.esp");
        Npc npc = MutagenFixtures.NewNpc(mod);
        Auxilliary.IsValidTemplatedNpc(npc).Should().BeFalse();
    }

    // ---- BuildNpcGroupingKey ----------------------------------------------------------------

    [Fact]
    public void BuildNpcGroupingKeyBareNpcAllLinkFieldsEmpty()
    {
        // No race/worn-armor/hair-color/head-parts set -> every string field is empty,
        // IsFemale reflects the (unset) flag.
        SkyrimMod mod = MutagenFixtures.NewMod("Key.esp");
        Npc npc = MutagenFixtures.NewNpc(mod);

        Auxilliary.NpcGroupingKey key = Auxilliary.BuildNpcGroupingKey(npc);

        key.IsFemale.Should().BeFalse();
        key.Race.Should().BeEmpty();
        key.WornArmor.Should().BeEmpty();
        key.HeadPartsHash.Should().BeEmpty();
        key.HairColor.Should().BeEmpty();
    }

    [Fact]
    public void BuildNpcGroupingKeyPopulatedFieldsUsesFormKeyStrings()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Key.esp");
        Race race = MutagenFixtures.NewRace(mod, "TestRace");
        Npc npc = MutagenFixtures.NewNpc(mod, female: true, race: race);

        Auxilliary.NpcGroupingKey key = Auxilliary.BuildNpcGroupingKey(npc);

        key.IsFemale.Should().BeTrue();
        key.Race.Should().Be(race.FormKey.ToString());
        // Unset links remain empty even when the race is populated.
        key.WornArmor.Should().BeEmpty();
        key.HairColor.Should().BeEmpty();
        key.HeadPartsHash.Should().BeEmpty();
    }

    [Fact]
    public void BuildNpcGroupingKeyHeadPartsHashIsOrderIndependent()
    {
        // The same set of head parts in different orders must yield the same hash.
        SkyrimMod mod = MutagenFixtures.NewMod("Key.esp");
        HeadPart hp1 = mod.HeadParts.AddNew();
        HeadPart hp2 = mod.HeadParts.AddNew();
        HeadPart hp3 = mod.HeadParts.AddNew();

        Npc npcA = MutagenFixtures.NewNpc(mod, editorId: "A");
        npcA.HeadParts.Add(hp1.ToLink());
        npcA.HeadParts.Add(hp2.ToLink());
        npcA.HeadParts.Add(hp3.ToLink());

        Npc npcB = MutagenFixtures.NewNpc(mod, editorId: "B");
        npcB.HeadParts.Add(hp3.ToLink());
        npcB.HeadParts.Add(hp1.ToLink());
        npcB.HeadParts.Add(hp2.ToLink());

        Auxilliary.NpcGroupingKey keyA = Auxilliary.BuildNpcGroupingKey(npcA);
        Auxilliary.NpcGroupingKey keyB = Auxilliary.BuildNpcGroupingKey(npcB);

        keyA.HeadPartsHash.Should().NotBeEmpty();
        keyA.HeadPartsHash.Should().Be(keyB.HeadPartsHash, "head-part order must not change the hash");
    }

    [Fact]
    public void BuildNpcGroupingKeyDifferentHeadPartSetsProduceDifferentHashes()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Key.esp");
        HeadPart hp1 = mod.HeadParts.AddNew();
        HeadPart hp2 = mod.HeadParts.AddNew();

        Npc npcA = MutagenFixtures.NewNpc(mod, editorId: "A");
        npcA.HeadParts.Add(hp1.ToLink());

        Npc npcB = MutagenFixtures.NewNpc(mod, editorId: "B");
        npcB.HeadParts.Add(hp1.ToLink());
        npcB.HeadParts.Add(hp2.ToLink());

        Auxilliary.NpcGroupingKey keyA = Auxilliary.BuildNpcGroupingKey(npcA);
        Auxilliary.NpcGroupingKey keyB = Auxilliary.BuildNpcGroupingKey(npcB);

        keyA.HeadPartsHash.Should().NotBe(keyB.HeadPartsHash);
    }

    [Fact]
    public void BuildNpcGroupingKeyNullHeadPartLinksAreSkipped()
    {
        // A null head-part link contributes nothing; the resulting hash matches the
        // single real part as if the null entry were absent.
        SkyrimMod mod = MutagenFixtures.NewMod("Key.esp");
        HeadPart hp1 = mod.HeadParts.AddNew();

        Npc withNull = MutagenFixtures.NewNpc(mod, editorId: "WithNull");
        withNull.HeadParts.Add(hp1.ToLink());
        withNull.HeadParts.Add(new FormLink<IHeadPartGetter>(FormKey.Null));

        Npc withoutNull = MutagenFixtures.NewNpc(mod, editorId: "WithoutNull");
        withoutNull.HeadParts.Add(hp1.ToLink());

        Auxilliary.BuildNpcGroupingKey(withNull).HeadPartsHash
            .Should().Be(Auxilliary.BuildNpcGroupingKey(withoutNull).HeadPartsHash);
    }

    [Fact]
    public void BuildNpcGroupingKeyOnlyNullHeadPartLinksHashIsEmpty()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Key.esp");
        Npc npc = MutagenFixtures.NewNpc(mod);
        npc.HeadParts.Add(new FormLink<IHeadPartGetter>(FormKey.Null));

        Auxilliary.BuildNpcGroupingKey(npc).HeadPartsHash.Should().BeEmpty();
    }

    // ---- NpcGroupingKey.CompareTo -----------------------------------------------------------

    private static Auxilliary.NpcGroupingKey Key(
        bool female = false, string race = "", string wornArmor = "",
        string headParts = "", string hairColor = "") =>
        new(female, race, wornArmor, headParts, hairColor);

    [Fact]
    public void NpcGroupingKeyCompareToEqualKeysReturnZero()
    {
        Auxilliary.NpcGroupingKey a = Key(true, "r", "w", "h", "c");
        Auxilliary.NpcGroupingKey b = Key(true, "r", "w", "h", "c");
        a.CompareTo(b).Should().Be(0);
    }

    [Fact]
    public void NpcGroupingKeyCompareToIsFemaleIsPrimaryField()
    {
        // false (Male) sorts before true (Female): bool.CompareTo(false, true) < 0.
        Auxilliary.NpcGroupingKey male = Key(female: false, race: "zzz");
        Auxilliary.NpcGroupingKey female = Key(female: true, race: "aaa");
        male.CompareTo(female).Should().BeLessThan(0, "the IsFemale field dominates all later fields");
        female.CompareTo(male).Should().BeGreaterThan(0);
    }

    [Fact]
    public void NpcGroupingKeyCompareToFallsThroughFieldsInOrder()
    {
        // Equal IsFemale + Race; differ on WornArmor -> WornArmor decides.
        Auxilliary.NpcGroupingKey a = Key(false, "race", "armorA", "zzz", "zzz");
        Auxilliary.NpcGroupingKey b = Key(false, "race", "armorB", "aaa", "aaa");
        a.CompareTo(b).Should().BeLessThan(0);
    }

    [Fact]
    public void NpcGroupingKeyCompareToHeadPartsHashTieBrokenByHairColor()
    {
        Auxilliary.NpcGroupingKey a = Key(false, "race", "armor", "head", "colorA");
        Auxilliary.NpcGroupingKey b = Key(false, "race", "armor", "head", "colorB");
        a.CompareTo(b).Should().BeLessThan(0);
    }

    [Fact]
    public void NpcGroupingKeyCompareToUsesOrdinalComparison()
    {
        // Ordinal: uppercase 'B' (0x42) sorts before lowercase 'a' (0x61).
        Auxilliary.NpcGroupingKey upper = Key(race: "B");
        Auxilliary.NpcGroupingKey lower = Key(race: "a");
        upper.CompareTo(lower).Should().BeLessThan(0);
    }

    [Fact]
    public void NpcGroupingKeySortingClustersByKey()
    {
        Auxilliary.NpcGroupingKey k1 = Key(false, "a");
        Auxilliary.NpcGroupingKey k2 = Key(false, "b");
        Auxilliary.NpcGroupingKey k3 = Key(true, "a");
        var list = new List<Auxilliary.NpcGroupingKey> { k3, k2, k1 };
        list.Sort();
        list.Should().ContainInOrder(k1, k2, k3);
    }

    // ---- GetLogString -----------------------------------------------------------------------

    [Fact]
    public void GetLogStringNamedRecordReturnsNameByDefault()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, editorId: "MyEditorId", name: "Display Name");

        Auxilliary.GetLogString(npc, language: null).Should().Be("Display Name");
    }

    [Fact]
    public void GetLogStringNoNameFallsBackToEditorId()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, editorId: "MyEditorId");

        // No trailing separator: in the short form nothing follows the EditorID.
        Auxilliary.GetLogString(npc, language: null).Should().Be("MyEditorId");
    }

    [Fact]
    public void GetLogStringNoNameNoEditorIdFallsBackToFormKey()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Npc npc = MutagenFixtures.NewNpc(mod);

        Auxilliary.GetLogString(npc, language: null).Should().Be(npc.FormKey.ToString());
    }

    [Fact]
    public void GetLogStringFullStringConcatenatesNameEditorIdAndFormKey()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, editorId: "MyEditorId", name: "Display Name");

        string expected = $"Display Name | MyEditorId | {npc.FormKey}";
        Auxilliary.GetLogString(npc, language: null, fullString: true).Should().Be(expected);
    }

    [Fact]
    public void GetLogStringFullStringNoNameUsesNoNamePlaceholder()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, editorId: "MyEditorId");

        // A Name-less NPC used to render its empty name slot as a leading " | ", which read as
        // a formatting glitch (the Miraak soul-steal specimen); the placeholder says what it is.
        string expected = $"[No Name] | MyEditorId | {npc.FormKey}";
        Auxilliary.GetLogString(npc, language: null, fullString: true).Should().Be(expected);
    }

    [Fact]
    public void GetLogStringFullStringNoNameNoEditorIdUsesBothPlaceholders()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Npc npc = MutagenFixtures.NewNpc(mod);

        string expected = $"[No Name] | [Blank EditorID] | {npc.FormKey}";
        Auxilliary.GetLogString(npc, language: null, fullString: true).Should().Be(expected);
    }

    [Fact]
    public void GetLogStringWhitespaceNameTreatedAsNoName()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, editorId: "MyEditorId", name: "   ");

        // Whitespace is as unreadable as absent: short form falls through to the EditorID,
        // full form gets the placeholder.
        Auxilliary.GetLogString(npc, language: null).Should().Be("MyEditorId");
        Auxilliary.GetLogString(npc, language: null, fullString: true)
            .Should().Be($"[No Name] | MyEditorId | {npc.FormKey}");
    }

    [Fact]
    public void GetLogStringNonNamedRecordUsesEditorIdThenFormKey()
    {
        // A Race is an IMajorRecordGetter but not ITranslatedNamedGetter -> name branch skipped.
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Race race = MutagenFixtures.NewRace(mod, "TestRace");

        Auxilliary.GetLogString(race, language: null).Should().Be("TestRace");
    }

    [Fact]
    public void GetLogStringNonNamedRecordNoEditorIdUsesFormKey()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Log.esp");
        Race race = MutagenFixtures.NewRace(mod);

        Auxilliary.GetLogString(race, language: null).Should().Be(race.FormKey.ToString());
    }

    // ---- TryGetName -------------------------------------------------------------------------

    [Fact]
    public void TryGetNameNameSetReturnsTrueAndName()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Name.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, name: "Lydia");

        bool ok = Auxilliary.TryGetName(npc, language: null, fixGarbled: false, out string? name);

        ok.Should().BeTrue();
        name.Should().Be("Lydia");
    }

    [Fact]
    public void TryGetNameNameNullReturnsFalseAndEmpty()
    {
        SkyrimMod mod = MutagenFixtures.NewMod("Name.esp");
        Npc npc = MutagenFixtures.NewNpc(mod); // no name assigned -> Name getter null

        npc.Name.Should().BeNull("the fixture left the name unset");
        bool ok = Auxilliary.TryGetName(npc, language: null, fixGarbled: false, out string? name);

        ok.Should().BeFalse();
        name.Should().BeEmpty();
    }

    [Fact]
    public void TryGetNamePlainAsciiNameFixGarbledLeavesItUnchanged()
    {
        // FixMojibake must not corrupt well-formed ASCII names.
        SkyrimMod mod = MutagenFixtures.NewMod("Name.esp");
        Npc npc = MutagenFixtures.NewNpc(mod, name: "Brunhilda");

        bool ok = Auxilliary.TryGetName(npc, language: null, fixGarbled: true, out string? name);

        ok.Should().BeTrue();
        name.Should().Be("Brunhilda");
    }

    // ---- AppearanceRecordTypes --------------------------------------------------------------

    [Fact]
    public void AppearanceRecordTypesHasExactlyTheEightAppearanceGetters()
    {
        Auxilliary.AppearanceRecordTypes.Should().HaveCount(8);
        Auxilliary.AppearanceRecordTypes.Should().BeEquivalentTo(new[]
        {
            typeof(INpcGetter),
            typeof(IArmorGetter),
            typeof(IArmorAddonGetter),
            typeof(ITextureSetGetter),
            typeof(IHeadPartGetter),
            typeof(IHairGetter),
            typeof(IColorRecordGetter),
            typeof(IEyesGetter),
        });
    }

    [Fact]
    public void AppearanceRecordTypesContainsNpcGetterAndExcludesWeapon()
    {
        Auxilliary.AppearanceRecordTypes.Should().Contain(typeof(INpcGetter));
        Auxilliary.AppearanceRecordTypes.Should().NotContain(typeof(IWeaponGetter));
    }

    // ---- Gender enum ------------------------------------------------------------------------

    [Fact]
    public void GenderHasFemaleFirstThenMale()
    {
        ((int)Gender.Female).Should().Be(0);
        ((int)Gender.Male).Should().Be(1);
        Enum.GetValues<Gender>().Should().HaveCount(2);
    }
}
