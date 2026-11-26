using NPC2.Gui.ViewModels;
using ReactiveUI;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Windows;
using System.Windows.Input; // For MouseButtonEventArgs

namespace NPC2.Gui.Views
{
    /// <summary>
    /// Interaction logic for FullScreenImageView.xaml
    /// </summary>
    public partial class FullScreenImageView : ReactiveWindow<FullScreenImageViewModel>
    {
        public FullScreenImageView()
        {
            InitializeComponent();
            this.WhenActivated(d =>
            {
                // ViewModel should be set by the caller (NpcsMenuMugshotViewModel)
                this.OneWayBind(ViewModel, vm => vm.ImagePath, v => v.FullScreenImage.Source).DisposeWith(d);
                // You might want to bind MaxWidth/MaxHeight for very large images,
                // though Stretch="Uniform" handles most cases visually.
            });
        }

        // Close window on click anywhere
        private void CloseOnClick(object sender, MouseButtonEventArgs e)
        {
            this.Close();
        }
    }
}
// Add x:Name="FullScreenImage" to the Image tag if binding from code-behind