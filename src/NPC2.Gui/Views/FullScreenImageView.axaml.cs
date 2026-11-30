using Avalonia.Input;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class FullScreenImageView : ReactiveWindow<FullScreenImageViewModel>
{
    public FullScreenImageView()
    {
        InitializeComponent();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e) => ViewModel?.Close();
}
