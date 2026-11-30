using Avalonia.Input;
using NPC2.Gui.ViewModels;
using ReactiveUI.Avalonia;

namespace NPC2.Gui.Views;

public partial class KeywordSelectionWindow : ReactiveWindow<KeywordSelectionViewModel>
{
    public KeywordSelectionWindow()
    {
        InitializeComponent();
        OtherKeywordsList.DoubleTapped += OnOtherKeywordDoubleTapped;
    }

    private void OnOtherKeywordDoubleTapped(object? sender, TappedEventArgs e) =>
        ViewModel?.AddFromOthersCommand.Execute().Subscribe();
}
