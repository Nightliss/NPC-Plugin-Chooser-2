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

        public ProgressWindowViewModel? ViewModel
        {
            get => DataContext as ProgressWindowViewModel;
            set => DataContext = value;
        }
    }
}