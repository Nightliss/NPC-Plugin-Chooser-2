using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.ModIssues;

namespace NPC2.Cli;

public static class IssuesCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (!CommonOptions.TryParse(args, out IssuesOptions options, out int exitCode))
        {
            return exitCode;
        }

        Settings? settings = CliSettings.TryLoad(options.SettingsPath, "issues", out string settingsPath);
        if (settings == null)
        {
            return Cli.ExitFailure;
        }

        CliSettings.ApplyOverrides(settings, options);
        using var cli = CliEnvironment.Open(settings, options, settingsPath, null);
        if (cli == null)
        {
            return Cli.ExitFailure;
        }

        ConsolePatchHost host = cli.Host;
        Dictionary<string, List<ModIssueIgnoreEntry>> ignoreLookup = ModIssueIgnoreEntry.BuildLookup(settings.ModIssuesIgnored);
        bool IsIgnored(string mod, ModIssue issue) => ModIssueIgnoreEntry.IsIgnored(ignoreLookup, mod, issue);
        string cachePath = Path.Combine(Path.GetTempPath(), $"ModIssuesCache-{Guid.NewGuid():N}.json");
        try
        {
            using IContainer container = CliComposition.Build(settings, cli.Environment, host, new ModIssuesCache(cachePath));
            ModIssueScanner scanner = container.Resolve<ModIssueScanner>();
            var targets = settings.ModSettings
                .Where(ModIssueScanner.IsEligible)
                .OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(m => new ModIssueScanner.ModScanTarget(m, null))
                .ToList();
            host.Log($"Scanning {targets.Count} mod(s).", forceLog: true);

            Dictionary<string, ModIssueScanResult> results;
            try
            {
                results = await scanner.RunAsync(targets, ignoreCache: true, new Progress<ModIssueScanner.ProgressInfo>(), cli.Token);
            }
            catch (OperationCanceledException)
            {
                host.Log("Scan was cancelled; no CSV was written.", forceLog: true);
                return Cli.ExitCancelled;
            }
            catch (Exception ex)
            {
                host.Log($"ERROR: {ex.GetType().Name} - {ExceptionLogger.GetExceptionStack(ex)}", true);
                return Cli.ExitFailure;
            }

            string output = Path.GetFullPath(options.OutputFile!);
            string temp = output + ".tmp";
            try
            {
                using (var writer = new StreamWriter(temp, append: false))
                {
                    ModIssueCsvWriter.Write(writer, results, IsIgnored, includeIgnored: false);
                }

                OutputFiles.Move(temp, output, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                OutputFiles.DeleteFile(temp);
                host.Log($"ERROR: cannot write {output}: {ex.Message}", true);
                return Cli.ExitFailure;
            }

            int total = 0;
            foreach (IGrouping<ModIssueType, ModIssue> group in results
                         .SelectMany(kv => kv.Value.Issues.Where(i => !IsIgnored(kv.Key, i)))
                         .GroupBy(i => i.Type).OrderBy(g => g.Key))
            {
                total += group.Count();
                host.Log($"  {ModIssueTypeNames.GetDisplayName(group.Key)}: {group.Count()}", forceLog: true);
            }

            host.Log($"Issues: {total} in total across {results.Count} mod(s), {host.ErrorCount} error(s), {host.WarningCount} warning(s). Wrote {output}.", forceLog: true);
            return host.ErrorCount > 0 || (options.Strict && host.WarningCount > 0) ? Cli.ExitFailure : Cli.ExitOk;
        }
        finally
        {
            OutputFiles.DeleteFile(cachePath);
        }
    }
}
