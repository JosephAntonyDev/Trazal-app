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
        public HashSet<DateTime> RecordedProgressDates { get; set; } = new HashSet<DateTime>();

        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Unit => Concept.Unit;
        public string PlannedPeriod => Concept.PlannedStartDate.ToString("dd/MM/yy", CultureInfo.GetCultureInfo("es-MX")) + " – " + Concept.PlannedEndDate.ToString("dd/MM/yy", CultureInfo.GetCultureInfo("es-MX"));
        public decimal Quantity => Concept.Quantity;
        public decimal Scheduled { get; set; }
        public decimal Planned { get; set; }
        public decimal Actual { get; set; }
        public decimal Percent => Quantity > 0 ? Actual / Quantity * 100 : 0;
        public decimal PlannedPercent => Quantity > 0 ? Planned / Quantity * 100 : 0;
        public string State => Actual == Quantity ? "Completado · 100 %" : Actual > Planned ? "Adelantado" : Actual < Planned ? "Atrasado" : "Conforme al programa";
        public bool MoneyPending { get; set; }
        public bool Complete => Scheduled == Quantity && !MoneyPending;
        public string Coverage => Complete ? "Completo" : Scheduled > Quantity ? "Excede" :
            Scheduled == Quantity ? "Falta importe" : "Pendiente";
        public decimal PlannedQuantityOn(DateTime date) => PlanDays.Where(day => day.Date.Date == date.Date).Sum(day => day.Quantity);

        public TimelineCellState ProgressStateOn(DateTime date)
        {
            if (Work == null || date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date)
                return TimelineCellState.OutsideWork;
            return RecordedProgressDates.Contains(date.Date) ? TimelineCellState.ProgressRecorded : TimelineCellState.NoProgress;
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
                    Notify(nameof(State));
                    Notify(nameof(CompactStatus));
                    Notify(nameof(ActionGuidance));
                    Notify(nameof(HasActionGuidance));
                }
            }
        }
        public bool Editable => !Frozen && IsPlan;
        public string Title => IsProgress ? "Avance real" : "Programa de obra";
        public string State => Frozen ? "Programa fijado · línea base protegida" : "Borrador · completa la distribución de cada concepto";
        public string CompactStatus => (Frozen ? "🔒 Programa fijado · " : "Borrador · ") +
            (Rows == null ? "" : Rows.Count(row => row.Complete) + " de " + Rows.Count + (Rows.Count == 1 ? " concepto completo" : " conceptos completos"));
        public DateTime? Cut
        {
            get => cut;
            set
            {
                var normalized = value;
                if (normalized.HasValue && Work != null)
                {
                    if (normalized.Value.Date < Work.StartDate.Date) normalized = Work.StartDate.Date;
                    if (normalized.Value.Date > Work.EndDate.Date) normalized = Work.EndDate.Date;
                }
                if (Set(ref cut, normalized)) Refresh();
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
                        ? "Completa la distribución de " + pending + (pending == 1 ? " concepto pendiente" : " conceptos pendientes") + " para habilitar «Fijar programa»."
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
            cut = cutDate ?? DateTime.Today;
            NormalizeCut();
            LoadWorkData();

            Back = new ActionCommand(_ => shell.OpenWork(Work));
            Switch = new ActionCommand(_ => shell.OpenProgram(Work, !IsProgress, Selected?.Concept.Id, Cut));
            AddConcept = new ActionCommand(_ => shell.EditConcept(Work, null, Reload), _ => Editable);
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
            Frozen = store.IsFrozen(Work.Id);
            money = store.GetAmounts(Work.Id);
            plan = store.GetPlan(Work.Id);
            progress = store.GetProgress(Work.Id);
        }

        private void NormalizeCut()
        {
            if (!cut.HasValue || Work == null) return;
            if (cut.Value.Date < Work.StartDate.Date) cut = Work.StartDate.Date;
            if (cut.Value.Date > Work.EndDate.Date) cut = Work.EndDate.Date;
        }

        private void RebuildTimelineDays()
        {
            var start = Work.StartDate.Date;
            var end = Work.EndDate.Date;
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
            Rows = concepts.Select(concept =>
            {
                var conceptPlan = plan.Where(day => day.ConceptId == concept.Id).ToList();
                var conceptProgress = progress.Where(entry => entry.ConceptId == concept.Id).ToList();
                return new ProgramRow
                {
                    Work = Work,
                    Concept = concept,
                    PlanDays = conceptPlan,
                    RecordedProgressDates = new HashSet<DateTime>(conceptProgress.Select(entry => entry.Date.Date)),
                    MoneyPending = amounts.Contains(concept.Id) && amounts[concept.Id].Sum(day => day.Amount) != concept.Amount,
                    Scheduled = conceptPlan.Sum(day => day.Quantity),
                    Planned = conceptPlan.Where(day => Cut.HasValue && day.Date <= Cut.Value.Date).Sum(day => day.Quantity),
                    Actual = Cut.HasValue ? Scheduling.ActualAt(conceptProgress, Cut.Value) : 0
                };
            }).ToList();
            Selected = Rows.FirstOrDefault(row => row.Concept.Id == selectedId) ?? Rows.FirstOrDefault();
            Notify(nameof(Rows));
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
