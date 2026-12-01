using System.Globalization;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Newtonsoft.Json;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// The Newtonsoft / TypeConverter JSON adapters in <c>JsonConverters</c>:
/// <list type="bullet">
/// <item><see cref="FormKeyTypeConverter"/> — string ↔ <see cref="FormKey"/> with bracket
/// normalization, case folding and format validation.</item>
/// <item><see cref="ModSettingConverter"/> — read-only migration of legacy
/// <c>MugShotFolderPath</c>/<c>MergeInLabelColor</c>/<c>HandleInjectedRecordsLabelColor</c>
/// fields onto the current <see cref="ModSetting"/> shape.</item>
/// <item><see cref="ColorJsonConverter"/> — <see cref="RgbaColor"/> ↔ "#AARRGGBB" string.</item>
/// </list>
/// All pure / deterministic — no Skyrim install, clock or network needed.
/// </summary>
public class JsonConvertersTests
{
    // ──────────────────────────────────────────────────────────────────────────
    // FormKeyTypeConverter
    // ──────────────────────────────────────────────────────────────────────────

    private static FormKey ConvertFormKey(object value) =>
        (FormKey)new FormKeyTypeConverter().ConvertFrom(null!, CultureInfo.InvariantCulture, value)!;

    [Fact]
    public void FormKeyCanConvertFromStringTrueIntFalse()
    {
        var c = new FormKeyTypeConverter();
        c.CanConvertFrom(null!, typeof(string)).Should().BeTrue();
        c.CanConvertFrom(null!, typeof(int)).Should().BeFalse();
    }

    [Fact]
    public void FormKeyConvertFromBareStringParses()
    {
        FormKey fk = ConvertFormKey("000C00:Skyrim.esm");
        fk.ID.Should().Be(0xC00u);
        fk.ModKey.Should().Be(ModKey.FromFileName("Skyrim.esm"));
    }

    [Fact]
    public void FormKeyConvertFromBracketedStringParses()
    {
        // Already wrapped — must NOT be double-wrapped before matching.
        FormKey fk = ConvertFormKey("[000C00:Skyrim.esm]");
        fk.ID.Should().Be(0xC00u);
        fk.ModKey.Should().Be(ModKey.FromFileName("Skyrim.esm"));
    }

    [Fact]
    public void FormKeyConvertFromLowercaseHexIsUppercasedButEquivalent()
    {
        // The hex part is upper-cased internally; FormKeys parsed from either case are equal.
        FormKey lower = ConvertFormKey("00abcd:Skyrim.esm");
        FormKey upper = ConvertFormKey("00ABCD:Skyrim.esm");
        lower.Should().Be(upper);
        lower.ID.Should().Be(0xABCDu);
    }

    [Fact]
    public void FormKeyConvertFromDottedFilenameKeepsFullName()
    {
        // The ".+" filename group is greedy, so the final ".esp" is the extension and
        // "My.Mod" is the base name — i.e. the plugin is "My.Mod.esp".
        FormKey fk = ConvertFormKey("001234:My.Mod.esp");
        fk.ID.Should().Be(0x1234u);
        fk.ModKey.Should().Be(ModKey.FromFileName("My.Mod.esp"));
        fk.ModKey.FileName.String.Should().Be("My.Mod.esp");
    }

    [Theory]
    [InlineData("000C00:Skyrim.esp", "esp")]
    [InlineData("000C00:Skyrim.esm", "esm")]
    [InlineData("000C00:Skyrim.esl", "esl")]
    [InlineData("000C00:Skyrim.ESM", "esm")]
    public void FormKeyConvertFromAllExtensionsAccepted(string input, string expectedExt)
    {
        FormKey fk = ConvertFormKey(input);
        // Extension is lower-cased when the standardized key is rebuilt.
        fk.ModKey.FileName.String.Should().EndWith("." + expectedExt);
    }

