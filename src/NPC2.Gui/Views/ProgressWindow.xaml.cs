using System.Windows;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Views
{
    public partial class ProgressWindow : Window
    {
        public ProgressWindow()
        {
            InitializeComponent();
        }

        public VM_ProgressWindow? ViewModel
        {
            get => DataContext as VM_ProgressWindow;
            set => DataContext = value;
        }
    }
}