using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// Pure model/result types from the validation + master-analysis seams, exercised without any
/// game environment:
///   <see cref="Validator.ValidationReport"/> — positional record wrapping an invalid-selection list.
///   <see cref="MasterAnalysisResult"/> / <see cref="MasterReference"/> — plain result containers.
/// Plus the one env-free formatter, <see cref="MasterAnalyzer.FormatAnalysisReport"/>, which reads
/// only its argument (no instance fields), so it can run on an uninitialized analyzer.
///
/// NOTE: Validator.ScreenSelectionsAsync / Validator.GetScreeningCache not covered: require a live
///       EnvironmentStateProvider (LinkCache/LoadOrder) — those belong to the integration wave.
/// NOTE: MasterAnalyzer.GetMastersFromPlugin / AnalyzeMasterReferences not covered: read real plugin
///       binaries off disk via SkyrimMod.CreateFromBinaryOverlay and need the load order — integration.
/// </summary>
public class ValidatorModelsTests
{
    private static readonly ModKey ModA = ModKey.FromFileName("ModA.esp");
    private static readonly ModKey ModB = ModKey.FromFileName("ModB.esp");
    private static readonly string[] Expected = new[] { "old" };

    // ----------------------------------------------------------------------
    // Validator.ValidationReport (positional record: List<string> InvalidSelections)
    // ----------------------------------------------------------------------

    [Fact]
    public void InvalidSelectionToLineIsTheFlatLogForm()
    {
        new Validator.InvalidSelection("Lydia", "High Poly NPC Overhaul", "Mod folder not found")
            .ToLine().Should().Be("Lydia -> 'High Poly NPC Overhaul' (Mod folder not found)");
    }

    [Fact]
    public void InvalidSelectionNpcLabelAppendsTheFormKey()
    {
        var entry = new Validator.InvalidSelection("Lydia", "Mod One", "Mod folder not found", "000A2C8E:Skyrim.esm");

        entry.NpcLabel.Should().Be("Lydia [000A2C8E:Skyrim.esm]");
        entry.ToLine().Should().Be("Lydia [000A2C8E:Skyrim.esm] -> 'Mod One' (Mod folder not found)");
    }

    [Fact]
    public void InvalidSelectionNpcLabelDoesNotDoubleUpWhenTheDescriptionIsTheFormKey()
    {
        // Validator falls back to the raw FormKey as the description when the NPC can't be
        // resolved ("Base NPC not found in load order"); appending it again would read as
        // "000A2C8E:Skyrim.esm [000A2C8E:Skyrim.esm]".
        new Validator.InvalidSelection("000A2C8E:Skyrim.esm", "Mod One", "Base NPC not found in load order",
                "000A2C8E:Skyrim.esm")
            .NpcLabel.Should().Be("000A2C8E:Skyrim.esm");
    }

    [Fact]
    public void InvalidSelectionNpcLabelOmittedWhenNoFormKeySupplied()
    {
        new Validator.InvalidSelection("Lydia", "Mod One", "Mod folder not found")
            .NpcLabel.Should().Be("Lydia", "the FormKey is optional for callers that predate it");
    }

    [Fact]
    public void FormatInvalidSelectionsReportUsesTheFormKeyAppendedLabel()
    {
        var entries = new List<Validator.InvalidSelection>
        {
            new("Lydia", "Mod One", "Templated NPC", "000A2C8E:Skyrim.esm"),
        };

        Validator.FormatInvalidSelectionsReport(entries).Replace("\r\n", "\n")
            .Should().Be(
                "Templated NPC (1 selection):\n" +
                "- Mod One\n" +
                "-- Lydia [000A2C8E:Skyrim.esm]");
    }

    [Fact]
    public void FormatInvalidSelectionsReportGroupsByReasonThenMod()
    {
        var entries = new List<Validator.InvalidSelection>
        {
            new("NpcA", "Mod One", "Templated NPC"),
            new("NpcB", "Mod One", "Templated NPC"),
            new("NpcC", "Mod Two", "Templated NPC"),
            new("NpcD", "Mod One", "Mod folder not found"),
        };

        string report = Validator.FormatInvalidSelectionsReport(entries).Replace("\r\n", "\n");

        report.Should().Be(
            "Templated NPC (3 selections):\n" +
            "- Mod One\n" +
            "-- NpcA\n" +
            "-- NpcB\n" +
            "- Mod Two\n" +
            "-- NpcC\n" +
            "\n" +
            "Mod folder not found (1 selection):\n" +
            "- Mod One\n" +
            "-- NpcD");
    }

    [Fact]
    public void FormatInvalidSelectionsReportNoEntriesIsEmpty()
    {
        Validator.FormatInvalidSelectionsReport(new List<Validator.InvalidSelection>())
            .Should().BeEmpty();
    }









    // ----------------------------------------------------------------------
    // MasterAnalysisResult — plain class, non-null empty collections, null error
    // ----------------------------------------------------------------------






    // ----------------------------------------------------------------------
    // MasterReference — plain class, empty-string defaults, nullable info
    // ----------------------------------------------------------------------




    // ----------------------------------------------------------------------
    // MasterAnalyzer.FormatAnalysisReport — env-free formatter (reads only its argument).
    // Built on an uninitialized analyzer because the method touches no instance fields.
    // ----------------------------------------------------------------------

    private static string Format(MasterAnalysisResult result) =>
        MasterAnalyzer.FormatAnalysisReport(result);







}
