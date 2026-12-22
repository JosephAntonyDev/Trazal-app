using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public partial class AvanceRealView : UserControl
    {
        // Días que se dejan a la vista antes del corte, para que se note qué pasó justo antes.
        private const int DaysBeforeCut = 4;
        private readonly TimelineColumns days;

        public AvanceRealView()
        {
            InitializeComponent();
            days = new TimelineColumns(TimelineGrid, 68, "dd-MMM", 80, 1);
            // El calendario se arma al abrir su pestaña; la vista inicial no lo necesita.
            ViewModelWatcher.Watch<AvanceRealViewModel>(this,
                view =>
                {
                    if (!view.IsCalendarTab) return;
                    days.Show(view.TimelineDays);
                    days.Mark(view.CutDate);
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ShowCut));
                },
                nameof(AvanceRealViewModel.TimelineDays), nameof(AvanceRealViewModel.IsCalendarTab), nameof(AvanceRealViewModel.CutDate));
        }

        private void ShowCut()
        {
            if (!(DataContext is AvanceRealViewModel view) || !view.IsCalendarTab || view.TimelineDays.Count == 0) return;
            DateTime first = view.TimelineDays[0].Date, last = view.TimelineDays.Last().Date;
            var cut = view.CutDate ?? DateTime.Today;
            var target = (cut > last ? last : cut).AddDays(-DaysBeforeCut);
            days.ScrollTo(target < first ? first : target);
        }

        private void ShowCut_Click(object sender, RoutedEventArgs e) => ShowCut();

        private void Help_Click(object sender, RoutedEventArgs e)
            => HelpPopover.Show(sender);
    }
}
