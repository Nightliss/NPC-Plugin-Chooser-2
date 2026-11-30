using NPC2.Core.Models;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Views;

namespace NPC2.Gui.Services;

public sealed class ColorPickerService(IUiThread ui) : IColorPickerService
{
    public async Task<RgbaColor?> PickColorAsync(RgbaColor initial)
    {
        return await await ui.InvokeAsync(async () =>
        {
            var window = new ColorPickerWindow { Initial = initial.ToAvalonia() };
            await WindowOwner.ShowDialogAsync(window, WindowOwner.Active(window));

            return window.PickedColor?.ToRgba();
        });
    }
}
