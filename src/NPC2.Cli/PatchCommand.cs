using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Cli;

public static class PatchCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        string? parseError = PatchOptions.TryParse(args, out PatchOptions? options);
        if (options.ShowHelp)
        {
            Console.Out.WriteLine(PatchOptions.Help);
            return Cli.ExitOk;
        }
        if (parseError != null)
        {
            Console.Error.WriteLine($"ERROR: {parseError}");
            Console.Error.WriteLine("Run 'NPC2.Cli patch --help' for the options.");
            return Cli.ExitUsage;
        }

        string settingsPath = options.SettingsPath ?? Path.Combine(AppContext.BaseDirectory, "Settings.json");
        if (!File.Exists(settingsPath))
        {
            Console.Error.WriteLine($"ERROR: settings file not found: {settingsPath}");
            return Cli.ExitFailure;
        }

        FormKeyTypeConverter.Register();
        var notifier = new RecordingUserNotifier();
        UserNotification.Current = notifier;
        Settings settings = SettingsLoader.Load(Path.GetFullPath(settingsPath), out _);
        if (notifier.Count > 0)
        {
            Console.Error.WriteLine($"ERROR: could not load {settingsPath}; refusing to patch with default settings.");
            return Cli.ExitFailure;
        }
        if (options.DataFolder != null)
        {
            settings.SkyrimGamePath = Path.GetFullPath(options.DataFolder);
        }

        if (options.OutputDirectory != null)
        {
            settings.OutputDirectory = Path.GetFullPath(options.OutputDirectory);
        }

        if (options.Release != null)
        {
            settings.SkyrimRelease = options.Release.Value;
        }

        List<UnusablePath> blocking = NeededUnusablePaths(settings);
        if (blocking.Count > 0)
        {
            foreach (UnusablePath p in blocking)
            {
                Console.Error.WriteLine($"ERROR: {SettingsPathCheck.Describe(p)}");
            }

            Console.Error.WriteLine($"ERROR: fix the setting(s) above in {settingsPath} ({blocking.Count} unusable path(s) the patch needs).");
            return Cli.ExitFailure;
        }

        if (string.IsNullOrWhiteSpace(settings.OutputPluginName))
        {
            settings.OutputPluginName = EnvironmentStateProvider.DefaultPluginName;
        }

        var host = new ConsolePatchHost(options.Verbose || settings.LogVerbose, options.Strict);
        var environment = new EnvironmentStateProvider
        {
            LoadOrderFileOverride = options.LoadOrderFile == null ? null : Path.GetFullPath(options.LoadOrderFile)
        };
        environment.SetEnvironmentTarget(
            settings.SkyrimRelease, settings.SkyrimGamePath, settings.OutputPluginName,
            ResolveOutputModFolder(settings));

        host.Log($"Settings: {settingsPath}", forceLog: true);
        host.Log($"Data folder: {settings.SkyrimGamePath}", forceLog: true);
        host.Log($"Output: {settings.OutputDirectory}", forceLog: true);
        environment.UpdateEnvironment();
        if (environment.Status != EnvironmentStateProvider.EnvironmentStatus.Valid)
        {
            host.Log($"ERROR: the game environment is not valid (status {environment.Status}). {environment.EnvironmentBuilderError}", true);
            return Cli.ExitFailure;
        }
        host.Log($"Load order: {environment.NumActivePlugins} active of {environment.NumPlugins} plugins from {environment.LoadOrderFilePath}", forceLog: true);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        using IContainer container = CliComposition.Build(settings, environment, host);
        PatchRunService service = container.Resolve<PatchRunService>();
        service.ConnectToUILogger(host.Log, host.UpdateProgress, host.ResetProgress, () => { });

        try
        {
            PatchRunOutcome outcome = await service.RunAsync(options.Group ?? Patcher.AllNpcsGroup, host, cts.Token);
            host.Log($"Result: {outcome}, {host.ErrorCount} error(s), {host.WarningCount} warning(s).", forceLog: true);
            return outcome == PatchRunOutcome.Completed && host.ErrorCount == 0 ? Cli.ExitOk : Cli.ExitFailure;
        }
        catch (OperationCanceledException)
        {
            host.Log("Patching was cancelled.", forceLog: true);
            return Cli.ExitCancelled;
        }
        catch (Exception ex)
        {
            host.Log($"ERROR: {ex.GetType().Name} - {ExceptionLogger.GetExceptionStack(ex)}", true);
            host.Log("ERROR: Patching failed.", true);
            return Cli.ExitFailure;
        }
    }

    private static List<UnusablePath> NeededUnusablePaths(Settings settings)
    {
        var selectedMods = settings.SelectedAppearanceMods.Values.Select(v => v.ModName).ToHashSet();
        return SettingsPathCheck.Find(settings).Where(p => !p.Hint && (
            p.Setting is nameof(Settings.SkyrimGamePath) or nameof(Settings.OutputDirectory)
            || (p.Setting == nameof(Settings.ModsFolder) && !Path.IsPathRooted(settings.OutputDirectory))
            || selectedMods.Any(m => p.Setting == $"ModSettings[{m}].{nameof(ModSetting.CorrespondingFolderPaths)}"))).ToList();
    }

    private static string? ResolveOutputModFolder(Settings settings)
    {
        string outDir = settings.OutputDirectory;
        if (string.IsNullOrWhiteSpace(outDir))
        {
            return null;
        }

        return Path.IsPathRooted(outDir) ? outDir : Path.Combine(settings.ModsFolder ?? string.Empty, outDir);
    }
}
