using Avalonia.Controls;
using Avalonia.Input.Platform;
using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Services;

public sealed class ClipboardService(IUiThread ui) : IClipboardService
{
    public async Task SetTextAsync(string text)
    {
        IClipboard clipboard = await ui.InvokeAsync(() =>
            TopLevel.GetTopLevel(WindowOwner.Active())?.Clipboard
            ?? throw new InvalidOperationException("No window is open to host the clipboard."));
        await clipboard.SetTextAsync(text);
    }
}
