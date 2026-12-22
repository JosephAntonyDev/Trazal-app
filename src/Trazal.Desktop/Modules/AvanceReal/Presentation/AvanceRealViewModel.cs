using System;
using System.Collections.Generic;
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
        ProgressRecorded,
        PlannedQuantity,
        PlannedAmount
    }

    public sealed class AvanceConceptRow : Observable, ITimelineRow
    {
        public Concept Concept { get; set; }
        public Work Work { get; set; }
        public decimal ExecutedQuantity { get; private set; }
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
                if (!ActualDates.StartDate.HasValue) return "Sin inicio real";
                return ActualDates.EndDate.HasValue
                    ? Mx.Period(ActualDates.StartDate.Value, ActualDates.EndDate.Value)
                    : Mx.Day(ActualDates.StartDate.Value) + " · En proceso";
            }
        }

        public decimal Percent => TotalQuantity > 0 
            ? Math.Min(100m, Math.Round(ExecutedQuantity / TotalQuantity * 100m, 1)) 
            : 0m;

        public string PercentDisplay => Mx.Percent(Percent);

        public string QuantityDisplay => 
            ExecutedQuantity.ToString("0.####", Mx.Culture) + " / " +
            TotalQuantity.ToString("0.####", Mx.Culture) + " " + Unit;

        public double ProgressBarWidth => TotalQuantity > 0 
            ? (double)Math.Min(1m, Math.Max(0m, ExecutedQuantity / TotalQuantity)) * 100.0 
            : 0.0;

        public decimal PlannedAmount { get; private set; }
        public decimal PlannedQuantity { get; private set; }
        public List<PlannedDay> Plan { get; set; } = new List<PlannedDay>();
        public List<PlannedAmount> Amounts { get; set; } = new List<PlannedAmount>();
        public List<ProgressEntry> History { get; set; } = new List<ProgressEntry>();
        public decimal Difference => ExecutedAmount - PlannedAmount;
        public decimal ExecutedAmount => Scheduling.ValueAt(Concept, ExecutedQuantity);
        public string ExecutedAmountDisplay => Mx.Money(ExecutedAmount);

        public ICommand Capture { get; set; }

        /// <summary>Recalcula solo lo que depende de la fecha de corte.</summary>
        public void ApplyCut(DateTime cut)
        {
            ExecutedQuantity = Scheduling.ActualAt(History, cut);
            PlannedQuantity = Plan.Where(d => d.Date <= cut).Sum(d => d.Quantity);
            PlannedAmount = Amounts.Where(d => d.Date <= cut).Sum(d => d.Amount);
            foreach (var name in new[]
            {
                nameof(QuantityDisplay), nameof(ProgressBarWidth), nameof(PercentDisplay),
                nameof(PlannedQuantity), nameof(PlannedAmount), nameof(Difference), nameof(ExecutedAmountDisplay)
            })
                Notify(name);
        }

        public TimelineCellState TimelineState(DateTime date)
        {
            if (RecordedProgressDates.Contains(date.Date)) return TimelineCellState.ProgressRecorded;
            if (Work == null || date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date)
                return TimelineCellState.OutsideWork;
            return TimelineCellState.NoProgress;
        }

        public string TimelineText(DateTime date) => "";
        public string TimelineDescription(DateTime date)
        {
            var label = Mx.Day(date) + " · ";
            switch (TimelineState(date))
            {
                case TimelineCellState.NoProgress: return label + "sin registro de avance";
                case TimelineCellState.ProgressRecorded: return label + "avance registrado";
                default: return label + "fuera del periodo de la obra";
            }
        }
    }

    public sealed class AvanceHistoryRow
    {
        public decimal Increment { get; set; }
        public ProgressEntry Entry { get; set; }
        public Concept Concept { get; set; }

        public string ConceptDescription => Concept != null ? Concept.Description : "Concepto";

        public string DateDisplay => 
            Entry.Date.ToString("dd MMM yyyy", Mx.Culture) + " · Ejecutado del día " + Mx.Money(Increment) +
            (!string.IsNullOrWhiteSpace(Entry.Note) ? " — " + Entry.Note : "");

        public string PercentDisplay => Concept != null && Concept.Quantity > 0
            ? Math.Min(100m, Math.Round(Entry.Quantity / Concept.Quantity * 100m, 1)).ToString("0.#", Mx.Culture) + " % acumulado"
            : Entry.Quantity.ToString("0.####", Mx.Culture) + " acumulado";
    }

    public sealed class AvanceRealViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;

        private List<Work> works = new List<Work>();
        private Work selectedWork;
        private DateTime? cutDate = DateTime.Today;
        private string timelineMessage = "Selecciona una obra para ver su calendario diario.";
        private string activeTab = "concepts";
        private bool frozen;
        private decimal totalBudget, totalExecuted;
        private int completedConcepts;

        public List<AvanceConceptRow> ConceptRows { get; private set; } = new List<AvanceConceptRow>();
        public List<AvanceHistoryRow> HistoryEntries { get; private set; } = new List<AvanceHistoryRow>();
        public List<TimelineDay> TimelineDays { get; private set; } = new List<TimelineDay>();

        public List<Work> Works => works;
        public Work CurrentWork => selectedWork;
        public DateTime? CurrentCut => cutDate;

        public Work SelectedWork
        {
            get => selectedWork;
            set
            {
                if (value == null || selectedWork?.Id == value.Id) return;
                var resolved = works.FirstOrDefault(w => w.Id == value.Id);
                if (resolved == null) return;
                selectedWork = resolved;
                Notify(nameof(SelectedWork));
                Load();
            }
        }

        public DateTime? CutDate
        {
            get => cutDate;
            set
            {
                if (Set(ref cutDate, value?.Date)) ApplyCut();
            }
        }

        public string ScopeHeader => selectedWork != null
            ? (((selectedWork.Type ?? "") + (!string.IsNullOrWhiteSpace(selectedWork.Scope) ? " / " + selectedWork.Scope : "")).ToUpperInvariant())
            : "AVANCE REAL";

        public bool IsFrozen => frozen;

        public string FreezeStatus => IsFrozen ? "🔒 Programa fijo" : "Borrador · sin fijar";
        public string CaptureGuidance => !HasWork ? ""
            : Empty ? ""
            : !IsFrozen ? "Fija primero el programa de obra en la sección «Programa» para habilitar la captura de avances."
            : completedConcepts == ConceptRows.Count ? "Todos los conceptos de esta obra ya completaron el 100 % contratado."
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

        public string GlobalPercentDisplay => totalBudget > 0
            ? Mx.Percent(Math.Min(100m, Math.Round(totalExecuted / totalBudget * 100m, 1)))
            : "0 %";
        public double GlobalProgressBarWidth => totalBudget > 0
            ? Math.Max(0d, Math.Min(160d, (double)(totalExecuted / totalBudget) * 160d))
            : 0d;
        public string TotalExecutedDisplay => Mx.Money(totalExecuted);
        public string TotalBudgetNote => "de " + Mx.Money(totalBudget) + " presupuestados sin IVA";
        public string CompletedConceptsDisplay => completedConcepts + " de " + ConceptRows.Count;

        public ICommand CaptureCommand { get; }
        public ICommand ImportCommand { get; }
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

            CaptureCommand = new ActionCommand(_ => shell.CaptureAvance(this, null), _ => IsFrozen && completedConcepts < ConceptRows.Count);
            ImportCommand = new ActionCommand(_ => shell.OpenDataImport(selectedWork, ImportTarget.Progress), _ => selectedWork != null && IsFrozen);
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
            works = store.GetWorks();
            Notify(nameof(Works));
            Notify(nameof(HasMultipleWorks));
            selectedWork = works.FirstOrDefault(w => w.Id == selectedWork?.Id) ?? works.FirstOrDefault();
            Notify(nameof(SelectedWork));
            Load();
        }

        // Una sola lectura de la obra; cambiar el corte no vuelve a consultar la base.
        private void Load()
        {
            var data = selectedWork == null ? new WorkData()
                : store.ReadWorkData(selectedWork.Id, WorkParts.Concepts | WorkParts.Plan | WorkParts.Amounts | WorkParts.Progress);
            frozen = data.Frozen;
            var plan = data.Plan.ToLookup(d => d.ConceptId);
            var amounts = Scheduling.EffectiveAmounts(data.Concepts, data.Plan, data.Amounts).ToLookup(d => d.ConceptId);
            var progress = data.Progress.ToLookup(p => p.ConceptId);
            var history = new List<AvanceHistoryRow>();

            ConceptRows = data.Concepts.Select(c =>
            {
                var entries = progress[c.Id].OrderBy(p => p.Date).ToList();
                var previous = 0m;
                foreach (var entry in entries)
                {
                    var total = Scheduling.ValueAt(c, entry.Quantity);
                    history.Add(new AvanceHistoryRow { Entry = entry, Concept = c, Increment = total - previous });
                    previous = total;
                }
                var row = new AvanceConceptRow
                {
                    Concept = c,
                    Work = selectedWork,
                    Plan = plan[c.Id].ToList(),
                    Amounts = amounts[c.Id].ToList(),
                    History = entries,
                    ActualDates = Scheduling.ActualDatesFor(c, entries),
                    RecordedProgressDates = new HashSet<DateTime>(entries.Select(p => p.Date.Date))
                };
                row.Capture = new ActionCommand(_ => shell.CaptureAvance(this, c), _ => IsFrozen && row.ExecutedQuantity < c.Quantity);
                return row;
            }).ToList();
            HistoryEntries = history.OrderByDescending(h => h.Entry.Date).ToList();
            totalBudget = data.Concepts.Sum(c => c.Amount);

            TimelineDays = selectedWork == null ? new List<TimelineDay>() : TimelineDay.Range(selectedWork, data.Progress);
            TimelineMessage = selectedWork == null ? "Selecciona una obra para ver su calendario diario."
                : TimelineDays.Count == 0 ? TimelineDay.TooLong
                : "Agrega conceptos a esta obra para mostrar sus fechas.";

            foreach (var name in new[]
            {
                nameof(TimelineDays), nameof(ConceptRows), nameof(HistoryEntries), nameof(ScopeHeader), nameof(IsFrozen), nameof(FreezeStatus),
                nameof(HasWork), nameof(HasSingleWork), nameof(HasConcepts), nameof(Empty), nameof(HasHistory), nameof(EmptyHistory),
                nameof(TimelineReady), nameof(ConceptsTabLabel), nameof(CalendarTabLabel), nameof(HistoryTabLabel), nameof(TotalBudgetNote)
            })
                Notify(name);
            ApplyCut();
        }

        private void ApplyCut()
        {
            var cut = cutDate ?? DateTime.Today;
            foreach (var row in ConceptRows) row.ApplyCut(cut);
            totalExecuted = ConceptRows.Sum(r => r.ExecutedAmount);
            completedConcepts = ConceptRows.Count(r => r.ExecutedQuantity >= r.TotalQuantity);
            foreach (var name in new[]
            {
                nameof(GlobalPercentDisplay), nameof(GlobalProgressBarWidth), nameof(TotalExecutedDisplay),
                nameof(CompletedConceptsDisplay), nameof(CaptureGuidance), nameof(HasCaptureGuidance)
            })
                Notify(name);
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
