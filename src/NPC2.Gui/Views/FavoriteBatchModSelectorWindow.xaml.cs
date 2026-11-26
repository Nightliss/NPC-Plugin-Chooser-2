using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using NPC2.Gui.ViewModels;
using ReactiveUI;

namespace NPC2.Gui.Views;

/// <summary>
/// Interaction logic for FavoriteBatchModSelectorWindow.xaml
/// </summary>
public partial class FavoriteBatchModSelectorWindow : ReactiveWindow<FavoriteBatchModSelectorViewModel>
{
    public FavoriteBatchModSelectorWindow()
    {
        InitializeComponent();

        this.WhenActivated((CompositeDisposable d) =>
        {
            if (ViewModel == null)
            {
                return;
            }

            ViewModel.RequestClose += Close;
            Disposable.Create(() => ViewModel.RequestClose -= Close).DisposeWith(d);
        });
    }
}
