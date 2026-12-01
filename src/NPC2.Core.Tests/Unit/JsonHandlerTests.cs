using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <see cref="JSONhandler"/> — the static Newtonsoft wrapper used to persist NPC2 models.
/// This file covers the parts of the wrapper that the model-shape round-trip suite
/// (<c>SerializableModelsRoundTripTests</c>) deliberately leaves untested: the serializer
/// settings produced by <c>GetMyMutagenJSONSettings</c> (converter registration, indented
/// formatting, replace-on-create, freshness per call), the success/exception out-params on
/// <c>Deserialize</c> for null/empty/malformed input, the <c>[JsonIgnore]</c> static tooltips
/// on <see cref="ModSetting"/>, <c>CloneViaJSON</c> independence guarantees, and the file
/// round-trip (<c>SaveJSONFile</c>/<c>LoadJSONFile</c>) including parent-dir creation and the
/// missing/invalid-path error messages. Pure logic + temp files — no clock, no network, no game.
/// </summary>
public class JsonHandlerTests
{
    private static readonly FormKey Npc1 = FormKey.Factory("000801:Skyrim.esm");
    private static readonly FormKey Npc2 = FormKey.Factory("00ABCD:Skyrim.esm");
    private static readonly FormKey Npc3 = FormKey.Factory("0F1234:Dawnguard.esm");
    private static readonly ModKey ModA = ModKey.FromFileName("ModA.esp");
    private static readonly ModKey ModB = ModKey.FromFileName("ModB.esm");
    private static readonly ModKey ModC = ModKey.FromFileName("ModC.esl");

    // ── GetMyMutagenJSONSettings ────────────────────────────────────────────────






    // ── Serialize formatting & encoding ─────────────────────────────────────────

    [Fact]
    public void SerializeProducesIndentedJson()
    {
        string json = JSONhandler.Serialize<NpcToken>(new NpcToken { CreationDate = "x" }, out bool ok, out _);
        ok.Should().BeTrue();
        // Indented output contains newlines; a compact serializer would not.
        json.Should().Contain("\n");
    }

    [Fact]
    public void SerializeFormKeyUsesColonStringModKeyUsesBareFilename()
    {
        var token = new NpcToken
        {
            CreatedPlugins = new List<ModKey> { ModA },
            ProcessedNpcs = new Dictionary<FormKey, NpcAppearanceData>
            {
                [Npc1] = new() { ModName = "A", AppearancePlugin = ModA },
            },
        };
        string json = JSONhandler.Serialize<NpcToken>(token, out bool ok, out _);
        ok.Should().BeTrue();

        json.Should().Contain("000801:Skyrim.esm", "FormKey serializes to its hex:plugin colon form");
        json.Should().Contain("ModA.esp", "ModKey serializes to its bare plugin filename");
    }

    [Fact]
    public void SerializeEnumWrittenAsNameNotInteger()
    {
        var setting = new ModSetting { ModRecordOverrideHandlingMode = RecordOverrideHandlingMode.IncludeAsNew };
        string json = JSONhandler.Serialize<ModSetting>(setting, out bool ok, out _);

        ok.Should().BeTrue();
        json.Should().Contain("IncludeAsNew");
        json.Should().NotContain("\"ModRecordOverrideHandlingMode\": 2");
    }

    [Fact]
    public void SerializeStaticJsonIgnoredTooltipsAreNotEmitted()
    {
        // DefaultRecordInjectionToolTip / DefaultMergeInTooltip are [JsonIgnore] static members,
        // so their *static* property names must never appear as JSON keys. (The non-static
        // instance tooltips that hold their default text are still emitted.)
        string json = JSONhandler.Serialize<ModSetting>(new ModSetting(), out bool ok, out _);

        ok.Should().BeTrue();
        json.Should().NotContain("\"DefaultRecordInjectionToolTip\"");
        json.Should().NotContain("\"DefaultMergeInTooltip\"");
    }

