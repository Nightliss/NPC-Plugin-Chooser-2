using System.Windows;

namespace NPC2.Gui.Views
{
    public partial class ValidationResultsWindow : Window
    {
        public ValidationResultsWindow()
        {
            InitializeComponent();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
