namespace NPC2.Core.Services.Ui;

public sealed record FileTypeFilter(string Name, IReadOnlyList<string> Patterns)
{
    public static readonly FileTypeFilter AllFiles = new("All files", new[] { "*" });
}

public interface IFilePickerService
{
    Task<string?> OpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null);

    Task<string?> SaveFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null, string? suggestedFileName = null, string? defaultExtension = null);

    Task<string?> PickFolderAsync(string title, string? initialDirectory = null);

    Task<IReadOnlyList<string>> PickFoldersAsync(string title, string? initialDirectory = null);
}