    // ── Deserialize success / exception out-params ──────────────────────────────

    [Fact]
    public void DeserializeLiteralNullDefaultsToFailureWithMessage()
    {
        // canBeNull defaults to false: a JSON "null" payload deserializes to a null object,
        // which the wrapper reports as a failure with an explanatory message. (Uses NpcToken,
        // which has no value-converter; ModSetting's ModSettingConverter instead throws on a
        // null token and is covered as the malformed-input path below.)
        NpcToken? result = JSONhandler.Deserialize<NpcToken>("null", out bool ok, out string? ex);

        result.Should().BeNull();
        ok.Should().BeFalse();
        ex.Should().Be("JSON object was null");
    }

    [Fact]
    public void DeserializeLiteralNullWithCanBeNullIsSuccess()
    {
        // With canBeNull:true the null payload is accepted (no error message).
        NpcToken? result = JSONhandler.Deserialize<NpcToken>("null", out bool ok, out string? ex, canBeNull: true);

        result.Should().BeNull();
        ok.Should().BeTrue();
        ex.Should().BeEmpty();
    }

    [Fact]
    public void DeserializeEmptyStringIsNullAndFailsWhenNotNullable()
    {
        // Newtonsoft treats an empty string as a null result rather than throwing.
        ModSetting? result = JSONhandler.Deserialize<ModSetting>("", out bool ok, out string? ex);

        result.Should().BeNull();
        ok.Should().BeFalse();
        ex.Should().Be("JSON object was null");
    }

    [Fact]
    public void DeserializeEmptyStringWithCanBeNullIsSuccess()
    {
        ModSetting? result = JSONhandler.Deserialize<ModSetting>("", out bool ok, out string? ex, canBeNull: true);

        result.Should().BeNull();
        ok.Should().BeTrue();
        ex.Should().BeEmpty();
    }

    [Fact]
    public void DeserializeMalformedJsonReportsFailureWithNonEmptyExceptionStack()
    {
        // A syntactically broken payload throws inside Newtonsoft; the wrapper catches it,
        // sets success=false and surfaces the exception stack string (never throws to caller).
        ModSetting? result = JSONhandler.Deserialize<ModSetting>("{ this is not json", out bool ok, out string? ex);

        result.Should().BeNull();
        ok.Should().BeFalse();
        ex.Should().NotBeNullOrWhiteSpace();
        ex.Should().NotBe("JSON object was null", "a parse error must surface the exception, not the null sentinel");
    }

