using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.SetupValidation;

namespace NPC2.Cli;

internal sealed class CliEnvironment : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly ConsoleCancelEventHandler _onCancel;

    private CliEnvironment(ConsolePatchHost host, EnvironmentStateProvider environment)
    {
        Host = host;
        Environment = environment;
        _onCancel = (_, e) =>
        {
            e.Cancel = true;
            _cts.Cancel();
        };
        Console.CancelKeyPress += _onCancel;
    }

    public ConsolePatchHost Host { get; }

    public EnvironmentStateProvider Environment { get; }

    public CancellationToken Token => _cts.Token;

    /// <summary>Resolves the game environment and wires Ctrl+C; null (with the reason logged) when the environment is not valid.</summary>
    public static CliEnvironment? Open(Settings settings, CommonOptions options, string settingsPath, string? outputModFolder,
        params string[] extraLines)
    {
        var host = new ConsolePatchHost(options.Verbose || settings.LogVerbose, options.Strict);
        string? loadOrderFile = EnvironmentStateProvider.ResolveLoadOrderFile(options.LoadOrderFile, settings);
        if (loadOrderFile != null &&
            SetupValidators.PluginsFile(loadOrderFile).FirstOrDefault(f => f.Severity == SetupSeverity.Error) is { } missing)
        {
            string source = string.IsNullOrWhiteSpace(options.LoadOrderFile) ? "Settings.json AmethystPluginsPath" : "-l";
            host.Log($"ERROR: {missing.Message} (from {source})", true);
            return null;
        }

        var environment = new EnvironmentStateProvider { LoadOrderFileOverride = loadOrderFile };
        environment.SetEnvironmentTarget(settings.SkyrimRelease, settings.SkyrimGamePath,
            string.IsNullOrWhiteSpace(settings.OutputPluginName) ? EnvironmentStateProvider.DefaultPluginName : settings.OutputPluginName,
            outputModFolder);

        host.Log($"Settings: {settingsPath}", forceLog: true);
        host.Log($"Data folder: {settings.SkyrimGamePath}", forceLog: true);
        foreach (string line in extraLines)
        {
            host.Log(line, forceLog: true);
        }

        environment.UpdateEnvironment();
        if (environment.Status != EnvironmentStateProvider.EnvironmentStatus.Valid)
        {
            host.Log($"ERROR: the game environment is not valid (status {environment.Status}). {environment.EnvironmentBuilderError}", true);
            environment.Dispose();
            return null;
        }

        host.Log($"Load order: {environment.NumActivePlugins} active of {environment.NumPlugins} plugins from {environment.LoadOrderFilePath}", forceLog: true);
        return new CliEnvironment(host, environment);
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= _onCancel;
        _cts.Dispose();
        Environment.Dispose();
    }
}
