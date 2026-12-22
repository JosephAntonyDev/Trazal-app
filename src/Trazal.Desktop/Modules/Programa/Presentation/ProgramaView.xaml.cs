using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.Programa.Presentation
{
    public partial class ProgramaView : UserControl
    {
        private readonly TimelineColumns plan;

        public ProgramaView()
        {
            InitializeComponent();
            plan = new TimelineColumns(PlanGrid, 68, "dd-MMM", 80, 1);
            var progress = new TimelineColumns(ProgressGrid, 68, "dd-MMM", 60, 2);
            // Solo se crean los días de la tabla que se ve.
            ViewModelWatcher.Watch<ProgramViewModel>(this,
                view => (view.IsProgress ? progress : plan).Show(view.TimelineDays),
                nameof(ProgramViewModel.TimelineDays));
        }

        private void ShowDates_Click(object sender, RoutedEventArgs e)
        {
            if (!((DataContext as ProgramViewModel)?.Selected is ProgramRow row)) return;
            PlanGrid.ScrollIntoView(row);
            plan.ScrollTo(row.FirstDay);
            PlanGrid.BringIntoView();
        }

        private void Help_Click(object sender, RoutedEventArgs e)
            => HelpPopover.Show(sender);
    }
}
