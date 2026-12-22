using System.Windows;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public partial class AvanceRealView : UserControl
    {
        public AvanceRealView()
        {
            InitializeComponent();
            var days = new TimelineColumns(TimelineGrid, 76, "dd-MMM-yy");
            // El calendario se arma al abrir su pestaña; la vista inicial no lo necesita.
            ViewModelWatcher.Watch<AvanceRealViewModel>(this,
                view => { if (view.IsCalendarTab) days.Show(view.TimelineDays); },
                nameof(AvanceRealViewModel.TimelineDays), nameof(AvanceRealViewModel.IsCalendarTab));
        }

        private void Help_Click(object sender, RoutedEventArgs e)
            => HelpPopover.Show(sender);
    }
}
