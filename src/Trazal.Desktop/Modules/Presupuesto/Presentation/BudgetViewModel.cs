using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop.Modules.Presupuesto.Presentation
{
    public sealed class BudgetDateColumn
    {
        public DateTime Date { get; set; }
        public string Header => Date.ToString("dd-MMM", CultureInfo.GetCultureInfo("es-MX"));
    }

    public sealed class BudgetConcept
    {
        public Concept Concept { get; set; }
        public Work Work { get; set; }
        public HashSet<DateTime> RecordedProgressDates { get; set; } = new HashSet<DateTime>();
        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Quantity => Concept.Quantity.ToString("#,##0.####", CultureInfo.GetCultureInfo("es-MX"));
        public string Unit => Concept.Unit;
        public string UnitPrice => Concept.UnitPrice == Math.Round(Concept.UnitPrice, 2)
            ? Concept.UnitPrice.ToString("C2", CultureInfo.GetCultureInfo("es-MX"))
            : Concept.UnitPrice.ToString("C4", CultureInfo.GetCultureInfo("es-MX"));
        public string Amount => ShellViewModel.Money(Concept.Amount);
        public string PlannedPeriod => Concept.PlannedStartDate.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("es-MX")) + " – " + Concept.PlannedEndDate.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("es-MX"));
        public string WorkTitle => Work.Title;
        public ICommand Edit { get; set; }

        public TimelineCellState TimelineState(DateTime date)
        {
            if (Work == null || date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date)
                return TimelineCellState.OutsideWork;
            return RecordedProgressDates.Contains(date.Date) ? TimelineCellState.ProgressRecorded : TimelineCellState.NoProgress;
        }
    }

    public sealed class BudgetWorkOption
    {
        public string WorkId => Work?.Id;
        public Work Work { get; set; }
        public string Label { get; set; }
        public override string ToString() => Label;
    }

    public sealed class BudgetViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private string search = "";
        private BudgetWorkOption selectedWorkOption;
        private List<BudgetConcept> allItems = new List<BudgetConcept>();
        private string timelineMessage = "";
        private bool showTimeline;

        public ObservableCollection<BudgetConcept> Items { get; } = new ObservableCollection<BudgetConcept>();
        public List<BudgetDateColumn> TimelineDays { get; private set; } = new List<BudgetDateColumn>();
        public List<BudgetWorkOption> WorkOptions { get; private set; } = new List<BudgetWorkOption>();
        public string[] WorkTitles => WorkOptions.Select(o => o.Label).ToArray();
        public Work SelectedWork => selectedWorkOption?.Work;
        public bool CanImport => SelectedWork != null && !store.IsFrozen(SelectedWork.Id);

        public BudgetWorkOption SelectedWorkOption
        {
            get => selectedWorkOption;
            set
            {
                if (value == null || ReferenceEquals(selectedWorkOption, value) || selectedWorkOption?.WorkId == value.WorkId) return;
                selectedWorkOption = value;
                Notify(nameof(SelectedWorkOption));
                Notify(nameof(WorkFilter));
                Notify(nameof(SelectedWork));
                Notify(nameof(CanImport));
                RebuildTimelineDays();
                Filter();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public string WorkFilter
        {
            get => selectedWorkOption?.Label ?? "Todas las obras";
            set
            {
                var match = WorkOptions.FirstOrDefault(o => o.Label == value)
                    ?? WorkOptions.FirstOrDefault(o => o.Work != null && o.Work.Title == value)
                    ?? WorkOptions.FirstOrDefault();
                if (match != null) SelectedWorkOption = match;
            }
        }
        public string Search { get => search; set { if (Set(ref search, value)) Filter(); } }
        public string Count => Items.Count + (Items.Count == 1 ? " concepto" : " conceptos");
        public bool Empty => Items.Count == 0;
        public bool ShowTimeline
        {
            get => showTimeline;
            set
            {
                if (Set(ref showTimeline, value))
                    Notify(nameof(ShowTimelineUnavailable));
            }
        }
        public bool CalendarUnavailable => Items.Count > 0 && TimelineDays.Count == 0;
        public bool ShowTimelineUnavailable => ShowTimeline && CalendarUnavailable;
        public string TimelineMessage { get => timelineMessage; private set => Set(ref timelineMessage, value); }
        public string TotalImporte => ShellViewModel.Money(Items.Sum(c => c.Concept.Amount));
        public ICommand Add { get; }
        public ICommand Import { get; }

        public BudgetViewModel(ShellViewModel shell, LocalStore store)
        {
            this.shell = shell;
            this.store = store;
            Add = new ActionCommand(_ => shell.BudgetAddConcept(this));
            Import = new ActionCommand(_ => { if (SelectedWork != null) shell.OpenImport(SelectedWork); }, _ => CanImport);
            Reload();
        }

        public void Reload()
        {
            allItems.Clear();
            var previousWorkId = selectedWorkOption?.WorkId;
            var works = store.GetWorks();
            var duplicateTitles = new HashSet<string>(
                works.GroupBy(w => w.Title).Where(g => g.Count() > 1).Select(g => g.Key),
                StringComparer.Ordinal);
            var options = new List<BudgetWorkOption> { new BudgetWorkOption { Work = null, Label = "Todas las obras" } };
            foreach (var w in works)
            {
                var label = duplicateTitles.Contains(w.Title)
                    ? w.Title + " (" + w.StartDate.ToString("dd/MM/yyyy") + " · " + w.Id.Substring(0, 6) + ")"
                    : w.Title;
                options.Add(new BudgetWorkOption { Work = w, Label = label });
            }
            WorkOptions = options;
            selectedWorkOption = previousWorkId == null
                ? options[0]
                : options.FirstOrDefault(o => o.WorkId == previousWorkId) ?? options[0];
            Notify(nameof(WorkOptions));
            Notify(nameof(WorkTitles));
            Notify(nameof(SelectedWorkOption));
            Notify(nameof(WorkFilter));
            Notify(nameof(SelectedWork));
            Notify(nameof(CanImport));

            foreach (var w in works)
            {
                var concepts = store.GetConcepts(w.Id);
                var progressDates = store.GetProgress(w.Id)
                    .GroupBy(entry => entry.ConceptId)
                    .ToDictionary(group => group.Key, group => new HashSet<DateTime>(group.Select(entry => entry.Date.Date)));
                foreach (var c in concepts)
                    allItems.Add(new BudgetConcept
                    {
                        Concept = c,
                        Work = w,
                        RecordedProgressDates = progressDates.ContainsKey(c.Id) ? progressDates[c.Id] : new HashSet<DateTime>(),
                        Edit = new ActionCommand(_ => shell.BudgetEditConcept(this, w, c))
                    });
            }
            RebuildTimelineDays();
            Filter();
            CommandManager.InvalidateRequerySuggested();
        }

        private void RebuildTimelineDays()
        {
            var selectedWorkId = selectedWorkOption?.WorkId;
            var selectedWorks = selectedWorkId == null
                ? allItems.Select(item => item.Work).GroupBy(w => w.Id).Select(g => g.First()).ToList()
                : allItems.Where(item => item.Work.Id == selectedWorkId).Select(item => item.Work).GroupBy(w => w.Id).Select(g => g.First()).ToList();

            if (selectedWorks.Count == 0)
            {
                TimelineDays = new List<BudgetDateColumn>();
                Notify(nameof(TimelineDays));
                Notify(nameof(CalendarUnavailable));
                Notify(nameof(ShowTimelineUnavailable));
                TimelineMessage = "Agrega conceptos para mostrar el calendario de avance.";
                return;
            }

            var start = selectedWorks.Min(work => work.StartDate.Date);
            var end = selectedWorks.Max(work => work.EndDate.Date);
            var count = (end - start).Days + 1;
            if (count > 3660)
            {
                TimelineDays = new List<BudgetDateColumn>();
                Notify(nameof(TimelineDays));
                Notify(nameof(CalendarUnavailable));
                Notify(nameof(ShowTimelineUnavailable));
                TimelineMessage = "El calendario combinado supera 10 años. Filtra por una sola obra para ver sus fechas.";
                return;
            }

            TimelineDays = Enumerable.Range(0, count)
                .Select(offset => new BudgetDateColumn { Date = start.AddDays(offset) })
                .ToList();
            Notify(nameof(TimelineDays));
            Notify(nameof(CalendarUnavailable));
            Notify(nameof(ShowTimelineUnavailable));
            TimelineMessage = "";
        }

        private void Filter()
        {
            Items.Clear();
            var selectedWorkId = selectedWorkOption?.WorkId;
            var compare = CultureInfo.GetCultureInfo("es-MX").CompareInfo;
            foreach (var item in allItems)
            {
                if (selectedWorkId != null && item.Work.Id != selectedWorkId) continue;
                if (!string.IsNullOrEmpty(search) &&
                    compare.IndexOf(item.Code + " " + item.Description, search,
                        CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) < 0) continue;
                Items.Add(item);
            }
            Notify(nameof(Count));
            Notify(nameof(Empty));
            Notify(nameof(TotalImporte));
            Notify(nameof(CalendarUnavailable));
            Notify(nameof(ShowTimelineUnavailable));
        }
    }
}
