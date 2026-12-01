using System.Reflection;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Exceptions;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services;
using ReactiveUI;
using Xunit;

namespace NPC2.Core.Tests.Unit;

public class ExceptionLoggerTests
{
    [Fact]
    public void EnvironmentImportFailureReportsPluginPathAndUnderlyingFailure()
    {
        var plugin = ModKey.FromNameAndExtension("BrokenAppearance.esp");
        string path = Path.Combine(Path.GetTempPath(), "Mods", "Appearance", "BrokenAppearance.esp");
        var malformed = new ModGroupsMalformedException(new ModPath(plugin, path),
            "Malformed groups", new ArgumentException("Read in data that was not a GRUP"));
        var error = new AggregateException(
            RecordException.Enrich(new TargetInvocationException(malformed), plugin));

        string report = ExceptionLogger.GetExceptionStack(error);

        report.Should().Contain("Plugin: BrokenAppearance.esp")
            .And.Contain($"Plugin path: {path}")
            .And.Contain(typeof(ModGroupsMalformedException).FullName!)
            .And.Contain("Read in data that was not a GRUP");
    }

    [Fact]
    public void RecordFailureReportsContainingPluginAndRecordIdentity()
    {
        var plugin = ModKey.FromNameAndExtension("AppearanceOverride.esp");
        var formKey = FormKey.Factory("000123:Skyrim.esm");
        var error = RecordException.Enrich<INpcGetter>(new InvalidOperationException("Failed to read NPC"), formKey, "ExampleNpc", plugin);

        string report = ExceptionLogger.GetExceptionStack(error);

        report.Should().Contain("Plugin: AppearanceOverride.esp")
            .And.Contain($"Record: {formKey}")
            .And.Contain($"Record type: {typeof(Npc).FullName}")
            .And.Contain("Editor ID: ExampleNpc");
    }

    [Fact]
    public void NestedAggregatesReportEveryBranchWithoutRepeatingFirstChild()
    {
        Exception Failure(string plugin) => RecordException.Enrich(
            new TargetInvocationException(new InvalidOperationException("Import failed")),
            ModKey.FromNameAndExtension(plugin));
        var error = new AggregateException(Failure("First.esp"),
            new AggregateException(Failure("Second.esp"), Failure("Third.esp")));

        string report = ExceptionLogger.GetExceptionStack(error);

        foreach (string? plugin in new[] { "First.esp", "Second.esp", "Third.esp" })
        {
            report.Split($"Plugin: {plugin}").Should().HaveCount(2);
        }

        report.Should().Contain("(branch 1)")
            .And.Contain("(branch 2.1)")
            .And.Contain("(branch 2.2)");
    }

    [Fact]
    public void TooManyMastersKeepsMasterListAndNamesOutputPlugin()
    {
        var error = new TooManyMastersException(ModKey.FromNameAndExtension("NPC.esp"),
            [ModKey.FromNameAndExtension("Skyrim.esm"), ModKey.FromNameAndExtension("Appearance.esp")]);

        ExceptionLogger.GetExceptionStack(error).Should().Contain("Plugin: NPC.esp")
            .And.Contain($"Current Masters:{Environment.NewLine}Skyrim.esm{Environment.NewLine}Appearance.esp");
    }

    [Fact]
    public void OrdinaryExceptionKeepsTypeMessageAndStackTrace()
    {
        Exception error;
        try
        {
            throw new InvalidOperationException("Outer failure", new ArgumentException("Inner failure"));
        }
        catch (Exception ex)
        {
            error = ex;
        }

        string report = ExceptionLogger.GetExceptionStack(error);

        report.Should().Contain("System.InvalidOperationException: Outer failure")
            .And.Contain("System.ArgumentException: Inner failure")
            .And.Contain(error.StackTrace!);
    }

    [Fact]
    public void ReactiveWrapperKeepsInnerFailureWithoutWrapperNoise()
    {
        var error = new UnhandledErrorException("Reactive wrapper", new InvalidOperationException("Actual failure"));

        ExceptionLogger.GetExceptionStack(error).Should().Contain("Actual failure")
            .And.NotContain("Reactive wrapper");
    }

    [Fact]
    public void ReactiveWrapperWithoutInnerExceptionIsStillReported()
    {
        ExceptionLogger.GetExceptionStack(new UnhandledErrorException("Standalone failure"))
            .Should().Contain("Standalone failure");
    }

    [Fact]
    public void MalformedGroupsWithoutPluginContextStillReportsUnderlyingFailure()
    {
        var error = new ModGroupsMalformedException("Malformed groups", new ArgumentException("Bad header"));

        ExceptionLogger.GetExceptionStack(error).Should().Contain("Malformed groups").And.Contain("Bad header");
    }
}
