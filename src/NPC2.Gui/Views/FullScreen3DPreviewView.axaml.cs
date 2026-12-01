using Avalonia.Controls;
using Avalonia.Input;
using NPC2.Core.Services.Ui;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class FullScreen3DPreviewView : ReactiveWindow<FullScreen3DPreviewViewModel>
{
    private bool _closeConfirmed;
    private bool _prompting;

    public FullScreen3DPreviewView()
    {
        InitializeComponent();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || ViewModel is not { } vm || !vm.RenderSettingsChanged()
            || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            return;
        }

        e.Cancel = true;
        if (_prompting)
        {
            return;
        }

        _prompting = true;
        _ = ConfirmAndCloseAsync(vm);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (PreviewControl.DataContext is InternalMugshotPreviewViewModel inner && !inner.RequestViewShutdown())
        {
            inner.Dispose();
        }

        base.OnClosed(e);
    }

    private async Task ConfirmAndCloseAsync(FullScreen3DPreviewViewModel vm)
    {
        var prompt = new ScrollableMessageBoxViewModel(
            "You changed render settings while previewing this NPC.\n\n" +
            "Save these changes as your global render defaults?\n\n" +
            "Yes — keep changes globally.\n" +
            "No — revert to the settings that were active before the preview opened.",
            "Save Render Changes?", DialogIcon.Question, null, "Yes", "No");
        var box = new ScrollableMessageBox { ViewModel = prompt };
        prompt.RequestClose += box.Close;
        await box.ShowDialog(this);
        if (prompt.Result != true)
        {
            vm.RevertRenderSettingsToSnapshot();
        }

        _closeConfirmed = true;
        _prompting = false;
        Close();
    }
}
