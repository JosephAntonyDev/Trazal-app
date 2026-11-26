using System.Windows;
using System.Windows.Controls;
using Trazal.Desktop.Modules.FlujoEfectivo.Presentation;

namespace Trazal.Desktop.Modules.FlujoEfectivo.Presentation
{
    public partial class FlujoView : UserControl
    {
        public FlujoView()
        {
            InitializeComponent();
        }

        private ShellViewModel Shell
        {
            get { return DataContext as ShellViewModel ?? (Application.Current.MainWindow?.DataContext as ShellViewModel); }
        }

        private FlujoViewModel VM { get { return DataContext as FlujoViewModel; } }

        private void Help_Click(object sender, RoutedEventArgs e)
        {
            var shell = Application.Current.MainWindow?.DataContext as ShellViewModel;
            if (shell != null)
                shell.SetStatus("Flujo de efectivo: registra las entradas y pagos del proyecto para visualizar el disponible a la fecha de corte.");
        }

        private void EditMovement_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;
            var movement = btn.Tag as CashMovement;
            if (movement == null) return;

            var shell = Application.Current.MainWindow?.DataContext as ShellViewModel;
            var vm = DataContext as FlujoViewModel;
            if (shell != null && vm != null)
                shell.AddCashMovement(vm, movement);
        }
    }
}
