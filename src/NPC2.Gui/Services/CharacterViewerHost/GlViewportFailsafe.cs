using System.Diagnostics;
using NPC2.Core.Services.Ui;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Services.CharacterViewerHost;

public sealed class GlViewportFailsafe(Lazy<SettingsViewModel> settings, IDialogService dialogs, IUiThread ui)
{
    private int _reported;

    public bool HasReported => Volatile.Read(ref _reported) == 1;

    public void Report(string reason)
    {
        if (Interlocked.Exchange(ref _reported, 1) == 1)
        {
            return;
        }

        ui.Post(() => _ = ShowAsync(reason), UiPriority.Background);
    }

    private async Task ShowAsync(string reason)
    {
        try
        {
            SettingsViewModel vm = settings.Value;
            vm.EnableLiveTilesOnSelection = false;
            vm.InternalShowPreview = false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"GlViewportFailsafe: could not disable 3D viewports: {ex.Message}");
        }

        await dialogs.ShowWarningAsync(
            "N.P.C.2 could not start an interactive 3D view on this PC's graphics setup, so Live Tiles have been turned off.\n\n" +
            "Mugshot images and mugshot generation are not affected. Interactive 3D previews will likely fail the same way.\n\n" +
            $"Details: {reason}",
            "3D View Unavailable");
    }
}
