using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.FlujoEfectivo.Presentation
{
    public partial class FlujoView : UserControl
    {
        public FlujoView()
        {
            InitializeComponent();
        }

        private void Help_Click(object sender, RoutedEventArgs e)
            => HelpPopover.Show(sender);

    }
}
