using Avalonia.Media;
using Avalonia.Media.Imaging;
using NPC2.Core.Services.Ui;
using ReactiveUI;

namespace NPC2.Gui.ViewModels;

public sealed class ScrollableMessageBoxViewModel : ReactiveObject, IDialogViewModel
{
    public ScrollableMessageBoxViewModel(string message, string title, DialogIcon icon = DialogIcon.None, string? imagePath = null,
        string primaryText = "OK", string? secondaryText = null, bool showCancel = false)
    {
        Message = message;
        Title = title;
        PrimaryText = primaryText;
        SecondaryText = secondaryText;
        ShowCancel = showCancel;
        (IconGlyph, IconBrush) = icon switch
        {
            DialogIcon.Information => ("i", Brushes.SteelBlue),
            DialogIcon.Warning => ("!", Brushes.Goldenrod),
            DialogIcon.Error => ("x", Brushes.Firebrick),
            DialogIcon.Question => ("?", Brushes.SteelBlue),
            _ => ((string?)null, (IBrush?)null),
        };

        if (!string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
        {
            Image = new Bitmap(imagePath);
        }
    }

    public string Message { get; }

    public string Title { get; }

    public string? IconGlyph { get; }

    public IBrush? IconBrush { get; }

    public Bitmap? Image { get; }

    public string PrimaryText { get; }

    public string? SecondaryText { get; }

    public bool ShowCancel { get; }

    public bool? Result { get; private set; }

    public bool Confirmed => Result == true;

    public event Action? RequestClose;

    public void Choose(bool? result)
    {
        Result = result;
        RequestClose?.Invoke();
    }
}
