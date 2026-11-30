using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public class FullScreenImageViewModel : ReactiveObject
{
    [Reactive] public string? ImagePath { get; private set; }
    [Reactive] public IImage? MugshotSource { get; private set; }

    public FullScreenImageViewModel(string imagePath)
    {
        ImagePath = imagePath;
    }

    /// <summary>The creator owns and disposes <paramref name="source"/>.</summary>
    public FullScreenImageViewModel(IImage source)
    {
        MugshotSource = source;
    }
}
