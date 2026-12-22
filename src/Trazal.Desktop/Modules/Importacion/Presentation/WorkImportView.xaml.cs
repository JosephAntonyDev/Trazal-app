using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.Importacion.Presentation
{
    public partial class WorkImportView : UserControl
    {
        public WorkImportView() => InitializeComponent();

        private void Help_Click(object sender, RoutedEventArgs e) => HelpPopover.Show(sender);

        private void Files_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private async void Files_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            var page = DataContext as WorkImportViewModel;
            if (files == null || page == null) return;
            await page.LoadFiles(page.IsNewWork ? files : files.Take(1));
        }
    }
}