    [Fact]
    public void FormKeyConvertFromFiveHexDigitsThrows()
    {
        // Exactly six hex digits are required before the colon.
        Action act = () => ConvertFormKey("00C00:Skyrim.esm");
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void FormKeyConvertFromSevenHexDigitsThrows()
    {
        Action act = () => ConvertFormKey("0000C00:Skyrim.esm");
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void FormKeyConvertFromBadExtensionThrows()
    {
        Action act = () => ConvertFormKey("000C00:Skyrim.txt");
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void FormKeyConvertFromMissingColonThrows()
    {
        Action act = () => ConvertFormKey("000C00 Skyrim.esm");
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void FormKeyConvertFromNonStringThrows()
    {
        // Falls through to TypeConverter.ConvertFrom which has no int conversion registered.
        Action act = () => ConvertFormKey(1234);
        act.Should().Throw<NotSupportedException>();
    }

    // ──────────────────────────────────────────────────────────────────────────
    // ModSettingConverter
    // ──────────────────────────────────────────────────────────────────────────

    private static ModSetting DeserializeModSetting(string json)
    {
        var settings = new JsonSerializerSettings { Converters = { new ModSettingConverter() } };
        return JsonConvert.DeserializeObject<ModSetting>(json, settings)!;
    }

    [Fact]
    public void ModSettingCanConvertOnlyModSetting()
    {
        var c = new ModSettingConverter();
        c.CanConvert(typeof(ModSetting)).Should().BeTrue();
        c.CanConvert(typeof(Settings)).Should().BeFalse();
        c.CanConvert(typeof(string)).Should().BeFalse();
    }

    [Fact]
    public void ModSettingIsReadOnly()
    {
        new ModSettingConverter().CanWrite.Should().BeFalse();
    }

    [Fact]
    public void ModSettingWriteJsonThrows()
    {
        var c = new ModSettingConverter();
        Action act = () => c.WriteJson(null!, new ModSetting(), JsonSerializer.CreateDefault());
        act.Should().Throw<NotImplementedException>();
    }

    [Fact]
    public void ModSettingReadJsonPopulatesStandardProperties()
    {
        ModSetting ms = DeserializeModSetting("""{ "DisplayName": "MyMod", "MergeInDependencyRecords": false }""");
        ms.DisplayName.Should().Be("MyMod");
        ms.MergeInDependencyRecords.Should().BeFalse();
    }

    [Fact]
    public void ModSettingReadJsonMigratesLegacyMugShotFolderPathToList()
    {
        // Legacy single-string property with no new list present -> seeded into the list.
        ModSetting ms = DeserializeModSetting("""{ "DisplayName": "X", "MugShotFolderPath": "C:\\Mugs\\X" }""");
        ms.MugShotFolderPaths.Should().ContainSingle().Which.Should().Be(@"C:\Mugs\X");
    }

    private static readonly string[] Expectation = new[] { @"C:\New1", @"C:\New2" };

    [Fact]
    public void ModSettingReadJsonLegacyMugShotPathDoesNotOverwriteExistingList()
    {
        // The new list already has entries -> the legacy scalar is ignored.
        ModSetting ms = DeserializeModSetting(
            """{ "MugShotFolderPath": "C:\\Old", "MugShotFolderPaths": ["C:\\New1", "C:\\New2"] }""");
        ms.MugShotFolderPaths.Should().BeEquivalentTo(Expectation);
    }

    [Fact]
    public void ModSettingReadJsonLegacyMugShotPathEmptyLeavesListEmpty()
    {
        ModSetting ms = DeserializeModSetting("""{ "MugShotFolderPath": "" }""");
        ms.MugShotFolderPaths.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public void ModSettingReadJsonNoLegacyFieldsDefaultsUnchanged()
    {
        ModSetting ms = DeserializeModSetting("""{ "DisplayName": "Plain" }""");
        ms.MugShotFolderPaths.Should().BeEmpty();
        ms.HasAlteredMergeLogic.Should().BeFalse();
        ms.HasAlteredHandleInjectedRecordsLogic.Should().BeFalse();
    }

    [Fact]
    public void ModSettingReadJsonMergeInLabelColorPresentSetsHasAlteredMergeLogic()
    {
        // A non-null legacy color implies the user altered merge logic.
        ModSetting ms = DeserializeModSetting("""{ "DisplayName": "X", "MergeInLabelColor": "#FF00FF00" }""");
        ms.HasAlteredMergeLogic.Should().BeTrue();
    }

    [Fact]
    public void ModSettingReadJsonMergeInLabelColorNullDoesNotSetFlag()
    {
        // Explicit JSON null is type Null -> the migration is skipped.
        ModSetting ms = DeserializeModSetting("""{ "DisplayName": "X", "MergeInLabelColor": null }""");
        ms.HasAlteredMergeLogic.Should().BeFalse();
    }

    [Fact]
    public void ModSettingReadJsonInjectedRecordsLabelColorPresentSetsFlag()
    {
        ModSetting ms = DeserializeModSetting(
            """{ "DisplayName": "X", "HandleInjectedRecordsLabelColor": "#FFAABBCC" }""");
        ms.HasAlteredHandleInjectedRecordsLogic.Should().BeTrue();
    }

    [Fact]
    public void ModSettingReadJsonInjectedRecordsLabelColorNullDoesNotSetFlag()
    {
        ModSetting ms = DeserializeModSetting(
            """{ "DisplayName": "X", "HandleInjectedRecordsLabelColor": null }""");
        ms.HasAlteredHandleInjectedRecordsLogic.Should().BeFalse();
    }

    [Fact]
    public void ModSettingReadJsonBothLegacyColorsPresentSetBothFlags()
    {
        ModSetting ms = DeserializeModSetting(
            """
            {
                "DisplayName": "X",
                "MergeInLabelColor": "#FFFF0000",
                "HandleInjectedRecordsLabelColor": "#FF0000FF"
            }
            """);
        ms.HasAlteredMergeLogic.Should().BeTrue();
        ms.HasAlteredHandleInjectedRecordsLogic.Should().BeTrue();
    }

    // ──────────────────────────────────────────────────────────────────────────
    // ColorJsonConverter
    // ──────────────────────────────────────────────────────────────────────────

    private static string SerializeColor(RgbaColor c) =>
        JsonConvert.SerializeObject(c, new ColorJsonConverter());

    private static RgbaColor DeserializeColor(string json) =>
        JsonConvert.DeserializeObject<RgbaColor>(json, new ColorJsonConverter());

    [Fact]
    public void ColorWriteOpaqueRedIsHashFFFF0000()
    {
        SerializeColor(RgbaColor.Red).Should().Be("\"#FFFF0000\"");
    }

    [Fact]
    public void ColorWritePreservesAlpha()
    {
        var c = RgbaColor.FromArgb(0x80, 0x12, 0x34, 0x56);
        SerializeColor(c).Should().Be("\"#80123456\"");
    }

    [Fact]
    public void ColorReadHexStringRoundTrips()
    {
        DeserializeColor("\"#FFFF0000\"").Should().Be(RgbaColor.Red);
    }

    [Theory]
    [InlineData(58, 61, 64)]    // the default MugshotBackgroundColor RGB
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(105, 105, 105)]
    public void ColorRoundTripThroughStringIsLossless(byte r, byte g, byte b)
    {
        var original = RgbaColor.FromRgb(r, g, b);
        RgbaColor restored = DeserializeColor(SerializeColor(original));
        restored.Should().Be(original);
    }

    [Fact]
    public void ColorRoundTripWithAlphaIsLossless()
    {
        var original = RgbaColor.FromArgb(0x40, 0x10, 0x20, 0x30);
        DeserializeColor(SerializeColor(original)).Should().Be(original);
    }
}
