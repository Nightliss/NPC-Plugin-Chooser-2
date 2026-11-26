using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

public class NpcChoiceImportTests
{
    private const string Target = "01347A:Skyrim.esm";
    private const string Donor = "000801:SharedFaces.esp";

    private static Dictionary<string, NpcChoiceDto?> Parse(string json)
    {
        NpcChoiceImport.TryParse(json, out Dictionary<string, NpcChoiceDto?>? choices, out string? error).Should().BeTrue(error);
        error.Should().BeEmpty();
        return choices;
    }

    [Fact]
    public void ExportFormatPreservesOwnAndSharedFaces()
    {
        var exported = new Dictionary<string, NpcChoiceDto>
        {
            [Target] = new("Base Game", Target),
            ["013475:Skyrim.esm"] = new("Shared Faces", Donor)
        };
        string json = JSONhandler.Serialize<Dictionary<string, NpcChoiceDto>>(exported, out bool saved, out string? error);
        saved.Should().BeTrue(error);
        json.Should().NotContain("SourceNpcWasInferred");

        Dictionary<string, NpcChoiceDto?> choices = Parse(json);

        choices.Should().HaveCount(2);
        choices[Target].Should().Be(new NpcChoiceDto("Base Game", Target));
        choices["013475:Skyrim.esm"].Should().Be(new NpcChoiceDto("Shared Faces", Donor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CurrentTokenPreservesDonorAndIgnoresOutputMetadata(bool skyPatcher)
    {
        var token = new NpcToken
        {
            OutputBackend = skyPatcher ? nameof(OutputBackend.SkyPatcher) : nameof(OutputBackend.ESP),
            CreatedPlugins = [ModKey.FromNameAndExtension("NPC.esp")],
            ProcessedNpcs = new()
            {
                [FormKey.Factory(Target)] = new()
                {
                    ModName = "Shared Faces",
                    SourceNpcFormKey = FormKey.Factory(Donor),
                    AppearancePlugin = ModKey.FromNameAndExtension("SharedFaces.esp"),
                    OutputPlugin = ModKey.FromNameAndExtension("NPC.esp")
                }
            },
            SkippedNpcs = new() { [FormKey.Factory("013475:Skyrim.esm")] = "Skipped by screening" },
            AssetDependencies = new() { LooseFiles = ["textures/example.dds"] }
        };
        string json = JSONhandler.Serialize<NpcToken>(token, out bool saved, out string? error);
        saved.Should().BeTrue(error);

        Dictionary<string, NpcChoiceDto?> choices = Parse(json);

        choices.Should().ContainSingle();
        choices[Target].Should().Be(new NpcChoiceDto("Shared Faces", Donor));
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"SourceNpcFormKey\": null")]
    public void LegacyTokenUsesTargetAsSource(string sourceProperty)
    {
        Dictionary<string, NpcChoiceDto?> choices = Parse($$"""
            { "ProcessedNpcs": { "{{Target}}": { "ModName": "Base Game" {{sourceProperty}} } } }
            """);

        choices[Target].Should().Be(new NpcChoiceDto("Base Game", Target) { SourceNpcWasInferred = true });
    }

    [Fact]
    public void CommittedLegacyTokensAreImportableWithoutGameOrOutputPlugins()
    {
        string[] paths = Directory.GetFiles(GoldenOutput.GoldenPaths.CommittedReferenceDir!,
            "NPC_Token.json", SearchOption.AllDirectories);
        paths.Should().HaveCount(12);

        foreach (string path in paths)
        {
            Dictionary<string, NpcChoiceDto?> choices = Parse(File.ReadAllText(path));
            choices.Should().NotBeEmpty(path);
            foreach ((string? target, NpcChoiceDto? choice) in choices)
            {
                FormKey.TryFactory(target, out _).Should().BeTrue();
                choice!.ModName.Should().NotBeNullOrWhiteSpace();
                choice.SourceNpcFormKey.Should().Be(target);
            }
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"CreationDate\":\"bootstrap\",\"ProcessedNpcs\":{}}")]
    public void EmptyExportOrBootstrapTokenContainsNoChoices(string json)
    {
        Parse(json).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("{\"SelectedAppearanceMods\":{}}")]
    [InlineData("{\"CreationDate\":\"no payload\",\"CreatedPlugins\":[]}")]
    [InlineData("{\"ProcessedNpcs\":null}")]
    [InlineData("{\"ProcessedNpcs\":[]}")]
    [InlineData("{\"ProcessedNpcs\":{},\"ProcessedNpcs\":{}}")]
    public void UnsupportedOrBrokenJsonIsRejectedWithoutThrowing(string json)
    {
        NpcChoiceImport.TryParse(json, out Dictionary<string, NpcChoiceDto?>? choices, out string? error).Should().BeFalse();
        choices.Should().BeEmpty();
        error.Should().Contain("NPC_Token.json");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MalformedEntriesAreRetainedForValidationAlongsideValidChoices(bool token)
    {
        string entries = $$"""
            {
                "{{Target}}": { "ModName": "Shared Faces", "SourceNpcFormKey": "{{Donor}}" },
                "bad-key": { "ModName": "A mod", "SourceNpcFormKey": "bad-source" },
                "013475:Skyrim.esm": null,
                "013476:Skyrim.esm": 123,
                "013477:Skyrim.esm": { "ModName": 123, "SourceNpcFormKey": [] },
                "013478:Skyrim.esm": { "ModName": "A mod", "SourceNpcFormKey": "" }
            }
            """;

        Dictionary<string, NpcChoiceDto?> choices = Parse(token ? "{\"ProcessedNpcs\":" + entries + "}" : entries);

        choices.Should().HaveCount(6);
        choices[Target].Should().Be(new NpcChoiceDto("Shared Faces", Donor));
        choices["bad-key"].Should().Be(new NpcChoiceDto("A mod", "bad-source"));
        choices["013475:Skyrim.esm"].Should().BeNull();
        choices["013476:Skyrim.esm"].Should().BeNull();
        choices["013477:Skyrim.esm"].Should().Be(new NpcChoiceDto(null, null));
        choices["013478:Skyrim.esm"]!.SourceNpcFormKey.Should().BeEmpty();
    }

    [Fact]
    public void ExportWithoutSourceDoesNotUseLegacyTokenFallback()
    {
        Parse($$"""{ "{{Target}}": { "ModName": "Base Game" } }""")[Target]!
            .SourceNpcFormKey.Should().BeNull();
    }

    [Fact]
    public void PropertyCasingAndAdditionalFieldsMatchExistingJsonCompatibility()
    {
        Dictionary<string, NpcChoiceDto?> choices = Parse($$"""
            {
                "processednpcs": {
                    "{{Target}}": { "modname": "Shared Faces", "sourcenpcformkey": "{{Donor}}", "FutureField": {} }
                },
                "FutureMetadata": []
            }
            """);

        choices[Target].Should().Be(new NpcChoiceDto("Shared Faces", Donor));
    }
}