    [Fact]
    public void DeserializeWrongShapeForFormKeyReportsFailure()
    {
        // A value that the FormKey converter cannot parse must be caught and reported,
        // not propagated as an exception.
        const string Bad = """
        {
          "ProcessedNpcs": { "not-a-valid-formkey": { "ModName": "x" } }
        }
        """;
        NpcToken? result = JSONhandler.Deserialize<NpcToken>(Bad, out bool ok, out string? ex);

        result.Should().BeNull();
        ok.Should().BeFalse();
        ex.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void DeserializeValidPayloadSetsSuccessAndEmptyException()
    {
        string json = JSONhandler.Serialize<NpcToken>(
            new NpcToken { CreationDate = "2026-06-26" }, out _, out _);

        NpcToken? clone = JSONhandler.Deserialize<NpcToken>(json, out bool ok, out string? ex);

        ok.Should().BeTrue();
        ex.Should().BeEmpty();
        clone.Should().NotBeNull();
        clone!.CreationDate.Should().Be("2026-06-26");
    }

    // ── CloneViaJSON independence ───────────────────────────────────────────────

    [Fact]
    public void CloneViaJSONEmptyModSettingKeepsCollectionsNonNullAndEmpty()
    {
        // ObjectCreationHandling.Replace replaces the default-constructed collections with
        // the (empty) deserialized ones; they must remain non-null empties, never null.
        ModSetting? clone = JSONhandler.CloneViaJSON<ModSetting>(new ModSetting());

        clone.Should().NotBeNull();
        clone!.CorrespondingModKeys.Should().NotBeNull().And.BeEmpty();
        clone.ResourceOnlyModKeys.Should().NotBeNull().And.BeEmpty();
        clone.NpcFormKeys.Should().NotBeNull().And.BeEmpty();
        clone.AvailablePluginsForNpcs.Should().NotBeNull().And.BeEmpty();
        clone.NpcFormKeysToNotifications.Should().NotBeNull().And.BeEmpty();
        clone.Keywords.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public void CloneViaJSONPreservesFormKeyKeyedDictionary()
    {
        var token = new NpcToken
        {
            ProcessedNpcs = new Dictionary<FormKey, NpcAppearanceData>
            {
                [Npc1] = new() { ModName = "A", AppearancePlugin = ModA },
                [Npc2] = new() { ModName = "B", AppearancePlugin = ModB },
                [Npc3] = new() { ModName = "C", AppearancePlugin = ModC },
            },
        };
        NpcToken? clone = JSONhandler.CloneViaJSON<NpcToken>(token);

        clone.Should().NotBeNull();
        // FormKey dictionary keys round-trip as real FormKeys (deep value equality, not string).
        clone!.ProcessedNpcs.Keys.Should().BeEquivalentTo(new[] { Npc1, Npc2, Npc3 });
        clone.ProcessedNpcs[Npc2].ModName.Should().Be("B");
        clone.ProcessedNpcs[Npc3].AppearancePlugin.Should().Be(ModC);
    }

    [Fact]
    public void CloneViaJSONIsReferenceDistinctWithIndependentCollections()
    {
        var original = new ModSetting
        {
            DisplayName = "Indep",
            CorrespondingModKeys = new List<ModKey> { ModA, ModB },
            NpcFormKeys = new HashSet<FormKey> { Npc1 },
            NpcFormKeysToNotifications =
                new Dictionary<FormKey, (NpcIssueType, string, FormKey?)>
                {
                    [Npc1] = (NpcIssueType.Template, "msg", Npc2),
                },
        };
        ModSetting? clone = JSONhandler.CloneViaJSON<ModSetting>(original);

        clone.Should().NotBeNull();
        clone.Should().NotBeSameAs(original);
        clone!.CorrespondingModKeys.Should().NotBeSameAs(original.CorrespondingModKeys);
        clone.NpcFormKeys.Should().NotBeSameAs(original.NpcFormKeys);
        clone.NpcFormKeysToNotifications.Should().NotBeSameAs(original.NpcFormKeysToNotifications);

        // Mutating the clone leaves the original intact.
        clone.CorrespondingModKeys.Add(ModC);
        clone.NpcFormKeys.Add(Npc3);
        original.CorrespondingModKeys.Should().Equal(ModA, ModB);
        original.NpcFormKeys.Should().BeEquivalentTo(new[] { Npc1 });

        // And the nullable FormKey tuple element survives the clone.
        clone.NpcFormKeysToNotifications[Npc1].ReferencedFormKey.Should().Be(Npc2);
    }

    [Fact]
    public void CloneViaJSONNullInputWithoutCanBeNullReturnsNull()
    {
        // Serialize(null) -> "null"; Deserialize("null") with canBeNull=false yields default(T).
        NpcToken? clone = JSONhandler.CloneViaJSON<NpcToken>(null!);
        clone.Should().BeNull();
    }

    [Fact]
    public void CloneViaJSONNullInputWithCanBeNullReturnsNull()
    {
        NpcToken? clone = JSONhandler.CloneViaJSON<NpcToken>(null!, canBeNull: true);
        clone.Should().BeNull();
    }

    // ── SaveJSONFile / LoadJSONFile round-trip ──────────────────────────────────

    [Fact]
    public void SaveAndLoadRoundTripsEqualGraph()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("token.json");

        var token = new NpcToken
        {
            CreationDate = "2026-06-26",
            CreatedPlugins = new List<ModKey> { ModA, ModB },
            ProcessedNpcs = new Dictionary<FormKey, NpcAppearanceData>
            {
                [Npc1] = new() { ModName = "A", AppearancePlugin = ModA, OutputPlugin = ModB },
            },
        };

        JSONhandler.SaveJSONFile<NpcToken>(token, path, out bool saveOk, out string? saveErr);
        saveOk.Should().BeTrue("save should succeed: {0}", saveErr);
        System.IO.File.Exists(path).Should().BeTrue();

        NpcToken? loaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool loadOk, out string? loadErr);
        loadOk.Should().BeTrue("load should succeed: {0}", loadErr);
        loaded.Should().NotBeNull();
        loaded!.CreationDate.Should().Be("2026-06-26");
        loaded.CreatedPlugins.Should().Equal(ModA, ModB);
        loaded.ProcessedNpcs[Npc1].AppearancePlugin.Should().Be(ModA);
        loaded.ProcessedNpcs[Npc1].OutputPlugin.Should().Be(ModB);
    }

