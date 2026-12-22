using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.Importacion.Presentation
{
    public partial class WorkPackageView : UserControl
    {
        public WorkPackageView() => InitializeComponent();
        private void Help_Click(object sender, RoutedEventArgs e) => HelpPopover.Show(sender);
    }
}
