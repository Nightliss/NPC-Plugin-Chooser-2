using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace NPC2.Gui.ViewModels;

public class FullScreenImageViewModel : ReactiveObject, IDialogViewModel, IDisposable
{
    private readonly Bitmap? _ownedBitmap;

    public event Action? RequestClose;

    public bool Confirmed => false;

    public void Close() => RequestClose?.Invoke();

    [Reactive] public string? ImagePath { get; private set; }
    [Reactive] public IImage? MugshotSource { get; private set; }

    public FullScreenImageViewModel(string imagePath)
    {
        ImagePath = imagePath;
        if (File.Exists(imagePath))
        {
            try
            {
                _ownedBitmap = new Bitmap(imagePath);
                MugshotSource = _ownedBitmap;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"FullScreenImageViewModel: could not load '{imagePath}': {ExceptionLogger.GetExceptionStack(ex)}");
            }
        }
    }

    /// <summary>The creator owns and disposes <paramref name="source"/>.</summary>
    public FullScreenImageViewModel(IImage source)
    {
        MugshotSource = source;
    }

    private FullScreenImageViewModel(Bitmap owned)
    {
        _ownedBitmap = owned;
        MugshotSource = owned;
    }

    /// <summary>The view model owns <paramref name="owned"/>; disposing the view model disposes it, so the creator must not.</summary>
    public static FullScreenImageViewModel FromOwnedBitmap(Bitmap owned) => new(owned);

    public void Dispose()
    {
        _ownedBitmap?.Dispose();
        GC.SuppressFinalize(this);
    }
}
