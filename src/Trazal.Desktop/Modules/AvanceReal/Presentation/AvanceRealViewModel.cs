using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public enum TimelineCellState
    {
        OutsideWork,
        NoProgress,
        ProgressRecorded
    }

    public sealed class TimelineDateColumn
    {
        public DateTime Date { get; set; }
        public string Header => Date.ToString("dd-MMM-yy", CultureInfo.GetCultureInfo("es-MX"));
    }

    public sealed class AvanceConceptRow
    {
        public Concept Concept { get; set; }
        public Work Work { get; set; }
        public decimal ExecutedQuantity { get; set; }
        public ActualDates ActualDates { get; set; } = new ActualDates();
        public HashSet<DateTime> RecordedProgressDates { get; set; } = new HashSet<DateTime>();

        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Unit => Concept.Unit;
        public decimal TotalQuantity => Concept.Quantity;

        public string ActualDatesDisplay
        {
            get
            {
                var mx = CultureInfo.GetCultureInfo("es-MX");
                if (!ActualDates.StartDate.HasValue) return "Sin inicio real";
                var start = ActualDates.StartDate.Value.ToString("dd/MM/yyyy", mx);
                return ActualDates.EndDate.HasValue
                    ? start + " – " + ActualDates.EndDate.Value.ToString("dd/MM/yyyy", mx)
                    : start + " · En proceso";
            }
        }

        public decimal Percent => TotalQuantity > 0 
            ? Math.Min(100m, Math.Round(ExecutedQuantity / TotalQuantity * 100m, 1)) 
            : 0m;

        public string PercentDisplay => Percent.ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " %";

        public string QuantityDisplay => 
            ExecutedQuantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " / " +
            TotalQuantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + Unit;

        public double ProgressBarWidth => TotalQuantity > 0 
            ? (double)Math.Min(1m, Math.Max(0m, ExecutedQuantity / TotalQuantity)) * 100.0 
            : 0.0;

        public decimal PlannedAmount { get; set; }
        public decimal PlannedQuantity { get; set; }
        public decimal Difference => ExecutedAmount - PlannedAmount;
        public decimal ExecutedAmount => Scheduling.ValueAt(Concept, ExecutedQuantity);
        public string ExecutedAmountDisplay => ShellViewModel.Money(ExecutedAmount);

        public ICommand Capture { get; set; }

        public TimelineCellState TimelineState(DateTime date)
        {
            if (RecordedProgressDates.Contains(date.Date)) return TimelineCellState.ProgressRecorded;
            if (Work == null || date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date)
                return TimelineCellState.OutsideWork;
            return TimelineCellState.NoProgress;
        }
    }

    public sealed class AvanceHistoryRow
    {
        public decimal Increment { get; set; }
        public ProgressEntry Entry { get; set; }
        public Concept Concept { get; set; }

        public string ConceptDescription => Concept != null ? Concept.Description : "Concepto";

        public string DateDisplay => 
            Entry.Date.ToString("dd MMM yyyy", CultureInfo.GetCultureInfo("es-MX")) + " · Ejecutado del día " + ShellViewModel.Money(Increment) +
            (!string.IsNullOrWhiteSpace(Entry.Note) ? " — " + Entry.Note : "");

        public string PercentDisplay => Concept != null && Concept.Quantity > 0
            ? Math.Min(100m, Math.Round(Entry.Quantity / Concept.Quantity * 100m, 1)).ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " % acumulado"
            : Entry.Quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " acumulado";
    }

    public sealed class AvanceRealViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;

        private List<Work> works = new List<Work>();
        private Work selectedWork;
        private string workFilter = "";
        private DateTime? cutDate = DateTime.Today;
        private string timelineWorkId;
        private DateTime? timelineStartDate;
        private DateTime? timelineEndDate;
        private string timelineMessage = "Selecciona una obra para ver su calendario diario.";
        private string activeTab = "concepts";

        public ObservableCollection<AvanceConceptRow> ConceptRows { get; } = new ObservableCollection<AvanceConceptRow>();
        public ObservableCollection<AvanceHistoryRow> HistoryEntries { get; } = new ObservableCollection<AvanceHistoryRow>();
        public List<TimelineDateColumn> TimelineDays { get; private set; } = new List<TimelineDateColumn>();

        public List<Work> Works => works;
        public string[] WorkTitles { get; private set; } = new string[0];

        public string WorkFilter
        {
            get => selectedWork?.Title ?? "";
            set
            {
                var next = works.FirstOrDefault(w => w.Title == value);
                if (next != null) SelectedWork = next;
            }
        }

        public Work SelectedWork
        {
            get => selectedWork;
            set
            {
                if (value == null || selectedWork?.Id == value.Id) return;
                var resolved = works.FirstOrDefault(w => w.Id == value.Id);
                if (resolved == null) return;
                selectedWork = resolved;
                workFilter = selectedWork.Title;
                Notify(nameof(SelectedWork));
                Notify(nameof(WorkFilter));
                RebuildTimelineDays();
                RefreshData();
            }
        }

        public DateTime? CutDate
        {
            get => cutDate;
            set
            {
                if (Set(ref cutDate, value?.Date))
                {
                    RefreshData();
                }
            }
        }

        public string ScopeHeader => selectedWork != null
            ? (((selectedWork.Type ?? "") + (!string.IsNullOrWhiteSpace(selectedWork.Scope) ? " / " + selectedWork.Scope : "")).ToUpperInvariant())
            : "AVANCE REAL";

        public bool IsFrozen => selectedWork != null && store.IsFrozen(selectedWork.Id);

        public string FreezeStatus => IsFrozen ? "🔒 Programa fijo" : "Borrador · sin fijar";
        public string CaptureGuidance => !HasWork ? ""
            : Empty ? ""
            : !IsFrozen ? "Fija primero el programa de obra en la sección «Programa» para habilitar la captura de avances."
            : ConceptRows.All(r => r.ExecutedQuantity >= r.TotalQuantity) ? "Todos los conceptos de esta obra ya completaron el 100 % contratado."
            : "";
        public bool HasCaptureGuidance => !string.IsNullOrEmpty(CaptureGuidance);

        public bool HasWork => selectedWork != null;
        public bool HasConcepts => ConceptRows.Count > 0;
        public bool Empty => ConceptRows.Count == 0;
        public bool HasHistory => HistoryEntries.Count > 0;
        public bool EmptyHistory => HistoryEntries.Count == 0;
        public bool HasMultipleWorks => works.Count > 1;
        public bool HasSingleWork => selectedWork != null && works.Count <= 1;
        public bool TimelineReady => HasWork && ConceptRows.Count > 0 && TimelineDays.Count > 0;
        public string TimelineMessage { get => timelineMessage; private set => Set(ref timelineMessage, value); }

        public bool IsConceptsTab => activeTab == "concepts";
        public bool IsCalendarTab => activeTab == "calendar";
        public bool IsHistoryTab => activeTab == "history";
        public string ConceptsTabLabel => "Avance por concepto (" + ConceptRows.Count + ")";
        public string CalendarTabLabel => "Calendario diario" + (TimelineDays.Count > 0 ? " (" + TimelineDays.Count + " días)" : "");
        public string HistoryTabLabel => "Historial de mediciones (" + HistoryEntries.Count + ")";

        private decimal TotalBudgetValue => ConceptRows.Sum(r => r.Concept.Amount);
        private decimal TotalExecutedValue => ConceptRows.Sum(r => r.ExecutedAmount);
        public string GlobalPercentDisplay => TotalBudgetValue > 0
            ? Math.Min(100m, Math.Round(TotalExecutedValue / TotalBudgetValue * 100m, 1)).ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " %"
            : "0 %";
        public double GlobalProgressBarWidth => TotalBudgetValue > 0
            ? Math.Max(0d, Math.Min(160d, (double)(TotalExecutedValue / TotalBudgetValue) * 160d))
            : 0d;
        public string TotalExecutedDisplay => ShellViewModel.Money(TotalExecutedValue);
        public string TotalBudgetNote => "de " + ShellViewModel.Money(TotalBudgetValue) + " presupuestados sin IVA";
        public string CompletedConceptsDisplay => ConceptRows.Count(r => r.ExecutedQuantity >= r.TotalQuantity) + " de " + ConceptRows.Count;

        public ICommand CaptureCommand { get; }
        public ICommand EditWorkCommand { get; }
        public ICommand ProgramCommand { get; }
        public ICommand BudgetCommand { get; }
        public ICommand CurveCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand ShowConceptsTab { get; }
        public ICommand ShowCalendarTab { get; }
        public ICommand ShowHistoryTab { get; }

        public AvanceRealViewModel(ShellViewModel shell, LocalStore store, Work initialWork = null, DateTime? initialCut = null)
        {
            this.shell = shell;
            this.store = store;
            selectedWork = initialWork;
            cutDate = (initialCut ?? DateTime.Today).Date;

            CaptureCommand = new ActionCommand(_ => shell.CaptureAvance(this, null), _ => IsFrozen && HasConcepts && ConceptRows.Any(r => r.ExecutedQuantity < r.TotalQuantity));
            EditWorkCommand = new ActionCommand(_ => { if (selectedWork != null) shell.EditWork(selectedWork); }, _ => selectedWork != null);
            ProgramCommand = new ActionCommand(_ => { if (selectedWork != null) shell.OpenProgram(selectedWork, false, null, CutDate); }, _ => selectedWork != null);
            BudgetCommand = new ActionCommand(_ => { if (selectedWork != null) shell.OpenWork(selectedWork); }, _ => selectedWork != null);
            CurveCommand = new ActionCommand(_ => { if (selectedWork != null) shell.OpenPerformance(selectedWork, CutDate); }, _ => selectedWork != null);
            RefreshCommand = new ActionCommand(_ => Reload());
            ShowConceptsTab = new ActionCommand(_ => SetActiveTab("concepts"));
            ShowCalendarTab = new ActionCommand(_ => SetActiveTab("calendar"));
            ShowHistoryTab = new ActionCommand(_ => SetActiveTab("history"));

            Reload();
        }

        private void SetActiveTab(string tab)
        {
            if (activeTab == tab) return;
            activeTab = tab;
            Notify(nameof(IsConceptsTab));
            Notify(nameof(IsCalendarTab));
            Notify(nameof(IsHistoryTab));
        }

        public void Reload()
        {
            var previousId = selectedWork?.Id;
            works = store.GetWorks();
            WorkTitles = works.Select(w => w.Title).ToArray();
            Notify(nameof(Works));
            Notify(nameof(WorkTitles));
            Notify(nameof(HasMultipleWorks));

            selectedWork = previousId != null
                ? works.FirstOrDefault(w => w.Id == previousId) ?? works.FirstOrDefault()
                : works.FirstOrDefault();
            workFilter = selectedWork?.Title ?? "";
            Notify(nameof(SelectedWork));
            Notify(nameof(WorkFilter));

            RebuildTimelineDays();
            RefreshData();
        }

        public void RefreshData()
        {
            ConceptRows.Clear();
            HistoryEntries.Clear();

            Notify(nameof(SelectedWork));
            Notify(nameof(ScopeHeader));
            Notify(nameof(IsFrozen));
            Notify(nameof(FreezeStatus));
            Notify(nameof(HasWork));

            if (selectedWork == null)
            {
                Notify(nameof(HasConcepts));
                Notify(nameof(Empty));
                Notify(nameof(HasHistory));
                Notify(nameof(EmptyHistory));
                Notify(nameof(TimelineReady));
                Notify(nameof(TimelineMessage));
                Notify(nameof(HasSingleWork));
                Notify(nameof(ConceptsTabLabel));
                Notify(nameof(CalendarTabLabel));
                Notify(nameof(HistoryTabLabel));
                Notify(nameof(GlobalPercentDisplay));
                Notify(nameof(GlobalProgressBarWidth));
                Notify(nameof(TotalExecutedDisplay));
                Notify(nameof(TotalBudgetNote));
                Notify(nameof(CompletedConceptsDisplay));
                Notify(nameof(CaptureGuidance));
                Notify(nameof(HasCaptureGuidance));
                CommandManager.InvalidateRequerySuggested();
                return;
            }

            var concepts = store.GetConcepts(selectedWork.Id);
            var progress = store.GetProgress(selectedWork.Id);
            var effectiveCut = cutDate ?? DateTime.Today;
            var plan = store.GetPlan(selectedWork.Id);
            var quantities = plan.Where(d => d.Date <= effectiveCut).ToLookup(d => d.ConceptId);
            var values = Scheduling.EffectiveAmounts(concepts, plan, store.GetAmounts(selectedWork.Id))
                .Where(d => d.Date <= effectiveCut).ToLookup(d => d.ConceptId);
            var increments = new Dictionary<string, decimal>();

            foreach (var c in concepts)
            {
                var conceptProgress = progress.Where(p => p.ConceptId == c.Id).ToList();
                decimal previous = 0m;
                foreach (var entry in conceptProgress.OrderBy(p => p.Date))
                {
                    var total = Scheduling.ValueAt(c, entry.Quantity);
                    increments[entry.Id] = total - previous;
                    previous = total;
                }
                var actualQty = Scheduling.ActualAt(conceptProgress, effectiveCut);
                var actualDates = Scheduling.ActualDatesFor(c, conceptProgress);
                ConceptRows.Add(new AvanceConceptRow
                {
                    Concept = c,
                    Work = selectedWork,
                    PlannedQuantity = quantities[c.Id].Sum(d => d.Quantity),
                    PlannedAmount = values[c.Id].Sum(d => d.Amount),
                    ExecutedQuantity = actualQty,
                    ActualDates = actualDates,
                    RecordedProgressDates = new HashSet<DateTime>(conceptProgress.Select(p => p.Date.Date)),
                    Capture = new ActionCommand(_ => shell.CaptureAvance(this, c), _ => IsFrozen && actualQty < c.Quantity)
                });
            }

            foreach (var p in progress.OrderByDescending(entry => entry.Date))
            {
                var c = concepts.FirstOrDefault(item => item.Id == p.ConceptId);
                HistoryEntries.Add(new AvanceHistoryRow
                {
                    Increment = increments[p.Id],
                    Entry = p,
                    Concept = c
                });
            }

            Notify(nameof(HasConcepts));
            Notify(nameof(Empty));
            Notify(nameof(HasHistory));
            Notify(nameof(EmptyHistory));
            Notify(nameof(TimelineReady));
            Notify(nameof(TimelineMessage));
            Notify(nameof(HasSingleWork));
            Notify(nameof(ConceptsTabLabel));
            Notify(nameof(CalendarTabLabel));
            Notify(nameof(HistoryTabLabel));
            Notify(nameof(GlobalPercentDisplay));
            Notify(nameof(GlobalProgressBarWidth));
            Notify(nameof(TotalExecutedDisplay));
            Notify(nameof(TotalBudgetNote));
            Notify(nameof(CompletedConceptsDisplay));
            Notify(nameof(CaptureGuidance));
            Notify(nameof(HasCaptureGuidance));
            CommandManager.InvalidateRequerySuggested();
        }

        private void RebuildTimelineDays()
        {
            if (selectedWork == null)
            {
                if (timelineWorkId != null)
                {
                    timelineWorkId = null;
                    timelineStartDate = null;
                    timelineEndDate = null;
                    TimelineDays = new List<TimelineDateColumn>();
                    Notify(nameof(TimelineDays));
                }
                TimelineMessage = "Selecciona una obra para ver su calendario diario.";
                return;
            }

            var start = selectedWork.StartDate.Date;
            var end = selectedWork.EndDate.Date;
            var progressEntries = store.GetProgress(selectedWork.Id);
            if (progressEntries.Count > 0)
            {
                var minProgress = progressEntries.Min(p => p.Date.Date);
                var maxProgress = progressEntries.Max(p => p.Date.Date);
                if (minProgress < start) start = minProgress;
                if (maxProgress > end) end = maxProgress;
            }
            if (timelineWorkId == selectedWork.Id && timelineStartDate == start && timelineEndDate == end)
                return;

            timelineWorkId = selectedWork.Id;
            timelineStartDate = start;
            timelineEndDate = end;
            var days = new List<TimelineDateColumn>();
            var count = (end - start).Days + 1;
            if (count > 3660)
            {
                TimelineDays = days;
                Notify(nameof(TimelineDays));
                TimelineMessage = "El calendario diario admite hasta 10 años por vista. Ajusta el rango de la obra para mostrar sus fechas.";
                return;
            }

            for (var offset = 0; offset < count; offset++)
                days.Add(new TimelineDateColumn { Date = start.AddDays(offset) });

            TimelineDays = days;
            Notify(nameof(TimelineDays));
            TimelineMessage = "Agrega conceptos a esta obra para mostrar sus fechas.";
        }
    }
}
