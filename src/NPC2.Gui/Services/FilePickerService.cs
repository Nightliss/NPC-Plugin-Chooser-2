using Avalonia.Platform.Storage;
using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Services;

public sealed class FilePickerService(IUiThread ui) : IFilePickerService
{
    public async Task<string?> OpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null)
    {
        IReadOnlyList<IStorageFile> files = await ui.InvokeAsync(async () =>
        {
            IStorageProvider provider = Provider();
            return await provider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = ToAvalonia(filters),
                SuggestedStartLocation = await Folder(provider, initialDirectory),
            });
        }).Unwrap();
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> SaveFileAsync(string title, IReadOnlyList<FileTypeFilter> filters, string? initialDirectory = null,
        string? suggestedFileName = null, string? defaultExtension = null)
    {
        IStorageFile? file = await ui.InvokeAsync(async () =>
        {
            IStorageProvider provider = Provider();
            return await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedFileName,
                DefaultExtension = defaultExtension,
                FileTypeChoices = ToAvalonia(filters),
                SuggestedStartLocation = await Folder(provider, initialDirectory),
            });
        }).Unwrap();
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title, string? initialDirectory = null)
    {
        IReadOnlyList<string> folders = await PickFoldersCoreAsync(title, initialDirectory, false);
        return folders.Count > 0 ? folders[0] : null;
    }

    public Task<IReadOnlyList<string>> PickFoldersAsync(string title, string? initialDirectory = null) =>
        PickFoldersCoreAsync(title, initialDirectory, true);

    private async Task<IReadOnlyList<string>> PickFoldersCoreAsync(string title, string? initialDirectory, bool allowMultiple)
    {
        IReadOnlyList<IStorageFolder> folders = await ui.InvokeAsync(async () =>
        {
            IStorageProvider provider = Provider();
            return await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = allowMultiple,
                SuggestedStartLocation = await Folder(provider, initialDirectory),
            });
        }).Unwrap();
        return folders.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    private static IStorageProvider Provider() =>
        (WindowOwner.Active() ?? throw new InvalidOperationException("No window is open to host a file picker.")).StorageProvider;

    private static async Task<IStorageFolder?> Folder(IStorageProvider provider, string? directory) =>
        string.IsNullOrEmpty(directory) ? null : await provider.TryGetFolderFromPathAsync(directory);

    private static List<FilePickerFileType> ToAvalonia(IReadOnlyList<FileTypeFilter> filters) =>
        filters.Select(f => new FilePickerFileType(f.Name) { Patterns = f.Patterns }).ToList();
}
