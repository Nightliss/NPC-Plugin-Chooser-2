using NPC2.Core.Services.Ui;

namespace NPC2.Gui.Services;

internal static class ClipboardServiceExtensions
{
    public static async Task TrySetTextAsync(this IClipboardService clipboard, string text)
    {
        try { await clipboard.SetTextAsync(text); }
        catch { /* clipboard can be transiently locked by another process; ignore */ }
    }
}
