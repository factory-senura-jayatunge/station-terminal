using System.Windows;

namespace StationTerminal.Terminal
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            // Barcode scanners type into the focused field and press Enter.
            Loaded += (sender, e) => ScanBox.Focus();
            IsVisibleChanged += (sender, e) => ScanBox.Focus();
        }
    }
}
