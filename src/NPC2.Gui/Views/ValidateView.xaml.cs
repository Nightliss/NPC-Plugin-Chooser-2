using NPC2.Gui.ViewModels;
using ReactiveUI;
using Splat;

namespace NPC2.Gui.Views
{
    public partial class ValidateView : ReactiveUserControl<ValidateViewModel>
    {
        public ValidateView()
        {
            InitializeComponent();

            // Resolve the singleton VM when hosted through ViewModelViewHost (which
            // instantiates the view via the Splat factory with no DataContext set) —
            // same pattern as the other tab views.
            if (this.DataContext == null)
            {
                ViewModel = Locator.Current.GetService<ValidateViewModel>();
                DataContext = ViewModel;
            }
        }
    }
}
