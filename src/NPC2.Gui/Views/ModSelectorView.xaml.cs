using NPC2.Gui.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables; // For WhenActivated

namespace NPC2.Gui.Views
{
    /// <summary>
    /// Interaction logic for ModSelectorView.xaml
    /// </summary>
    public partial class ModSelectorView : ReactiveUserControl<ModSelectorViewModel>
    {
        public ModSelectorView()
        {
            InitializeComponent();

            this.WhenActivated(disposables =>
            {
                // No specific bindings needed here typically, as ItemsSource and ItemTemplate bindings
                // are handled in XAML. Add view-specific logic if required.
            });
        }
    }
}