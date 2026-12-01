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
        if (!TryResolve(host, options.LoadOrderFile, settings.AmethystPluginsPath, "-l", nameof(Settings.AmethystPluginsPath), SetupValidators.PluginsFile, out string? loadOrderFile) ||
            !TryResolve(host, options.SkyrimIniFile, settings.SkyrimIniPath, "--ini", nameof(Settings.SkyrimIniPath), ini => SetupValidators.SkyrimIni(ini, settings.SkyrimRelease), out string? skyrimIni))
        {
            return null;
        }

        var environment = new EnvironmentStateProvider { LoadOrderFileOverride = loadOrderFile, SkyrimIniOverride = skyrimIni };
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
        if (environment.ArchiveListWarning.Length > 0)
        {
            host.Log((environment.ArchiveListBlocker != null ? "WARNING: " : string.Empty) + environment.ArchiveListWarning, forceLog: true);
        }

        return new CliEnvironment(host, environment);
    }

    private static bool TryResolve(ConsolePatchHost host, string? explicitPath, string settingValue, string option, string setting,
        Func<string?, List<SetupFinding>> validate, out string? resolved)
    {
        resolved = EnvironmentStateProvider.ResolveAbsolute(explicitPath, settingValue);
        if (validate(resolved).FirstOrDefault(f => f.Severity == SetupSeverity.Error) is not { } error)
        {
            return true;
        }

        host.Log($"ERROR: {error.Message} (from {(string.IsNullOrWhiteSpace(explicitPath) ? "Settings.json " + setting : option)})", true);
        return false;
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= _onCancel;
        _cts.Dispose();
        Environment.Dispose();
    }
}
