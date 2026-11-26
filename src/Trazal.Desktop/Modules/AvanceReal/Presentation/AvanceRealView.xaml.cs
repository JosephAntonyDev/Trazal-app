using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public partial class AvanceRealView : UserControl
    {
        public AvanceRealView()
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
    }
}
