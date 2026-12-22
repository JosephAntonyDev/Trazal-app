using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop
{
    public sealed class ProgramCalendarDate
    {
        public DateTime Date { get; set; }
        public string Header => Date.ToString("dd-MMM", CultureInfo.GetCultureInfo("es-MX"));
    }

    public sealed class ProgramRow
    {
        public Work Work { get; set; }
        public Concept Concept { get; set; }
        public List<PlannedDay> PlanDays { get; set; } = new List<PlannedDay>();
        public List<PlannedAmount> EffectiveAmounts { get; set; } = new List<PlannedAmount>();
        public bool HasIndependentMoney { get; set; }
        public HashSet<DateTime> RecordedProgressDates { get; set; } = new HashSet<DateTime>();

        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Unit => Concept.Unit;
        public string PlannedPeriod => Concept.PlannedStartDate.ToString("dd/MM/yy", CultureInfo.GetCultureInfo("es-MX")) + " – " + Concept.PlannedEndDate.ToString("dd/MM/yy", CultureInfo.GetCultureInfo("es-MX"));
        public decimal Quantity => Concept.Quantity;
        public decimal Scheduled { get; set; }
        public decimal Planned { get; set; }
        public decimal PlannedMoney { get; set; }
        public decimal Actual { get; set; }
        public decimal ExecutedMoney => Scheduling.ValueAt(Concept, Actual);
        public decimal Percent => Quantity > 0 ? Actual / Quantity * 100 : 0;
        public decimal PlannedPercent => HasIndependentMoney && Concept.Amount > 0
            ? PlannedMoney / Concept.Amount * 100
            : Quantity > 0 ? Planned / Quantity * 100 : 0;
        public string State
        {
            get
            {
                if (Actual == Quantity) return "Completado · 100 %";
                if (HasIndependentMoney)
                    return ExecutedMoney > PlannedMoney ? "Adelantado" : ExecutedMoney < PlannedMoney ? "Atrasado" : "Conforme al programa";
                return Actual > Planned ? "Adelantado" : Actual < Planned ? "Atrasado" : "Conforme al programa";
            }
        }
        public bool MoneyPending { get; set; }
        public bool Complete => Scheduled == Quantity && !MoneyPending;
        public string Coverage => Complete ? "Completo" : Scheduled > Quantity ? "Excede" :
            Scheduled == Quantity ? "Falta importe" : "Pendiente";
        public decimal PlannedQuantityOn(DateTime date) => PlanDays.Where(day => day.Date.Date == date.Date).Sum(day => day.Quantity);
        public decimal PlannedAmountOn(DateTime date) => EffectiveAmounts.Where(day => day.Date.Date == date.Date).Sum(day => day.Amount);

        public TimelineCellState ProgressStateOn(DateTime date)
        {
            if (RecordedProgressDates.Contains(date.Date)) return TimelineCellState.ProgressRecorded;
            if (Work == null || date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date)
                return TimelineCellState.OutsideWork;
            return TimelineCellState.NoProgress;
        }

        public override string ToString() => Code + " · " + Description;
    }

    public sealed class ProgramViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private readonly List<Work> works;
        private readonly bool allowWorkSelection;
        private Work work;
        private bool frozen;
        private DateTime? cut = DateTime.Today;
        private ProgramRow selected;
        private List<PlannedDay> plan = new List<PlannedDay>();
        private List<ProgressEntry> progress = new List<ProgressEntry>();
        private List<ProgramCalendarDate> timelineDays = new List<ProgramCalendarDate>();
        private string timelineMessage = "";

        public Work Work
        {
            get => work;
            private set
            {
                if (Set(ref work, value))
                    Notify(nameof(SelectedWork));
            }
        }
        public List<Work> Works => works;
        public Work SelectedWork
        {
            get => Work;
            set
            {
                if (value == null || Work == null || value.Id == Work.Id) return;
                Work = works.FirstOrDefault(item => item.Id == value.Id) ?? value;
                LoadWorkData();
                Cut = cut;
                RebuildTimelineDays();
                Refresh();
            }
        }
        public bool WorkSelectorVisible => allowWorkSelection && works.Count > 1;
        public bool IsProgress { get; }
        public bool IsPlan => !IsProgress;
        public bool Frozen
        {
            get => frozen;
            private set
            {
                if (Set(ref frozen, value))
                {
                    Notify(nameof(Editable));
                    Notify(nameof(CanFreeze));
                    Notify(nameof(ShowChanges));
                    Notify(nameof(State));
                    Notify(nameof(CompactStatus));
                    Notify(nameof(ActionGuidance));
                    Notify(nameof(HasActionGuidance));
                }
            }
        }
        public bool Editable => IsPlan;
        public bool CanFreeze => !Frozen && IsPlan;
        public List<ProgramChange> Changes { get; private set; } = new List<ProgramChange>();
        public bool ShowChanges => Frozen && IsPlan;
        public bool ChangesEmpty => Changes.Count == 0;
        public string Title => IsProgress ? "Avance real" : "Programa de obra";
        public string State => Frozen ? "Programa fijado · editar pide confirmación" : "Borrador · completa la distribución de cada concepto";
        public string CompactStatus => (Frozen ? "🔒 Programa fijado · " : "Borrador · ") +
            (Rows == null ? "" : Rows.Count(row => row.Complete) + " de " + Rows.Count + (Rows.Count == 1 ? " concepto completo" : " conceptos completos"));
        public DateTime? Cut
        {
            get => cut;
            set
            {
                if (Set(ref cut, value?.Date)) Refresh();
            }
        }
        public List<ProgramCalendarDate> TimelineDays { get => timelineDays; private set => Set(ref timelineDays, value); }
        public string TimelineMessage { get => timelineMessage; private set => Set(ref timelineMessage, value); }
        public bool TimelineUnavailable => !Empty && TimelineDays.Count == 0;
        public List<ProgramRow> Rows { get; private set; }
        public bool Empty => Rows == null || Rows.Count == 0;
        public ProgramRow Selected
        {
            get => selected;
            set
            {
                if (Set(ref selected, value))
                {
                    Notify(nameof(AmountDays));
                    Notify(nameof(AmountSummary));
                    Notify(nameof(Days));
                    Notify(nameof(DaysEmpty));
                    Notify(nameof(History));
                    Notify(nameof(HistoryEmpty));
                    Notify(nameof(Detail));
                    Notify(nameof(SelectedSubdetail));
                    Notify(nameof(ActionGuidance));
                    Notify(nameof(HasActionGuidance));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }
        private List<PlannedAmount> money = new List<PlannedAmount>();
        public List<PlannedAmount> Independent => money.Where(a => a.ConceptId == Selected?.Concept.Id).ToList();
        public List<PlannedAmount> AmountDays => Selected == null ? new List<PlannedAmount>() :
            Scheduling.EffectiveAmounts(new[] { Selected.Concept }, Days, Independent);
        public string AmountSummary => Selected == null ? "" :
            (Independent.Count == 0 ? "Según cantidades" : "Importes independientes") +
            " · " + ShellViewModel.Money(AmountDays.Sum(a => a.Amount)) +
            " · Pendiente " + ShellViewModel.Money(Selected.Concept.Amount - AmountDays.Sum(a => a.Amount));
        public ICommand SpreadMoney { get; }
        public ICommand SingleMoney { get; }
        public ICommand EditMoney { get; }
        public ICommand ResetMoney { get; }

        public List<PlannedDay> Days => plan.Where(day => day.ConceptId == Selected?.Concept.Id).OrderBy(day => day.Date).ToList();
        public bool DaysEmpty => Days.Count == 0;
        public List<ProgressEntry> History => progress.Where(entry => entry.ConceptId == Selected?.Concept.Id).OrderByDescending(entry => entry.Date).ToList();
        public bool HistoryEmpty => History.Count == 0;
        public string Detail => Selected == null ? "Selecciona un concepto en la tabla" : Selected.Code + " · " + Selected.Quantity.ToString("#,##0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + Selected.Unit + " contratados";
        public string SelectedSubdetail
        {
            get
            {
                if (Selected == null) return "Haz clic en una fila de la tabla para consultar o ajustar su desglose diario.";
                if (IsProgress)
                    return "Ejecutado al corte: " + Selected.Actual.ToString("#,##0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + Selected.Unit + " (" + Selected.Percent.ToString("0.##", CultureInfo.GetCultureInfo("es-MX")) + " %)";
                var remaining = Selected.Quantity - Selected.Scheduled;
                return remaining == 0m
                    ? "Distribución completa (" + Selected.Scheduled.ToString("#,##0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + Selected.Unit + ")"
                    : "Distribuido: " + Selected.Scheduled.ToString("#,##0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + Selected.Unit + " · Pendiente: " + remaining.ToString("#,##0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + Selected.Unit;
            }
        }
        public string ActionGuidance
        {
            get
            {
                if (Empty) return "";
                if (Editable)
                {
                    if (Selected == null)
                        return "Selecciona un concepto en la tabla para programar cantidades e importes.";
                    var pending = Rows.Count(row => !row.Complete);
                    var missingMoney = Rows.FirstOrDefault(row => row.MoneyPending);
                    if (missingMoney != null)
                        return "Falta repartir el importe de " + missingMoney.Code + ". Completa el saldo o elige «Usar cantidades».";
                    return pending > 0
                        ? (Frozen
                            ? "Hay " + pending + (pending == 1 ? " concepto con distribución pendiente." : " conceptos con distribución pendiente.")
                            : "Completa la distribución de " + pending + (pending == 1 ? " concepto pendiente" : " conceptos pendientes") + " para habilitar «Fijar programa».")
                        : "";
                }
                if (IsProgress)
                {
                    if (!Frozen)
                        return "Fija primero el programa de obra (en «Ver programa») para habilitar «Registrar avance».";
                    if (!Cut.HasValue)
                        return "Selecciona una fecha de corte para habilitar «Registrar avance».";
                    if (Selected == null)
                        return "Selecciona un concepto en la tabla para registrar su avance.";
                    if (Selected.Actual >= Selected.Quantity)
                        return "El concepto seleccionado ya alcanzó el 100 % contratado al corte.";
                }
                return "";
            }
        }
        public bool HasActionGuidance => !string.IsNullOrEmpty(ActionGuidance);
        public string Summary => Rows == null ? "" : Rows.Count + (Rows.Count == 1 ? " concepto · " : " conceptos · ") + Rows.Count(row => row.Complete) + " con programa completo";
        public string Totals
        {
            get
            {
                if (Rows == null || !Cut.HasValue) return "Selecciona la fecha de corte.";
                var planned = Scheduling.EffectiveAmounts(Rows.Select(row => row.Concept), plan, money)
                    .Where(a => a.Date <= Cut.Value.Date).Sum(a => a.Amount);
                var actual = Rows.Sum(row => Scheduling.ValueAt(row.Concept, row.Actual));
                return "Al corte, sin IVA · Programado: " + ShellViewModel.Money(planned) + " · Ejecutado a precio de presupuesto: " + ShellViewModel.Money(actual);
            }
        }

        public ICommand Back { get; }
        public ICommand Switch { get; }
        public string SwitchLabel => IsProgress ? "Ver programa" : "Ver avance real";
        public ICommand AddConcept { get; }
        public ICommand EditConcept { get; }
        public ICommand EditWork { get; }
        public ICommand Distribute { get; }
        public ICommand Day { get; }
        public ICommand EditDay { get; }
        public ICommand Freeze { get; }
        public ICommand Record { get; }

        public ProgramViewModel(ShellViewModel shell, LocalStore store, Work work, bool actual, string selectedId = null, DateTime? cutDate = null, bool allowWorkSelection = false)
        {
            this.shell = shell;
            this.store = store;
            this.works = store.GetWorks();
            this.allowWorkSelection = allowWorkSelection;
            this.work = works.FirstOrDefault(item => item.Id == work.Id) ?? work;
            IsProgress = actual;
            cut = (cutDate ?? DateTime.Today).Date;
            LoadWorkData();

            Back = new ActionCommand(_ => shell.OpenWork(Work));
            Switch = new ActionCommand(_ =>
            {
                if (IsProgress) shell.OpenProgram(Work, false, Selected?.Concept.Id, Cut);
                else shell.OpenAvanceReal(Work, Cut);
            });
            AddConcept = new ActionCommand(_ => shell.EditConcept(Work, null, Reload), _ => Editable);
            EditConcept = new ActionCommand(_ => shell.EditConcept(Work, Selected.Concept, Reload), _ => Editable && Selected != null);
            EditWork = new ActionCommand(_ => shell.EditWork(Work, w => { Work = w; Reload(); }), _ => Editable);
            SpreadMoney = new ActionCommand(_ => shell.DistributeMoney(this, false), _ => Editable && Selected?.Concept.Amount > 0);
            SingleMoney = new ActionCommand(_ => shell.DistributeMoney(this, true), _ => Editable && Selected?.Concept.Amount > 0);
            EditMoney = new ActionCommand(_ => shell.EditMoney(this), _ => Editable && Selected?.Concept.Amount > 0);
            ResetMoney = new ActionCommand(_ => shell.ResetMoney(this), _ => Editable && Independent.Count > 0);
            Distribute = new ActionCommand(_ => shell.DistributePlan(this), _ => Editable && Selected != null);
            Day = new ActionCommand(_ => shell.EditPlanDay(this, null), _ => Editable && Selected != null);
            EditDay = new ActionCommand(day => shell.EditPlanDay(this, (PlannedDay)day), _ => Editable && Selected != null);
            Freeze = new ActionCommand(_ => shell.ApproveProgram(this), _ => !Frozen && Rows.Count > 0 && Rows.All(row => row.Complete));
            Record = new ActionCommand(_ => shell.RecordProgress(this), _ => Frozen && Selected != null && Cut.HasValue && Selected.Actual < Selected.Quantity);

            RebuildTimelineDays();
            Refresh();
            if (selectedId != null)
                Selected = Rows.FirstOrDefault(row => row.Concept.Id == selectedId) ?? Rows.FirstOrDefault();
        }

        public void Reload()
        {
            LoadWorkData();
            RebuildTimelineDays();
            Refresh();
        }

        private void LoadWorkData()
        {
            Work = store.GetWorks().FirstOrDefault(item => item.Id == Work.Id) ?? Work;
            Frozen = store.IsFrozen(Work.Id);
            money = store.GetAmounts(Work.Id);
            plan = store.GetPlan(Work.Id);
            progress = store.GetProgress(Work.Id);
            Changes = store.GetProgramChanges(Work.Id);
        }

        private void RebuildTimelineDays()
        {
            var start = Work.StartDate.Date;
            var end = Work.EndDate.Date;
            if (IsProgress && progress.Count > 0)
            {
                var minP = progress.Min(p => p.Date.Date);
                var maxP = progress.Max(p => p.Date.Date);
                if (minP < start) start = minP;
                if (maxP > end) end = maxP;
            }
            var count = (end - start).Days + 1;
            if (count > 3660)
            {
                TimelineDays = new List<ProgramCalendarDate>();
                TimelineMessage = "El calendario diario admite hasta 10 años por vista. Ajusta el rango de la obra para mostrar sus fechas.";
            }
            else
            {
                TimelineDays = Enumerable.Range(0, count)
                    .Select(offset => new ProgramCalendarDate { Date = start.AddDays(offset) })
                    .ToList();
                TimelineMessage = "";
            }
            Notify(nameof(TimelineUnavailable));
        }

        private void Refresh()
        {
            var selectedId = Selected?.Concept.Id;
            var concepts = store.GetConcepts(Work.Id);
            var amounts = money.ToLookup(day => day.ConceptId);
            var effectiveByConcept = Scheduling.EffectiveAmounts(concepts, plan, money).ToLookup(day => day.ConceptId);
            Rows = concepts.Select(concept =>
            {
                var conceptPlan = plan.Where(day => day.ConceptId == concept.Id).ToList();
                var conceptProgress = progress.Where(entry => entry.ConceptId == concept.Id).ToList();
                var conceptEffective = effectiveByConcept[concept.Id].ToList();
                var hasIndependent = amounts.Contains(concept.Id);
                return new ProgramRow
                {
                    Work = Work,
                    Concept = concept,
                    PlanDays = conceptPlan,
                    EffectiveAmounts = conceptEffective,
                    HasIndependentMoney = hasIndependent,
                    RecordedProgressDates = new HashSet<DateTime>(conceptProgress.Select(entry => entry.Date.Date)),
                    MoneyPending = hasIndependent && amounts[concept.Id].Sum(day => day.Amount) != concept.Amount,
                    Scheduled = conceptPlan.Sum(day => day.Quantity),
                    Planned = conceptPlan.Where(day => Cut.HasValue && day.Date <= Cut.Value.Date).Sum(day => day.Quantity),
                    PlannedMoney = conceptEffective.Where(day => Cut.HasValue && day.Date <= Cut.Value.Date).Sum(day => day.Amount),
                    Actual = Cut.HasValue ? Scheduling.ActualAt(conceptProgress, Cut.Value) : 0
                };
            }).ToList();
            Selected = Rows.FirstOrDefault(row => row.Concept.Id == selectedId) ?? Rows.FirstOrDefault();
            Notify(nameof(Rows));
            Notify(nameof(Changes));
            Notify(nameof(ChangesEmpty));
            Notify(nameof(Empty));
            Notify(nameof(TimelineUnavailable));
            Notify(nameof(Summary));
            Notify(nameof(CompactStatus));
            Notify(nameof(Totals));
            Notify(nameof(AmountDays));
            Notify(nameof(AmountSummary));
            Notify(nameof(Days));
            Notify(nameof(DaysEmpty));
            Notify(nameof(History));
            Notify(nameof(HistoryEmpty));
            Notify(nameof(Detail));
            Notify(nameof(SelectedSubdetail));
            Notify(nameof(ActionGuidance));
            Notify(nameof(HasActionGuidance));
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
