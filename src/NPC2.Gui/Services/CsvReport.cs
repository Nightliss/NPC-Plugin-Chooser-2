using System.Text;
using NPC2.Core.Services;
using NPC2.Core.Services.Logging;
using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Services;

internal static class CsvReport
{
    private static readonly IReadOnlyList<FileTypeFilter> Filters =
        [new FileTypeFilter("CSV files", ["*.csv"]), FileTypeFilter.AllFiles];

    public static async Task SaveAsync(IFilePickerService picker, IDialogService dialogs, string title,
        string suggestedName, IEnumerable<string> headers, IEnumerable<IEnumerable<string?>> rows)
    {
        string? path = await picker.SaveFileAsync(title, Filters, suggestedFileName: suggestedName, defaultExtension: "csv");
        if (path == null)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(CsvField.Escape)));
        foreach (IEnumerable<string?> row in rows)
        {
            sb.AppendLine(string.Join(",", row.Select(CsvField.Escape)));
        }

        try
        {
            await OutputFiles.WriteAllTextAsync(path, sb.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await dialogs.ShowErrorAsync($"Could not save {path}: {ex.Message}", title);
        }
    }
}
