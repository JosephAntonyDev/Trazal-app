using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public sealed class AvanceRealViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;

        private List<Work> works = new List<Work>();
        private Work selectedWork;
        private DateTime? cutDate = DateTime.Today;
        private string timelineMessage = "Selecciona una obra para ver su calendario diario.";
        private string activeTab = "concepts";
        private string search = "";
        private bool frozen;
        private decimal totalBudget, totalExecuted, totalPlanned;

        /// <summary>Todos los conceptos de la obra; las tablas muestran <see cref="VisibleRows"/>.</summary>
        public List<AvanceConceptRow> ConceptRows { get; private set; } = new List<AvanceConceptRow>();
        public List<AvanceConceptRow> VisibleRows { get; private set; } = new List<AvanceConceptRow>();
        public List<AvanceHistoryRow> HistoryEntries { get; private set; } = new List<AvanceHistoryRow>();
        public List<AvanceHistoryRow> VisibleHistory { get; private set; } = new List<AvanceHistoryRow>();
        public List<StatusFilter> Filters { get; }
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

        /// <summary>Busca por clave o descripción en las tres pestañas.</summary>
        public string Search { get => search; set { if (Set(ref search, value ?? "")) ApplyFilter(); } }

        public string ScopeHeader => selectedWork == null ? "Avance físico de la obra"
            : (selectedWork.Type ?? "") + (string.IsNullOrWhiteSpace(selectedWork.Scope) ? "" : " · " + selectedWork.Scope);

        public bool IsFrozen => frozen;
        public string FreezeStatus => IsFrozen ? "Programa fijo" : "Borrador · sin fijar";

        public bool HasWork => selectedWork != null;
        public bool HasConcepts => ConceptRows.Count > 0;
        public bool Empty => ConceptRows.Count == 0;
        public bool HasHistory => HistoryEntries.Count > 0;
        public bool HasMultipleWorks => works.Count > 1;
        public bool HasSingleWork => selectedWork != null && works.Count <= 1;
        public bool TimelineReady => HasWork && ConceptRows.Count > 0 && TimelineDays.Count > 0;
        public string TimelineMessage { get => timelineMessage; private set => Set(ref timelineMessage, value); }

        public bool IsConceptsTab => activeTab == "concepts";
        public bool IsCalendarTab => activeTab == "calendar";
        public bool IsHistoryTab => activeTab == "history";
        public bool ShowFilters => HasConcepts && !IsHistoryTab;
        public string ConceptsTabLabel => "Conceptos (" + ConceptRows.Count + ")";
        public string CalendarTabLabel => "Calendario";
        public string HistoryTabLabel => "Historial (" + HistoryEntries.Count + ")";

        // Vacíos: primero lo que le falta a la obra; después, lo que esconden la búsqueda o el filtro.
        public bool ShowConcepts => IsConceptsTab && VisibleRows.Count > 0;
        public bool ShowCalendar => IsCalendarTab && TimelineReady && VisibleRows.Count > 0;
        public bool ShowCalendarMessage => IsCalendarTab && HasConcepts && !TimelineReady;
        public bool ShowHistory => IsHistoryTab && VisibleHistory.Count > 0;
        public bool ShowNoConcepts => Empty;
        public bool ShowNoHistory => HasConcepts && IsHistoryTab && !HasHistory;
        public bool ShowNoMatches => HasConcepts && (IsHistoryTab ? HasHistory && VisibleHistory.Count == 0 : VisibleRows.Count == 0);

        /// <summary>Cómo va la obra al corte, con la misma tolerancia que la Curva S.</summary>
        public string Reading
        {
            get
            {
                if (!HasWork) return "Crea una obra para registrar su avance.";
                if (Empty) return "Agrega conceptos al presupuesto para poder medir su avance.";
                if (!IsFrozen) return "Fija el programa para empezar a registrar avances.";
                if (ConceptRows.All(row => row.Status == ConceptStatus.Done)) return "Obra terminada: todos los conceptos están al 100 %.";
                string executed = Mx.Percent(ExecutedPercent), planned = Mx.Percent(PlannedPercent);
                if (!ConceptRows.Any(row => row.ExecutedQuantity > 0))
                    return totalPlanned > 0 ? "Aún no hay avance registrado a esta fecha; el programa marca " + planned + "." : "La obra aún no debía comenzar a esta fecha.";
                if (totalPlanned <= 0) return "La obra va adelantada: lleva " + executed + " y el programa aún no comenzaba.";
                var index = totalExecuted / totalPlanned;
                return PerformanceSnapshot.IsLow(index) ? "La obra va atrasada: lleva " + executed + " y el programa marca " + planned + "."
                    : index > 1.005m ? "La obra va adelantada: lleva " + executed + " y el programa marca " + planned + "."
                    : "La obra va conforme al programa: lleva " + executed + ".";
            }
        }
        public decimal ExecutedPercent => AvanceConceptRow.Share(totalExecuted, totalBudget);
        public decimal PlannedPercent => AvanceConceptRow.Share(totalPlanned, totalBudget);
        public double BarValue => (double)ExecutedPercent;
        public double BarPlan => IsFrozen ? (double)PlannedPercent : double.NaN;
        public string ExecutedSummary => Mx.Percent(ExecutedPercent) + " · " + Mx.Money(totalExecuted);
        public string PlannedSummary => IsFrozen ? Mx.Percent(PlannedPercent) + " · " + Mx.Money(totalPlanned) : "Sin fijar";
        public string DifferenceSummary => (totalExecuted > totalPlanned ? "+" : "") + Mx.Money(totalExecuted - totalPlanned);
        public string BudgetSummary => Mx.Money(totalBudget);

        /// <summary>El paso que falta para poder capturar; vacío si ya se puede.</summary>
        public string NextStepLabel => !HasWork ? "Ir a mis obras" : Empty ? "Ir al presupuesto" : !IsFrozen ? "Ir al programa" : "";
        public bool HasNextStep => NextStepLabel != "";

        public ICommand CaptureCommand { get; }
        public ICommand ImportCommand { get; }
        public ICommand EditWorkCommand { get; }
        public ICommand ProgramCommand { get; }
        public ICommand BudgetCommand { get; }
        public ICommand CurveCommand { get; }
        public ICommand NextStep { get; }
        public ICommand ClearFilters { get; }
        public ICommand ShowConceptsTab { get; }
        public ICommand ShowCalendarTab { get; }
        public ICommand ShowHistoryTab { get; }

        public AvanceRealViewModel(ShellViewModel shell, LocalStore store, Work initialWork = null, DateTime? initialCut = null)
        {
            this.shell = shell;
            this.store = store;
            selectedWork = initialWork;
            cutDate = (initialCut ?? DateTime.Today).Date;

            CaptureCommand = new ActionCommand(_ => shell.CaptureAvance(this, null), _ => ConceptRows.Any(row => row.CanCapture));
            ImportCommand = new ActionCommand(_ => shell.OpenDataImport(selectedWork, ImportTarget.Progress), _ => selectedWork != null && IsFrozen);
            EditWorkCommand = new ActionCommand(_ => { if (selectedWork != null) shell.EditWork(selectedWork); }, _ => selectedWork != null);
            ProgramCommand = new ActionCommand(_ => { if (selectedWork != null) shell.OpenProgram(selectedWork, false, null, CutDate); }, _ => selectedWork != null);
            BudgetCommand = new ActionCommand(_ => { if (selectedWork != null) shell.OpenWork(selectedWork); }, _ => selectedWork != null);
            CurveCommand = new ActionCommand(_ => { if (selectedWork != null) shell.OpenPerformance(selectedWork, CutDate); }, _ => selectedWork != null);
            NextStep = new ActionCommand(_ =>
            {
                if (!HasWork) shell.OpenHome();
                else if (Empty) shell.OpenWork(selectedWork);
                else shell.OpenProgram(selectedWork, false, null, CutDate);
            });
            ClearFilters = new ActionCommand(_ => { SelectFilter(null); Search = ""; });
            Filters = new ConceptStatus?[] { null, ConceptStatus.Late, ConceptStatus.OnTime, ConceptStatus.Ahead, ConceptStatus.Pending, ConceptStatus.Done }
                .Select(status => new StatusFilter { Status = status, IsActive = status == null, Select = new ActionCommand(_ => SelectFilter(status)) }).ToList();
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
            NotifyContent();
        }

        private void SelectFilter(ConceptStatus? status)
        {
            foreach (var filter in Filters) filter.IsActive = filter.Status == status;
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            var status = Filters.First(filter => filter.IsActive).Status;
            var text = search.Trim();
            var rows = ConceptRows.Where(row => (status == null || row.Status == status) && Mx.Contains(row.Code + " " + row.Description, text)).ToList();
            // La misma lista conserva la posición de las tablas; solo se cambia si el contenido es otro.
            if (!rows.SequenceEqual(VisibleRows)) { VisibleRows = rows; Notify(nameof(VisibleRows)); }
            var history = HistoryEntries.Where(row => Mx.Contains(row.Code + " " + row.Description, text)).ToList();
            if (!history.SequenceEqual(VisibleHistory)) { VisibleHistory = history; Notify(nameof(VisibleHistory)); }
            NotifyContent();
        }

        private void NotifyContent()
        {
            foreach (var name in new[]
            {
                nameof(ShowFilters), nameof(ShowConcepts), nameof(ShowCalendar), nameof(ShowCalendarMessage), nameof(ShowHistory),
                nameof(ShowNoConcepts), nameof(ShowNoHistory), nameof(ShowNoMatches)
            })
                Notify(name);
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
                decimal previous = 0m, quantity = 0m;
                foreach (var entry in entries)
                {
                    var total = Scheduling.ValueAt(c, entry.Quantity);
                    history.Add(new AvanceHistoryRow { Entry = entry, Concept = c, Increment = total - previous, IncrementQuantity = entry.Quantity - quantity });
                    previous = total;
                    quantity = entry.Quantity;
                }
                var row = new AvanceConceptRow
                {
                    Concept = c,
                    Work = selectedWork,
                    Frozen = frozen,
                    Plan = plan[c.Id].ToList(),
                    Amounts = amounts[c.Id].ToList(),
                    History = entries,
                    RecordedProgressDates = new HashSet<DateTime>(entries.Select(p => p.Date.Date))
                };
                row.Capture = new ActionCommand(_ => shell.CaptureAvance(this, c), _ => row.CanCapture);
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
                nameof(ConceptRows), nameof(HistoryEntries), nameof(ScopeHeader), nameof(IsFrozen), nameof(FreezeStatus),
                nameof(HasWork), nameof(HasSingleWork), nameof(HasConcepts), nameof(Empty), nameof(HasHistory), nameof(TimelineReady),
                nameof(ConceptsTabLabel), nameof(HistoryTabLabel), nameof(BudgetSummary), nameof(NextStepLabel), nameof(HasNextStep)
            })
                Notify(name);
            ApplyCut();
            // Al final: la vista arma las columnas con las filas ya filtradas.
            Notify(nameof(TimelineDays));
        }

        private void ApplyCut()
        {
            var cut = cutDate ?? DateTime.Today;
            foreach (var row in ConceptRows) row.ApplyCut(cut);
            foreach (var row in HistoryEntries) row.ApplyCut(cut);
            totalExecuted = ConceptRows.Sum(row => row.ExecutedAmount);
            totalPlanned = frozen ? ConceptRows.Sum(row => row.PlannedAmount) : 0m;
            foreach (var filter in Filters)
                filter.Count = filter.Status == null ? ConceptRows.Count : ConceptRows.Count(row => row.Status == filter.Status);
            ApplyFilter();
            foreach (var name in new[]
            {
                nameof(Reading), nameof(ExecutedPercent), nameof(PlannedPercent), nameof(BarValue), nameof(BarPlan),
                nameof(ExecutedSummary), nameof(PlannedSummary), nameof(DifferenceSummary)
            })
                Notify(name);
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