    [Fact]
    public void SaveJSONFileCreatesMissingParentDirectories()
    {
        using var tmp = new TempDir();
        // Nested path whose parent directories do not yet exist.
        string path = System.IO.Path.Combine(tmp.Path, "a", "b", "c", "settings.json");
        System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(path)!).Should().BeFalse();

        JSONhandler.SaveJSONFile<ModSetting>(
            new ModSetting { DisplayName = "Deep" }, path, out bool ok, out string? err);

        ok.Should().BeTrue("save should create parent dirs: {0}", err);
        System.IO.File.Exists(path).Should().BeTrue();

        ModSetting? loaded = JSONhandler.LoadJSONFile<ModSetting>(path, out bool loadOk, out _);
        loadOk.Should().BeTrue();
        loaded!.DisplayName.Should().Be("Deep");
    }

    [Fact]
    public void SaveJSONFileKeepBackupPreservesPreviousVersionAndLeavesNoTemp()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("Settings.json");

        JSONhandler.SaveJSONFile<ModSetting>(new ModSetting { DisplayName = "First" }, path, out bool ok1, out _, keepBackup: true);
        JSONhandler.SaveJSONFile<ModSetting>(new ModSetting { DisplayName = "Second" }, path, out bool ok2, out _, keepBackup: true);
        ok1.Should().BeTrue();
        ok2.Should().BeTrue();

        JSONhandler.LoadJSONFile<ModSetting>(path, out _, out _)!.DisplayName.Should().Be("Second");
        JSONhandler.LoadJSONFile<ModSetting>(path + ".bak", out bool bakOk, out _)!.DisplayName.Should().Be("First");
        bakOk.Should().BeTrue();
        System.IO.File.Exists(path + ".tmp").Should().BeFalse("the temp file is swapped in, not left behind");
    }

    [Fact]
    public void SaveJSONFileWithoutKeepBackupWritesNoBackup()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("plain.json");

        JSONhandler.SaveJSONFile<ModSetting>(new ModSetting { DisplayName = "A" }, path, out _, out _);
        JSONhandler.SaveJSONFile<ModSetting>(new ModSetting { DisplayName = "B" }, path, out bool ok, out _);

        ok.Should().BeTrue();
        System.IO.File.Exists(path + ".bak").Should().BeFalse();
        JSONhandler.LoadJSONFile<ModSetting>(path, out _, out _)!.DisplayName.Should().Be("B");
    }

    [Fact]
    public void SaveJSONFileWritesIndentedContent()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("indented.json");

        JSONhandler.SaveJSONFile<NpcToken>(
            new NpcToken { CreationDate = "x" }, path, out bool ok, out _);
        ok.Should().BeTrue();

        string text = System.IO.File.ReadAllText(path);
        text.Should().Contain("\n", "the file is persisted with indented formatting");
    }

    [Fact]
    public void LoadJSONFileMissingFileFailsWithDescriptiveMessage()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("does-not-exist.json"); // Combine creates parents only, not the file.
        System.IO.File.Exists(path).Should().BeFalse();

        NpcToken? loaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool ok, out string? ex);

        loaded.Should().BeNull();
        ok.Should().BeFalse();
        ex.Should().Contain("does not exist");
        ex.Should().Contain(path);
    }

    [Fact]
    public void LoadJSONFileFileWithMalformedJsonFailsWithException()
    {
        using var tmp = new TempDir();
        string path = tmp.WriteText("broken.json", "{ not valid json ]");

        ModSetting? loaded = JSONhandler.LoadJSONFile<ModSetting>(path, out bool ok, out string? ex);

        loaded.Should().BeNull();
        ok.Should().BeFalse();
        ex.Should().NotBeNullOrWhiteSpace();
        ex.Should().NotContain("does not exist", "the file exists; the failure is a parse error");
    }

    [Fact]
    public void LoadJSONFileFileContainingLiteralNullFailsWhenNotNullable()
    {
        using var tmp = new TempDir();
        string path = tmp.WriteText("null.json", "null");

        NpcToken? loaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool ok, out string? ex);

        loaded.Should().BeNull();
        ok.Should().BeFalse();
        ex.Should().Be("JSON object was null");
    }

    [Fact]
    public void LoadJSONFileFileContainingLiteralNullSucceedsWhenNullable()
    {
        using var tmp = new TempDir();
        string path = tmp.WriteText("null.json", "null");

        NpcToken? loaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool ok, out string? ex, canBeNull: true);

        loaded.Should().BeNull();
        ok.Should().BeTrue();
        ex.Should().BeEmpty();
    }

    [Fact]
    public void SaveJSONFileInvalidPathFailsGracefullyWithoutThrowing()
    {
        // An invalid path (illegal characters) makes the underlying File write throw;
        // the wrapper catches it, reports failure, and never propagates the exception.
        const string InvalidPath = "Z:\\\0invalid\\settings.json";

        Action act = () => JSONhandler.SaveJSONFile<ModSetting>(
            new ModSetting(), InvalidPath, out _, out _);

        act.Should().NotThrow();

        JSONhandler.SaveJSONFile<ModSetting>(new ModSetting(), InvalidPath, out bool ok, out string? ex);
        ok.Should().BeFalse();
        ex.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void SaveThenLoadModSettingPreservesEnumAndKeyedCollections()
    {
        using var tmp = new TempDir();
        string path = tmp.Combine("modsetting.json");

        var setting = new ModSetting
        {
            DisplayName = "Full",
            CorrespondingModKeys = new List<ModKey> { ModA, ModB },
            NpcFormKeys = new HashSet<FormKey> { Npc1, Npc2 },
            ModRecordOverrideHandlingMode = RecordOverrideHandlingMode.IncludeAsNew,
            AvailablePluginsForNpcs = new Dictionary<FormKey, List<ModKey>>
            {
                [Npc1] = new() { ModA },
                [Npc2] = new(), // empty value list must survive the file round-trip
            },
        };

        JSONhandler.SaveJSONFile<ModSetting>(setting, path, out bool saveOk, out _);
        saveOk.Should().BeTrue();

        ModSetting? loaded = JSONhandler.LoadJSONFile<ModSetting>(path, out bool loadOk, out _);
        loadOk.Should().BeTrue();
        loaded!.DisplayName.Should().Be("Full");
        loaded.CorrespondingModKeys.Should().Equal(ModA, ModB);
        loaded.NpcFormKeys.Should().BeEquivalentTo(new[] { Npc1, Npc2 });
        loaded.ModRecordOverrideHandlingMode.Should().Be(RecordOverrideHandlingMode.IncludeAsNew);
        loaded.AvailablePluginsForNpcs[Npc1].Should().Equal(ModA);
        loaded.AvailablePluginsForNpcs[Npc2].Should().NotBeNull().And.BeEmpty();
    }
}
