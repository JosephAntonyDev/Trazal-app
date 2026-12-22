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
    public sealed class ProgramRow : Observable, ITimelineRow
    {
        private readonly bool showsProgress;
        private readonly HashSet<DateTime> recordedDates;
        private Dictionary<DateTime, decimal> quantityByDate;
        private Dictionary<DateTime, decimal> amountByDate;

        public Work Work { get; }
        public Concept Concept { get; }
        public List<PlannedDay> PlanDays { get; }
        public List<PlannedAmount> EffectiveAmounts { get; }
        public List<PlannedAmount> IndependentAmounts { get; }
        public List<ProgressEntry> History { get; }
        public bool HasIndependentMoney => IndependentAmounts.Count > 0;

        public ProgramRow(Work work, Concept concept, bool showsProgress, IEnumerable<PlannedDay> plan, IEnumerable<PlannedAmount> independent, IEnumerable<PlannedAmount> effective, IEnumerable<ProgressEntry> history)
        {
            Work = work;
            Concept = concept;
            this.showsProgress = showsProgress;
            PlanDays = plan.OrderBy(day => day.Date).ToList();
            IndependentAmounts = independent.ToList();
            EffectiveAmounts = effective.ToList();
            History = history.OrderByDescending(entry => entry.Date).ToList();
            recordedDates = new HashSet<DateTime>(History.Select(entry => entry.Date.Date));
            Scheduled = PlanDays.Sum(day => day.Quantity);
            MoneyPending = HasIndependentMoney && IndependentAmounts.Sum(day => day.Amount) != concept.Amount;
        }

        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Unit => Concept.Unit;
        public string PlannedPeriod => Concept.PlannedStartDate.ToString("dd/MM/yy", Mx.Culture) + " – " + Concept.PlannedEndDate.ToString("dd/MM/yy", Mx.Culture);
        public decimal Quantity => Concept.Quantity;
        public string QuantityDisplay => Mx.Quantity(Quantity) + " " + Unit;
        public string UnitPriceDisplay => "$" + Concept.UnitPrice.ToString("#,##0.00##", Mx.Culture);
        public string AmountDisplay => Mx.Money(Concept.Amount);
        public string Duration
        {
            get
            {
                var days = (Concept.PlannedEndDate.Date - Concept.PlannedStartDate.Date).Days + 1;
                return days == 1 ? "1 día" : Mx.Quantity(days) + " días";
            }
        }
        /// <summary>Primer día con algo programado; si no hay, el inicio del concepto.</summary>
        public DateTime FirstDay => PlanDays.Select(day => day.Date).Concat(EffectiveAmounts.Select(day => day.Date))
            .DefaultIfEmpty(Concept.PlannedStartDate).Min().Date;
        public decimal Scheduled { get; }
        public decimal Planned { get; private set; }
        public decimal PlannedMoney { get; private set; }
        public decimal Actual { get; private set; }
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
        public bool MoneyPending { get; }
        public bool Complete => Scheduled == Quantity && !MoneyPending;
        public string Coverage => Complete ? "Completo" : Scheduled > Quantity ? "Excede" :
            Scheduled == Quantity ? "Falta importe" : "Pendiente";

        /// <summary>Recalcula solo lo que depende de la fecha de corte.</summary>
        public void ApplyCut(DateTime? cut)
        {
            Planned = cut.HasValue ? PlanDays.Where(day => day.Date <= cut.Value.Date).Sum(day => day.Quantity) : 0;
            PlannedMoney = cut.HasValue ? EffectiveAmounts.Where(day => day.Date <= cut.Value.Date).Sum(day => day.Amount) : 0;
            Actual = cut.HasValue ? Scheduling.ActualAt(History, cut.Value) : 0;
            Notify(nameof(PlannedPercent));
            Notify(nameof(Percent));
            Notify(nameof(Actual));
            Notify(nameof(State));
        }

        public decimal PlannedQuantityOn(DateTime date)
        {
            if (quantityByDate == null)
                quantityByDate = PlanDays.GroupBy(day => day.Date.Date).ToDictionary(group => group.Key, group => group.Sum(day => day.Quantity));
            return quantityByDate.TryGetValue(date.Date, out var quantity) ? quantity : 0;
        }

        public decimal PlannedAmountOn(DateTime date)
        {
            if (amountByDate == null)
                amountByDate = EffectiveAmounts.GroupBy(day => day.Date.Date).ToDictionary(group => group.Key, group => group.Sum(day => day.Amount));
            return amountByDate.TryGetValue(date.Date, out var amount) ? amount : 0;
        }

        private bool HasMoneyOnly(DateTime date) => HasIndependentMoney && PlannedAmountOn(date) > 0;

        public TimelineCellState TimelineState(DateTime date)
        {
            if (!showsProgress)
                return PlannedQuantityOn(date) > 0 ? TimelineCellState.PlannedQuantity
                    : HasMoneyOnly(date) ? TimelineCellState.PlannedAmount : TimelineCellState.OutsideWork;
            if (recordedDates.Contains(date.Date)) return TimelineCellState.ProgressRecorded;
            return date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date ? TimelineCellState.OutsideWork : TimelineCellState.NoProgress;
        }

        public string TimelineText(DateTime date)
        {
            if (showsProgress) return "";
            var quantity = PlannedQuantityOn(date);
            return quantity > 0 ? quantity.ToString("0.####", Mx.Culture) : HasMoneyOnly(date) ? "$" : "";
        }

        public string TimelineDescription(DateTime date)
        {
            var label = Mx.Day(date) + " · ";
            if (showsProgress)
                switch (TimelineState(date))
                {
                    case TimelineCellState.NoProgress: return label + "sin registro de avance";
                    case TimelineCellState.ProgressRecorded: return label + "avance registrado";
                    default: return label + "fuera del periodo planeado de la obra";
                }

            var quantity = PlannedQuantityOn(date);
            var amount = PlannedAmountOn(date);
            var units = quantity.ToString("0.####", Mx.Culture) + " " + Unit;
            if (quantity > 0 && amount > 0) return label + units + " · " + Mx.Money(amount) + " sin IVA";
            if (quantity > 0) return label + units + " planeados";
            if (amount > 0) return label + "Importe programado: " + Mx.Money(amount) + " sin IVA";
            return label + "sin cantidad ni importe planeado";
        }

        public override string ToString() => Code + " · " + Description;
    }

    public sealed class ProgramViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private List<Work> works;
        private readonly bool allowWorkSelection;
        private Work work;
        private bool frozen;
        private DateTime? cut = DateTime.Today;
        private ProgramRow selected;
        private int completeRows;
        private List<TimelineDay> timelineDays = new List<TimelineDay>();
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
                Load();
            }
        }
        public Work CurrentWork => Work;
        public DateTime? CurrentCut => Cut;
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
            (Rows == null ? "" : completeRows + " de " + Rows.Count + (Rows.Count == 1 ? " concepto completo" : " conceptos completos"));
        public DateTime? Cut
        {
            get => cut;
            set
            {
                if (Set(ref cut, value?.Date)) ApplyCut();
            }
        }
        public List<TimelineDay> TimelineDays { get => timelineDays; private set => Set(ref timelineDays, value); }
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
                    NotifySelection();
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }
        public bool HasSelection => Selected != null;
        public List<PlannedAmount> Independent => Selected?.IndependentAmounts ?? new List<PlannedAmount>();
        public List<PlannedAmount> AmountDays => Selected?.EffectiveAmounts ?? new List<PlannedAmount>();
        public string AmountSummary
        {
            get
            {
                if (Selected == null) return "";
                var assigned = AmountDays.Sum(a => a.Amount);
                return (Selected.HasIndependentMoney ? "Importes independientes" : "Según cantidades") +
                    " · " + Mx.Money(assigned) + " · Pendiente " + Mx.Money(Selected.Concept.Amount - assigned);
            }
        }
        public ICommand SpreadMoney { get; }
        public ICommand SingleMoney { get; }
        public ICommand EditMoney { get; }
        public ICommand ResetMoney { get; }

        public List<PlannedDay> Days => Selected?.PlanDays ?? new List<PlannedDay>();
        public bool DaysEmpty => Days.Count == 0;
        public List<ProgressEntry> History => Selected?.History ?? new List<ProgressEntry>();
        public bool HistoryEmpty => History.Count == 0;
        public string Detail => Selected == null ? "Selecciona un concepto en la tabla" : Selected.Code + " · " + Mx.Quantity(Selected.Quantity) + " " + Selected.Unit + " contratados";
        public string SelectedSubdetail
        {
            get
            {
                if (Selected == null) return "Haz clic en una fila de la tabla para consultar o ajustar su desglose diario.";
                if (IsProgress)
                    return "Ejecutado al corte: " + Mx.Quantity(Selected.Actual) + " " + Selected.Unit + " (" + Selected.Percent.ToString("0.##", Mx.Culture) + " %)";
                var remaining = Selected.Quantity - Selected.Scheduled;
                return remaining == 0m
                    ? "Distribución completa (" + Mx.Quantity(Selected.Scheduled) + " " + Selected.Unit + ")"
                    : "Distribuido: " + Mx.Quantity(Selected.Scheduled) + " " + Selected.Unit + " · Pendiente: " + Mx.Quantity(remaining) + " " + Selected.Unit;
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
                    var pending = Rows.Count - completeRows;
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
        public string Summary => Rows == null ? "" : Rows.Count + (Rows.Count == 1 ? " concepto · " : " conceptos · ") + completeRows + " con programa completo";
        public string Totals
        {
            get
            {
                if (Rows == null || !Cut.HasValue) return "Selecciona la fecha de corte.";
                var planned = Rows.Sum(row => row.PlannedMoney);
                var actual = Rows.Sum(row => row.ExecutedMoney);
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
        public ICommand ImportCommand { get; }
        public ICommand Record { get; }

        public ProgramViewModel(ShellViewModel shell, LocalStore store, Work work, bool actual, string selectedId = null, DateTime? cutDate = null, bool allowWorkSelection = false)
        {
            this.shell = shell;
            this.store = store;
            this.allowWorkSelection = allowWorkSelection;
            this.work = work;
            IsProgress = actual;
            cut = (cutDate ?? DateTime.Today).Date;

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
            Freeze = new ActionCommand(_ => shell.ApproveProgram(this), _ => !Frozen && Rows.Count > 0 && completeRows == Rows.Count);
            ImportCommand = new ActionCommand(_ => shell.OpenDataImport(Work, ImportTarget.Program), _ => CanFreeze && Rows.Count > 0);
            Record = new ActionCommand(_ => shell.RecordProgress(this), _ => Frozen && Selected != null && Cut.HasValue && Selected.Actual < Selected.Quantity);

            Reload();
            if (selectedId != null)
                Selected = Rows.FirstOrDefault(row => row.Concept.Id == selectedId) ?? Rows.FirstOrDefault();
        }

        public void Reload() => Reload(cut);

        public void Reload(DateTime? nextCut)
        {
            Set(ref cut, nextCut?.Date, nameof(Cut));
            works = allowWorkSelection ? store.GetWorks() : null;
            Load();
            Notify(nameof(Works));
            Notify(nameof(SelectedWork));
            Notify(nameof(WorkSelectorVisible));
        }

        // Una sola lectura: plan, importes, avances e historial corresponden al mismo instante.
        private void Load()
        {
            var data = store.ReadWorkData(Work.Id, WorkParts.All & ~(WorkParts.Expenses | WorkParts.Incomes));
            var latest = (allowWorkSelection ? works.FirstOrDefault(item => item.Id == Work.Id) : null) ?? data.Work ?? Work;
            if (!allowWorkSelection) works = new List<Work> { latest };
            Work = latest;
            Frozen = data.Frozen;
            Changes = data.Changes;

            var plan = data.Plan.ToLookup(day => day.ConceptId);
            var independent = data.Amounts.ToLookup(day => day.ConceptId);
            var effective = Scheduling.EffectiveAmounts(data.Concepts, data.Plan, data.Amounts).ToLookup(day => day.ConceptId);
            var progress = data.Progress.ToLookup(entry => entry.ConceptId);
            var selectedId = Selected?.Concept.Id;
            Rows = data.Concepts.Select(c => new ProgramRow(Work, c, IsProgress, plan[c.Id], independent[c.Id], effective[c.Id], progress[c.Id])).ToList();
            completeRows = Rows.Count(row => row.Complete);
            foreach (var row in Rows) row.ApplyCut(cut);

            TimelineMessage = "";
            TimelineDays = IsProgress ? TimelineDay.Range(Work, data.Progress) : TimelineDay.Range(Work.StartDate, Work.EndDate);
            if (TimelineDays.Count == 0) TimelineMessage = TimelineDay.TooLong;
            Notify(nameof(Rows));
            Selected = Rows.FirstOrDefault(row => row.Concept.Id == selectedId) ?? Rows.FirstOrDefault();
            Notify(nameof(Changes));
            Notify(nameof(ChangesEmpty));
            Notify(nameof(Empty));
            Notify(nameof(TimelineUnavailable));
            Notify(nameof(Summary));
            Notify(nameof(CompactStatus));
            NotifyCut();
        }

        private void ApplyCut()
        {
            foreach (var row in Rows) row.ApplyCut(cut);
            NotifyCut();
        }

        private void NotifyCut()
        {
            Notify(nameof(Totals));
            Notify(nameof(SelectedSubdetail));
            Notify(nameof(ActionGuidance));
            Notify(nameof(HasActionGuidance));
            CommandManager.InvalidateRequerySuggested();
        }

        private void NotifySelection()
        {
            Notify(nameof(HasSelection));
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
        }
    }
}
