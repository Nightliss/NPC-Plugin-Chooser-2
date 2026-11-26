using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using System.Windows.Media; // Add this using directive

namespace NPC2.Gui.ViewModels;

public class FullScreenImageViewModel : ReactiveObject
{
    [Reactive] public string? ImagePath { get; private set; }
    [Reactive] public ImageSource? MugshotSource { get; private set; } // Add this property

    public FullScreenImageViewModel(string imagePath)
    {
        ImagePath = imagePath;
    }

    // Add this new constructor overload for in-memory images
    public FullScreenImageViewModel(ImageSource source)
    {
        MugshotSource = source;
    }
}