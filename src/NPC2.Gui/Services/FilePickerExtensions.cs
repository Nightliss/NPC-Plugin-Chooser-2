using NPC2.Core.Services;
using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Services;

public static class FilePickerExtensions
{
    public static Task<string?> PickTxtAsync(this IFilePickerService picker, string title, string fileName, string? current)
    {
        string? initialDirectory = !string.IsNullOrWhiteSpace(current) && UserRoots.FileExists(current)
            ? Path.GetDirectoryName(current)
            : null;

        return picker.OpenFileAsync(title,
            new[] { new FileTypeFilter($"Text files ({fileName})", new[] { fileName }), FileTypeFilter.AllFiles },
            initialDirectory);
    }
}
