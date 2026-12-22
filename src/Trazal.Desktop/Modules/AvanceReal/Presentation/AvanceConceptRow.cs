using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public enum TimelineCellState
    {
        OutsideWork,
        NoProgress,
        ProgressRecorded,
        PlannedQuantity,
        PlannedAmount,
        /// <summary>En Avance real: había trabajo programado y no se midió ese día.</summary>
        PlannedDay
    }

    public enum ConceptStatus { Late, OnTime, Ahead, Pending, Done }

    /// <summary>Un concepto comparado con su programa a la fecha de corte.</summary>
    public sealed class AvanceConceptRow : Observable, ITimelineRow
    {
        private Dictionary<DateTime, decimal> quantityByDay;
        private HashSet<DateTime> moneyDays;

        public Concept Concept { get; set; }
        public Work Work { get; set; }
        public bool Frozen { get; set; }
        public List<PlannedDay> Plan { get; set; } = new List<PlannedDay>();
        public List<PlannedAmount> Amounts { get; set; } = new List<PlannedAmount>();
        /// <summary>Mediciones de la más antigua a la más reciente.</summary>
        public List<ProgressEntry> History { get; set; } = new List<ProgressEntry>();
        public HashSet<DateTime> RecordedProgressDates { get; set; } = new HashSet<DateTime>();
        public ICommand Capture { get; set; }

        public decimal ExecutedQuantity { get; private set; }
        public decimal PlannedQuantity { get; private set; }
        public decimal PlannedAmount { get; private set; }
        public ActualDates ActualDates { get; private set; } = new ActualDates();
        public ConceptStatus Status { get; private set; } = ConceptStatus.Pending;

        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Unit => Concept.Unit;
        public decimal TotalQuantity => Concept.Quantity;
        public decimal ExecutedAmount => Scheduling.ValueAt(Concept, ExecutedQuantity);
        public decimal Difference => ExecutedAmount - PlannedAmount;
        /// <summary>Ya se midió el 100 %, aunque sea después del corte que se consulta: no admite más capturas.</summary>
        public bool Finished => History.Count > 0 && History[History.Count - 1].Quantity >= Concept.Quantity;
        public bool CanCapture => Frozen && !Finished;
        public bool IsLate => Status == ConceptStatus.Late;

        public decimal Percent => Share(ExecutedQuantity, TotalQuantity);
        public decimal PlannedPercent => Concept.Amount > 0 ? Share(PlannedAmount, Concept.Amount) : Share(PlannedQuantity, TotalQuantity);
        public double BarValue => (double)Percent;
        public double BarPlan => Frozen ? (double)PlannedPercent : double.NaN;
        public string PercentDisplay => Mx.Percent(Percent);
        public string PlannedDisplay => Frozen ? "Programa: " + Mx.Percent(PlannedPercent) : "Programa sin fijar";
        public string BarDescription => Code + ": ejecutado " + PercentDisplay + ". " + PlannedDisplay + ".";

        public string QuantityDisplay => Mx.Quantity(ExecutedQuantity) + " de " + Mx.Quantity(TotalQuantity) + " " + Unit;
        public string RemainingDisplay => ExecutedQuantity >= TotalQuantity ? "Completo" : "Faltan " + Mx.Quantity(TotalQuantity - ExecutedQuantity) + " " + Unit;
        public string ExecutedAmountDisplay => Mx.Money(ExecutedAmount);
        public string DifferenceDisplay => !Frozen ? "" : Difference == 0 ? "Igual al programa"
            : (Difference > 0 ? "+" : "") + Mx.Money(Difference) + " vs. programa";

        public string StatusLabel => LabelOf(Status);
        public string StatusNote
        {
            get
            {
                if (ActualDates.EndDate.HasValue)
                    return ActualDates.StartDate == ActualDates.EndDate ? "El " + Mx.Day(ActualDates.EndDate.Value)
                        : Mx.Period(ActualDates.StartDate.Value, ActualDates.EndDate.Value);
                if (ActualDates.StartDate.HasValue) return "Inició el " + Mx.Day(ActualDates.StartDate.Value);
                return (IsLate ? "Debía iniciar el " : "Inicia el ") + Mx.Day(FirstPlannedDay);
            }
        }

        private DateTime FirstPlannedDay => Plan.Count > 0 ? Plan.Min(day => day.Date) : Concept.PlannedStartDate;

        public static string LabelOf(ConceptStatus status)
        {
            switch (status)
            {
                case ConceptStatus.Late: return "Atrasado";
                case ConceptStatus.OnTime: return "En tiempo";
                case ConceptStatus.Ahead: return "Adelantado";
                case ConceptStatus.Done: return "Terminado";
                default: return "Por iniciar";
            }
        }

        /// <summary>Un decimal, sin mostrar 100 % mientras falte algo ni 0 % si ya hay algo.</summary>
        public static decimal Share(decimal part, decimal total)
        {
            if (total <= 0 || part <= 0) return 0m;
            if (part >= total) return 100m;
            return Math.Max(0.1m, Math.Min(99.9m, Math.Round(part / total * 100m, 1)));
        }

        /// <summary>Recalcula solo lo que depende de la fecha de corte.</summary>
        public void ApplyCut(DateTime cut)
        {
            ExecutedQuantity = Scheduling.ActualAt(History, cut);
            PlannedQuantity = Plan.Where(day => day.Date.Date <= cut).Sum(day => day.Quantity);
            PlannedAmount = Amounts.Where(day => day.Date.Date <= cut).Sum(day => day.Amount);
            ActualDates = Scheduling.ActualDatesFor(Concept, History.Where(entry => entry.Date.Date <= cut));
            Status = Evaluate();
            // Un nombre vacío actualiza todos los datos de la fila en un solo aviso.
            Notify("");
        }

        private ConceptStatus Evaluate()
        {
            if (ExecutedQuantity >= TotalQuantity) return ConceptStatus.Done;
            // Sin precio no hay importe que comparar: se usan las cantidades.
            var planned = Concept.Amount > 0 ? PlannedAmount : PlannedQuantity;
            var executed = Concept.Amount > 0 ? ExecutedAmount : ExecutedQuantity;
            if (!Frozen || planned <= 0) return Frozen && ExecutedQuantity > 0 ? ConceptStatus.Ahead : ConceptStatus.Pending;
            var index = executed / planned;
            return PerformanceSnapshot.IsLow(index) ? ConceptStatus.Late : index > 1.005m ? ConceptStatus.Ahead : ConceptStatus.OnTime;
        }

        private decimal PlannedOn(DateTime date)
        {
            if (quantityByDay == null) quantityByDay = Plan.GroupBy(day => day.Date.Date).ToDictionary(day => day.Key, day => day.Sum(x => x.Quantity));
            return quantityByDay.TryGetValue(date, out var quantity) ? quantity : 0m;
        }

        private bool HasPlan(DateTime date)
        {
            if (PlannedOn(date) > 0) return true;
            if (moneyDays == null) moneyDays = new HashSet<DateTime>(Amounts.Where(day => day.Amount > 0).Select(day => day.Date.Date));
            return moneyDays.Contains(date);
        }

        public TimelineCellState TimelineState(DateTime date)
        {
            if (RecordedProgressDates.Contains(date.Date)) return TimelineCellState.ProgressRecorded;
            if (Work == null || date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date) return TimelineCellState.OutsideWork;
            return HasPlan(date.Date) ? TimelineCellState.PlannedDay : TimelineCellState.NoProgress;
        }

        public string TimelineText(DateTime date)
        {
            if (!RecordedProgressDates.Contains(date.Date)) return "";
            var entry = History.FirstOrDefault(item => item.Date.Date == date.Date);
            return entry == null ? "" : Mx.Percent(Share(entry.Quantity, TotalQuantity));
        }

        public string TimelineDescription(DateTime date)
        {
            var label = Mx.Day(date) + " · ";
            var planned = PlannedOn(date.Date);
            var plan = planned > 0 ? "programado " + Mx.Quantity(planned) + " " + Unit : HasPlan(date.Date) ? "con importe programado" : "";
            switch (TimelineState(date))
            {
                case TimelineCellState.ProgressRecorded:
                    var index = History.FindIndex(item => item.Date.Date == date.Date);
                    if (index < 0) return label + "avance registrado";
                    var entry = History[index];
                    var added = entry.Quantity - (index > 0 ? History[index - 1].Quantity : 0m);
                    return label + "avance registrado: " + Mx.Quantity(entry.Quantity) + " de " + Mx.Quantity(TotalQuantity) + " " + Unit + " ("
                        + Mx.Percent(Share(entry.Quantity, TotalQuantity)) + "), +" + Mx.Quantity(added) + " en este registro"
                        + (plan == "" ? "" : " · " + plan) + (string.IsNullOrWhiteSpace(entry.Note) ? "" : "\n" + entry.Note.Trim());
                case TimelineCellState.PlannedDay: return label + plan + ", sin avance registrado ese día";
                case TimelineCellState.NoProgress: return label + "sin trabajo programado";
                default: return label + "fuera del periodo de la obra";
            }
        }
    }

    /// <summary>Una medición guardada y lo que sumó respecto a la anterior.</summary>
    public sealed class AvanceHistoryRow : Observable
    {
        public ProgressEntry Entry { get; set; }
        public Concept Concept { get; set; }
        public decimal IncrementQuantity { get; set; }
        /// <summary>Importe que agregó este registro, a precio de presupuesto.</summary>
        public decimal Increment { get; set; }
        public bool AfterCut { get; private set; }

        public DateTime Date => Entry.Date;
        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Note => string.IsNullOrWhiteSpace(Entry.Note) ? "—" : Entry.Note.Trim();
        public string PercentDisplay => Mx.Percent(AvanceConceptRow.Share(Entry.Quantity, Concept.Quantity));
        public string QuantityDisplay => Mx.Quantity(Entry.Quantity) + " de " + Mx.Quantity(Concept.Quantity) + " " + Concept.Unit;
        public string IncrementDisplay => "+" + Mx.Money(Increment);
        public string IncrementQuantityDisplay => "+" + Mx.Quantity(IncrementQuantity) + " " + Concept.Unit;

        public void ApplyCut(DateTime cut)
        {
            var after = Entry.Date.Date > cut;
            if (after == AfterCut) return;
            AfterCut = after;
            Notify(nameof(AfterCut));
        }
    }

    /// <summary>Filtro por estado con su cuenta. Se conserva al cambiar el corte para no perder el foco del teclado.</summary>
    public sealed class StatusFilter : Observable
    {
        private int count;
        private bool active;
        public ConceptStatus? Status { get; set; }
        public ICommand Select { get; set; }
        public string Name => !Status.HasValue ? "Todos" : AvanceConceptRow.LabelOf(Status.Value)
            + (Status == ConceptStatus.OnTime || Status == ConceptStatus.Pending ? "" : "s");
        public string Label => Name + " (" + count + ")";
        public int Count { get => count; set { if (Set(ref count, value)) { Notify(nameof(Label)); Notify(nameof(IsVisible)); } } }
        public bool IsActive { get => active; set { if (Set(ref active, value)) Notify(nameof(IsVisible)); } }
        public bool IsVisible => count > 0 || active || !Status.HasValue;
    }
}
