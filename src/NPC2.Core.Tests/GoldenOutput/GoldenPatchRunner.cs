using Autofac;
using Mutagen.Bethesda.Plugins;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Core.Tests.GoldenOutput;

internal sealed class GoldenPatchResult
{
    public required string OutputDirectory { get; init; }
    public required PatchRunOutcome Outcome { get; init; }
    public required IReadOnlyList<FormKey> PatchedTargets { get; init; }
    public required IReadOnlyList<string> InvalidSelections { get; init; }
    public required string Log { get; init; }
}

/// <summary>Runs <see cref="PatchRunService"/> through the CLI composition against a supplied environment and settings.</summary>
internal static class GoldenPatchRunner
{
    public static async Task<GoldenPatchResult> RunAsync(EnvironmentStateProvider provider, Settings settings, Action<IContainer>? configure = null)
    {
        string allocatorPath = provider.GetAllocatorPath();
        if (File.Exists(allocatorPath))
        {
            File.Delete(allocatorPath);
        }

        var console = new StringWriter();
        TextWriter originalOut = Console.Out;
        TextWriter originalError = Console.Error;
        Console.SetOut(console);
        Console.SetError(console);
        try
        {
            var host = new ConsolePatchHost(verbose: true, strict: false);
            using IContainer container = CliComposition.Build(settings, provider, host);
            PatchRunService service = container.Resolve<PatchRunService>();
            configure?.Invoke(container);
            service.ConnectToUILogger(host.Log, host.UpdateProgress, host.ResetProgress, () => { });
            PatchRunOutcome outcome = await service.RunAsync(Patcher.AllNpcsGroup, host, CancellationToken.None);

            var patchedTargets = container.Resolve<Validator>().GetScreeningCache()
                .Where(kv => kv.Value.SelectionIsValid)
                .Select(kv => kv.Key)
                .ToList();

            string log = console.ToString();
            var invalid = log.Split('\n').Select(l => l.TrimEnd('\r'))
                .Where(l => l.StartsWith("WARNING:   ", StringComparison.Ordinal))
                .Select(l => l["WARNING:   ".Length..])
                .ToList();
            return new GoldenPatchResult
            {
                OutputDirectory = settings.OutputDirectory,
                Outcome = outcome,
                PatchedTargets = patchedTargets,
                InvalidSelections = invalid,
                Log = log,
            };
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
