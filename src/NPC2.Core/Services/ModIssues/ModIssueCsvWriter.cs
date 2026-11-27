using NPC2.Core.Models;
using NPC2.Core.Services.Logging;

namespace NPC2.Core.Services.ModIssues;

public static class ModIssueCsvWriter
{
    // New columns go at the END so spreadsheets and pivots built on the original schema keep working.
    public const string Header =
        "Mod,Category,IssueType,NpcFormKey,NpcName,AffectedPath,Shape,Nif,Referencer,Detail,Severity,ProvidedBy,Ignored,RecordPlugin,CleanSiblingPlugins";

    public static void Write(
        TextWriter writer,
        IReadOnlyDictionary<string, ModIssueScanResult> results,
        Func<string, ModIssue, bool> isIgnored,
        bool includeIgnored)
    {
        writer.WriteLine(Header);
        foreach ((string modName, ModIssueScanResult result) in results.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            foreach (ModIssue issue in result.Issues)
            {
                bool ignored = isIgnored(modName, issue);
                if (ignored && !includeIgnored)
                {
                    continue;
                }

                writer.WriteLine(string.Join(",", new[]
                {
                    CsvField.Escape(modName),
                    issue.IsOutfitIssue ? "Outfit" : "NPC",
                    CsvField.Escape(ModIssueTypeNames.GetDisplayName(issue.Type)),
                    CsvField.Escape(issue.NpcFormKey.IsNull ? "" : issue.NpcFormKey.ToString()),
                    CsvField.Escape(issue.NpcDisplayName ?? ""),
                    CsvField.Escape(issue.AffectedPath),
                    CsvField.Escape(issue.ShapeName ?? ""),
                    CsvField.Escape(issue.NifPath ?? ""),
                    CsvField.Escape(issue.ReferencingRecord ?? ""),
                    CsvField.Escape(issue.Detail ?? ""),
                    issue.Severity.ToString(),
                    CsvField.Escape(issue.SourceModName ?? ""),
                    ignored ? "yes" : "",
                    CsvField.Escape(issue.RecordPluginName ?? ""),
                    CsvField.Escape(issue.CleanSiblingPlugins is { Count: > 0 }
                        ? string.Join("; ", issue.CleanSiblingPlugins)
                        : ""),
                }));
            }
        }
    }
}
