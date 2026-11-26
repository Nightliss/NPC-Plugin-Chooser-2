using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Cli;

public static class PatchCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (!CommonOptions.TryParse(args, out PatchOptions options, out int exitCode))
        {
            return exitCode;
        }

        Settings? settings = CliSettings.TryLoad(options.SettingsPath, "patch", out string settingsPath);
        if (settings == null)
        {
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

        using var cli = CliEnvironment.Open(settings, options, settingsPath, ResolveOutputModFolder(settings),
            $"Output: {settings.OutputDirectory}");
        if (cli == null)
        {
            return Cli.ExitFailure;
        }

        ConsolePatchHost host = cli.Host;
        using IContainer container = CliComposition.Build(settings, cli.Environment, host);
        PatchRunService service = container.Resolve<PatchRunService>();
        service.ConnectToUILogger(host.Log, host.UpdateProgress, host.ResetProgress, () => { });

        try
        {
            PatchRunOutcome outcome = await service.RunAsync(options.Group ?? Patcher.AllNpcsGroup, host, cli.Token);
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
