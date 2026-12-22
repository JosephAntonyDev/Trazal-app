using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.Programa.Presentation
{
    public partial class ProgramaView : UserControl
    {
        public ProgramaView()
        {
            InitializeComponent();
            var plan = new TimelineColumns(PlanGrid, 68, "dd-MMM");
            var progress = new TimelineColumns(ProgressGrid, 68, "dd-MMM");
            // Solo se crean los días de la tabla que se ve.
            ViewModelWatcher.Watch<ProgramViewModel>(this,
                view => (view.IsProgress ? progress : plan).Show(view.TimelineDays),
                nameof(ProgramViewModel.TimelineDays));
        }

        private void Help_Click(object sender, RoutedEventArgs e)
            => HelpPopover.Show(sender);
    }
}
