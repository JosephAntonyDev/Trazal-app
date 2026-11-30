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
        {
            var button = sender as Button;
            if (button == null) return;
            var tip = button.ToolTip as ToolTip;
            if (tip == null)
            {
                tip = new ToolTip
                {
                    Content = button.ToolTip is string text ? new TextBlock { Text = text } : button.ToolTip
                };
                button.ToolTip = tip;
            }
            tip.PlacementTarget = button;
            tip.StaysOpen = false;
            tip.IsOpen = true;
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
