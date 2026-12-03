using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.Programa.Presentation
{
    public sealed class ProgramaRow
    {
        public Concept Concept { get; set; }
        public Work Work { get; set; }
        public List<PlannedDay> Days { get; set; }

        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Unit => Concept.Unit;
        public string WorkTitle => Work.Title;

        public decimal PlannedQuantityOn(DateTime date)
            => Days.Where(day => day.Date.Date == date.Date).Sum(day => day.Quantity);
    }

    public sealed class ProgramDateColumn
    {
        public DateTime Date { get; set; }
        public string Header => Date.ToString("dd-MMM", CultureInfo.GetCultureInfo("es-MX"));
    }

    public sealed class ProgramaViewModel : Observable
    {
        private readonly LocalStore store;

        private string search = "";
        private string workFilter = "Todas las obras";
        private List<ProgramaRow> allRows = new List<ProgramaRow>();
        private string timelineMessage = "Agrega obras para ver el calendario de programa.";

        public ObservableCollection<ProgramaRow> Items { get; } = new ObservableCollection<ProgramaRow>();
        public List<ProgramDateColumn> TimelineDays { get; private set; } = new List<ProgramDateColumn>();

        public string[] WorkTitles { get; private set; } = new[] { "Todas las obras" };
        public string WorkFilter
        {
            get => workFilter;
            set
            {
                if (Set(ref workFilter, value))
                {
                    RebuildTimelineDays();
                    Filter();
                }
            }
        }
        public string Search     { get => search;     set { if (Set(ref search,     value)) Filter(); } }

        public string Count => Items.Count + (Items.Count == 1 ? " concepto" : " conceptos");
        public bool   Empty => Items.Count == 0;
        public bool CalendarUnavailable => Items.Count > 0 && TimelineDays.Count == 0;
        public string TimelineMessage { get => timelineMessage; private set => Set(ref timelineMessage, value); }

        public ICommand Refresh { get; }

        public ProgramaViewModel(LocalStore store)
        {
            this.store = store;
            Refresh = new ActionCommand(_ => Reload());
            Reload();
        }

        public void Reload()
        {
            allRows.Clear();
            var works = store.GetWorks();
            WorkTitles = new[] { "Todas las obras" }.Concat(works.Select(w => w.Title)).ToArray();
            Notify(nameof(WorkTitles));

            if (workFilter != "Todas las obras" && !WorkTitles.Contains(workFilter))
                workFilter = "Todas las obras";

            foreach (var w in works)
            {
                var concepts = store.GetConcepts(w.Id);
                var plan     = store.GetPlan(w.Id);

                foreach (var c in concepts)
                {
                    var days = plan.Where(d => d.ConceptId == c.Id).ToList();
                    allRows.Add(new ProgramaRow
                    {
                        Concept     = c,
                        Work        = w,
                        Days        = days
                    });
                }
            }

            RebuildTimelineDays();
            Filter();
        }

        private void RebuildTimelineDays()
        {
            var selectedWorks = workFilter == "Todas las obras"
                ? allRows.Select(row => row.Work).Distinct().ToList()
                : allRows.Where(row => row.WorkTitle == workFilter).Select(row => row.Work).Distinct().ToList();

            if (selectedWorks.Count == 0)
            {
                TimelineDays = new List<ProgramDateColumn>();
                Notify(nameof(TimelineDays));
                Notify(nameof(CalendarUnavailable));
                TimelineMessage = "Agrega conceptos a una obra para ver su calendario de programa.";
                return;
            }

            var start = selectedWorks.Min(work => work.StartDate.Date);
            var end = selectedWorks.Max(work => work.EndDate.Date);
            var count = (end - start).Days + 1;
            if (count > 3660)
            {
                TimelineDays = new List<ProgramDateColumn>();
                Notify(nameof(TimelineDays));
                Notify(nameof(CalendarUnavailable));
                TimelineMessage = "El calendario combinado supera 10 años. Filtra por una sola obra para ver sus fechas.";
                return;
            }

            TimelineDays = Enumerable.Range(0, count)
                .Select(offset => new ProgramDateColumn { Date = start.AddDays(offset) })
                .ToList();
            Notify(nameof(TimelineDays));
            Notify(nameof(CalendarUnavailable));
            TimelineMessage = "";
        }

        private void Filter()
        {
            Items.Clear();
            var cmp = CultureInfo.GetCultureInfo("es-MX").CompareInfo;
            foreach (var row in allRows)
            {
                if (workFilter != "Todas las obras" && row.WorkTitle != workFilter) continue;
                if (!string.IsNullOrEmpty(search) &&
                    cmp.IndexOf(row.Code + " " + row.Description, search,
                        CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) < 0) continue;
                Items.Add(row);
            }
            Notify(nameof(Count));
            Notify(nameof(Empty));
            Notify(nameof(CalendarUnavailable));
        }
    }
}
