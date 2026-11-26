using NPC2.Gui.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System;

namespace NPC2.Gui.Views
{
    /// <summary>
    /// Interaction logic for OverrideRootSelectorWindow.xaml
    /// </summary>
    public partial class OverrideRootSelectorWindow : ReactiveWindow<OverrideRootSelectorViewModel>
    {
        public OverrideRootSelectorWindow()
        {
            InitializeComponent();

            this.WhenActivated((CompositeDisposable d) =>
            {
                if (this.ViewModel == null) return;

                ViewModel.RequestClose += this.Close;
                Disposable.Create(() => this.ViewModel.RequestClose -= this.Close).DisposeWith(d);
            });
        }
    }
}
