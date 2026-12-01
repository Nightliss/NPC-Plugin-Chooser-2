using Autofac;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Tests.GoldenOutput;
using Xunit;

namespace NPC2.Core.Tests.Integration;

/// <summary>
/// Exercises the real <see cref="Patcher.RunPatchingLogic"/> and
/// <see cref="Validator.ScreenSelectionsAsync"/> entry points through the backend Autofac graph,
/// asserting their guard / early-return branches. These reach the real methods without needing a
/// game install (the Invalid-environment path returns before any link-cache access). Log output is
/// captured via <c>OptionalUIModule.ConnectToUILogger</c>.
/// </summary>
[Collection(StaticStateGroup.Name)]
public class PatcherValidatorGuardTests(GoldenEnvFixture fixture) : IClassFixture<GoldenEnvFixture>
{
    private static IContainer Build(EnvironmentStateProvider env, Settings settings) =>
        CliComposition.Build(settings, env, new ConsolePatchHost(verbose: false, strict: false));

    private static List<(string msg, bool err)> Capture(OptionalUIModule module)
    {
        var logs = new List<(string, bool)>();
        module.ConnectToUILogger((m, e, _) => logs.Add((m, e)), null, null, null);
        return logs;
    }

    [Fact]
    public async Task RunPatchingLogicInvalidEnvironmentAbortsWithError()
    {
        using IContainer container = Build(MutagenFixtures.InvalidEnv(), new Settings());
        Patcher patcher = container.Resolve<Patcher>();
        List<(string msg, bool err)> logs = Capture(patcher);

        await patcher.RunPatchingLogic(
            new List<KeyValuePair<FormKey, ScreeningResult>>(),
            showFinalMessage: false, isFirstIteration: true, ct: CancellationToken.None);

        logs.Should().Contain(l => l.err && l.msg.Contains("Environment is not valid"),
            "an invalid environment must abort before any patching");
    }

    [Fact]
    public async Task RunPatchingLogicBlankOutputDirectoryAbortsWithError()
    {
        if (!fixture.Available)
        {
            Console.WriteLine("SKIPPED (needs Skyrim to reach the output-dir guard): " + fixture.SkipReason);
            return;
        }

        using IContainer container = Build(fixture.Env!.Provider, new Settings { OutputDirectory = "" });
        Patcher patcher = container.Resolve<Patcher>();
        List<(string msg, bool err)> logs = Capture(patcher);

        await patcher.RunPatchingLogic(
            new List<KeyValuePair<FormKey, ScreeningResult>>(),
            showFinalMessage: false, isFirstIteration: true, ct: CancellationToken.None);

        logs.Should().Contain(l => l.err && l.msg.Contains("Output Directory is not set"));
    }

    [Fact]
    public async Task ScreenSelectionsAsyncNoSelectionsReturnsEmptyReport()
    {
        using IContainer container = Build(MutagenFixtures.InvalidEnv(), new Settings());
        Validator validator = container.Resolve<Validator>();

        Validator.ValidationReport report = await validator.ScreenSelectionsAsync(
            new Dictionary<string, ModSetting>(), Patcher.AllNpcsGroup, CancellationToken.None);

        report.Should().NotBeNull();
        report.InvalidSelections.Should().BeEmpty("there is nothing to screen");
        validator.GetScreeningCache().Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public async Task ScreenSelectionsAsyncGroupWithNoMembersReturnsEmptyReport()
    {
        var settings = new Settings();
        // A selection exists, but the requested group has no members -> empty report.
        settings.SelectedAppearanceMods[FormKey.Factory("000801:Skyrim.esm")] =
            ("SomeMod", FormKey.Factory("000801:Skyrim.esm"));
        using IContainer container = Build(MutagenFixtures.InvalidEnv(), settings);

        Validator.ValidationReport report = await container.Resolve<Validator>().ScreenSelectionsAsync(
            new Dictionary<string, ModSetting>(), "NonexistentGroup", CancellationToken.None);

        report.InvalidSelections.Should().BeEmpty();
    }
}
