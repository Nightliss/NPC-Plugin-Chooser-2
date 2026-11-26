using System.Windows.Media;

namespace NPC2.Gui.ViewModels;

public interface IHasMugshotImage
{
    ImageSource? MugshotSource { get; set; }
    // Displayed size, affected by ImagePacker and zoom
    double ImageWidth { get; set; }
    double ImageHeight { get; set; }

    // Original dimensions of the bitmap in pixels
    int OriginalPixelWidth { get; set; }
    int OriginalPixelHeight { get; set; }

    // Original dimensions of the image in Device Independent Pixels (DIPs)
    // These are calculated considering the image's DPI.
    double OriginalDipWidth { get; set; }
    double OriginalDipHeight { get; set; }
    double OriginalDipDiagonal { get; set; } // Calculated from OriginalDipWidth and OriginalDipHeight

    bool HasMugshot { get; }
    bool IsVisible { get; } // This should be controlled by NpcSelectionBarViewModel/ModsViewModel
    string ImagePath { get; set; }
}
