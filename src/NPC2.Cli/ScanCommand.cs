using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Cli;

public static class ScanCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (!CommonOptions.TryParse(args, out ScanOptions options, out int exitCode))
        {
            return exitCode;
        }

        Settings? settings = CliSettings.TryLoad(options.SettingsPath, "scan", out string settingsPath);
        if (settings == null)
        {
            return Cli.ExitFailure;
        }

        string storedGamePath = settings.SkyrimGamePath;
        Mutagen.Bethesda.Skyrim.SkyrimRelease storedRelease = settings.SkyrimRelease;
        if (options.DataFolder != null)
        {
            settings.SkyrimGamePath = Path.GetFullPath(options.DataFolder);
        }

        if (options.Release != null)
        {
            settings.SkyrimRelease = options.Release.Value;
        }

        var blocking = SettingsPathCheck.Find(settings)
            .Where(p => !p.Hint && p.Setting is nameof(Settings.SkyrimGamePath) or nameof(Settings.ModsFolder))
            .ToList();
        if (string.IsNullOrWhiteSpace(settings.ModsFolder))
        {
            Console.Error.WriteLine($"ERROR: ModsFolder is not set in {settingsPath}; there is nothing to scan.");
            return Cli.ExitFailure;
        }

        if (blocking.Count > 0)
        {
            foreach (UnusablePath p in blocking)
            {
                Console.Error.WriteLine($"ERROR: {SettingsPathCheck.Describe(p)}");
            }

            Console.Error.WriteLine($"ERROR: fix the setting(s) above in {settingsPath} ({blocking.Count} unusable path(s) the scan needs).");
            return Cli.ExitFailure;
        }

        using var cli = CliEnvironment.Open(settings, options, settingsPath, null, $"Mods folder: {settings.ModsFolder}");
        if (cli == null)
        {
            return Cli.ExitFailure;
        }

        ConsolePatchHost host = cli.Host;
        using IContainer container = CliComposition.Build(settings, cli.Environment, host);
        ModScanService service = container.Resolve<ModScanService>();
        var reporter = new ConsoleModScanReporter(host);

        ModScanResult result;
        try
        {
            result = await service.PopulateAsync(reporter, cli.Token);
        }
        catch (OperationCanceledException)
        {
            host.Log("Scan was cancelled; Settings.json was not changed.", forceLog: true);
            return Cli.ExitCancelled;
        }
        catch (Exception ex)
        {
            host.Log($"ERROR: {ex.GetType().Name} - {ExceptionLogger.GetExceptionStack(ex)}", true);
            host.Log("ERROR: Scan failed; Settings.json was not changed.", true);
            return Cli.ExitFailure;
        }

        reporter.FlushWarnings();
        foreach (string warning in result.Warnings)
        {
            host.Log($"WARNING: {warning}", forceLog: true);
        }

        LogGuestPrunes(host, result);

        int npcTotal = 0;
        foreach (ModScanEntry entry in result.Entries)
        {
            npcTotal += entry.NpcFormKeys.Count;
            host.Log($"  {entry.DisplayName}: {entry.NpcFormKeys.Count} NPC(s)");
        }

        host.Log($"Scan: {result.Entries.Count} mod(s), {npcTotal} NPC(s) in total, {result.Failures} failure(s), {host.ErrorCount} error(s), {host.WarningCount} warning(s).", forceLog: true);
        if (cli.Token.IsCancellationRequested)
        {
            host.Log("Scan was cancelled; Settings.json was not changed.", forceLog: true);
            return Cli.ExitCancelled;
        }

        if (result.Failures > 0 || host.ErrorCount > 0 || (options.Strict && host.WarningCount > 0))
        {
            host.Log("Settings.json was not changed.", forceLog: true);
            return Cli.ExitFailure;
        }

        service.SaveToSettings(result.Entries.Select(e => e.Setting).ToList());
        settings.SkyrimGamePath = storedGamePath;
        settings.SkyrimRelease = storedRelease;
        if (!CliSettings.Save(settings, settingsPath))
        {
            return Cli.ExitFailure;
        }

        host.Log($"Saved {settingsPath} (previous version kept as {settingsPath}.<timestamp>.bak).", forceLog: true);
        return Cli.ExitOk;
    }

    private static void LogGuestPrunes(ConsolePatchHost host, ModScanResult result)
    {
        foreach (GuestPrune prune in result.GuestPrunes)
        {
            string target = result.Entries
                .Select(e => e.NpcFormKeysToDisplayName.GetValueOrDefault(prune.Target))
                .FirstOrDefault(n => n != null) ?? "unknown NPC";
            host.Log($"WARNING: shared appearance of '{prune.DonorDisplay}' ({prune.Donor}) from '{prune.ModName}' pruned from NPC '{target}' ({prune.Target})"
                     + (prune.SelectionCleared ? "; its selection was cleared" : string.Empty), forceLog: true);
        }

        if (result.GuestPrunes.Count > 0)
        {
            int cleared = result.GuestPrunes.Count(p => p.SelectionCleared);
            host.Log($"WARNING: pruned {result.GuestPrunes.Count} stale GuestAppearances and cleared {cleared} SelectedAppearanceMods.", forceLog: true);
        }
    }
}
