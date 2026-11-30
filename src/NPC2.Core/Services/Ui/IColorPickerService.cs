using NPC2.Core.Models;

namespace NPC2.Core.Services.Ui;

public interface IColorPickerService
{
    Task<RgbaColor?> PickColorAsync(RgbaColor initial);
}
