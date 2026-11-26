using System.Windows;

namespace NPC2.Gui.Views
{
    public partial class MasterAnalysisResultsWindow : Window
    {
        public MasterAnalysisResultsWindow()
        {
            InitializeComponent();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
