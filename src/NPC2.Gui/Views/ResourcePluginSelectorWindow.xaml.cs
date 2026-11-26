using NPC2.Gui.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent; // Required for CompositeDisposable and DisposeWith
using System;

namespace NPC2.Gui.Views
{
    /// <summary>
    /// Interaction logic for ResourcePluginSelectorWindow.xaml
    /// </summary>
    public partial class ResourcePluginSelectorWindow : ReactiveWindow<ResourcePluginSelectorViewModel>
    {
        public ResourcePluginSelectorWindow()
        {
            InitializeComponent();

            this.WhenActivated((CompositeDisposable d) =>
            {
                if (this.ViewModel == null) return;

                // Subscribe to the ViewModel's request to close the window.
                ViewModel.RequestClose += this.Close;
                
                // Ensure the subscription is cleaned up when the view is deactivated.
                Disposable.Create(() => this.ViewModel.RequestClose -= this.Close).DisposeWith(d);
            });
        }
    }
}