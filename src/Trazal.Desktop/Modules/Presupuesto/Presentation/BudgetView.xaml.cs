using System.Collections.Generic;
using System.Windows.Controls;

namespace Trazal.Desktop.Modules.Presupuesto.Presentation
{
    public partial class BudgetView : UserControl
    {
        public BudgetView()
        {
            InitializeComponent();
            var days = new TimelineColumns(ConceptGrid, 68, "dd-MMM", 60, 3);
            ViewModelWatcher.Watch<BudgetViewModel>(this,
                view => days.Show(view.ShowTimeline ? view.TimelineDays : new List<TimelineDay>()),
                nameof(BudgetViewModel.TimelineDays), nameof(BudgetViewModel.ShowTimeline));
        }
    }
}
