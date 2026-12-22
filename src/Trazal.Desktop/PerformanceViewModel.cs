using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    public sealed class PerformanceViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private Work selectedWork;
        private DateTime? cut = DateTime.Today;

        public List<Work> Works { get; private set; } = new List<Work>();
        public Work CurrentWork => SelectedWork;
        public DateTime? CurrentCut => Cut;
        public Work Work => SelectedWork;
        public Work SelectedWork
        {
            get => selectedWork;
            set
            {
                if (value != null && !Works.Any(work => work.Id == value.Id)) return;
                if (Set(ref selectedWork, value))
                {
                    Notify(nameof(Work));
                    Notify(nameof(HasWork));
                    Load();
                }
            }
        }
        public bool HasWork => SelectedWork != null;
        private WorkData data = new WorkData();
        public bool Frozen => HasWork && data.Frozen;
        public string Baseline => !HasWork ? "Selecciona una obra para ver sus datos." :
            Frozen ? "Línea base fijada · MXN sin IVA" : "Programa en borrador · fija la línea base para comparar";

        public DateTime? Cut
        {
            get => cut;
            set { if (Set(ref cut, value)) Calculate(); }
        }
        public PerformanceSnapshot Snapshot { get; private set; }
        public bool HasProgram => Frozen && Snapshot != null && Snapshot.HasProgram;
        public bool HasProgress => HasProgram && Snapshot.HasProgress;
        public bool HasExpenses => Snapshot != null && Snapshot.HasExpenses;
        public bool HasEarnedComparison => HasProgram && HasProgress;
        public bool HasCostComparison => HasEarnedComparison && HasExpenses;

        public bool HasSeries => HasProgram || HasExpenses;
        public bool NoSeries => !HasSeries;
        public string EmptyTitle => HasWork ? "Aún no hay datos para la gráfica" : "Selecciona una obra";
        public string EmptyText => !HasWork ? "Elige una obra para ver su Curva S."
            : !Cut.HasValue ? "Elige una fecha de corte para ver su Curva S."
            : "La Curva S compara lo programado, lo ejecutado y lo gastado. Fija el programa para ver la primera curva; los avances y gastos se agregan conforme los registres.";

        public string Planned => Snapshot == null ? "—" : Mx.Money(Snapshot.Planned);
        public string Earned => Snapshot == null ? "—" : Mx.Money(Snapshot.Earned);
        public string Spent => Snapshot == null ? "—" : Mx.Money(Snapshot.Spent);
        public string PlannedDisplay => HasProgram ? Planned : "Sin línea base";
        public string PlannedNote => HasProgram ? "Planeado al corte" : "Fija el programa";
        public string EarnedDisplay => HasEarnedComparison ? Earned : "Sin avances";
        public string EarnedNote => HasEarnedComparison ? Percent : "Registra avances";
        public string SpentDisplay => HasExpenses ? Spent : Mx.Money(0m);
        public string SpentNote => HasExpenses ? "Gastos sin IVA" : "Sin gastos al corte";
        public string Spi => !Frozen ? "Sin línea base" : HasEarnedComparison ? Ratio(Snapshot.Spi) : "No disponible";
        public string Cpi => !Frozen ? "Sin línea base" : HasCostComparison ? Ratio(Snapshot.Cpi) : "No disponible";
        public string SpiBadge => !Frozen ? "Borrador"
            : !HasEarnedComparison || !Snapshot.Spi.HasValue ? "Pendiente"
            : Snapshot.Spi.Value < 0.995m ? "Atrasado"
            : Snapshot.Spi.Value > 1.005m ? "Adelantado"
            : "En tiempo";
        public bool SpiAlert => HasEarnedComparison && Snapshot.Spi.HasValue && Snapshot.Spi.Value < 0.995m;
        public bool SpiPositive => HasEarnedComparison && Snapshot.Spi.HasValue && Snapshot.Spi.Value >= 0.995m;
        public string CpiBadge => !Frozen ? "Borrador"
            : !HasCostComparison || !Snapshot.Cpi.HasValue ? "Pendiente"
            : Snapshot.Cpi.Value < 0.995m ? "Gasto supera avance"
            : Snapshot.Cpi.Value > 1.005m ? "Dentro de costo"
            : "Conforme a costo";
        public bool CpiAlert => HasCostComparison && Snapshot.Cpi.HasValue && Snapshot.Cpi.Value < 0.995m;
        public bool CpiPositive => HasCostComparison && Snapshot.Cpi.HasValue && Snapshot.Cpi.Value >= 0.995m;
        public string ScheduleVariance => HasEarnedComparison ? Mx.Money(Snapshot.Earned - Snapshot.Planned) : "No disponible";
        public string CostVariance => HasCostComparison ? Mx.Money(Snapshot.Earned - Snapshot.Spent) : "No disponible";
        public string EstimateAtCompletion => EstimateAtCompletionValue.HasValue ? Mx.Money(EstimateAtCompletionValue.Value) : "No disponible";
        public string EstimateToComplete => EstimateToCompleteValue.HasValue ? Mx.Money(EstimateToCompleteValue.Value) : "No disponible";
        public string EstimatedFinish => EstimatedFinishDate.HasValue
            ? EstimatedFinishDate.Value.ToString("dd/MM/yyyy", Mx.Culture)
            : "No disponible";
        public string Reading
        {
            get
            {
                if (!HasWork) return "Selecciona una obra para consultar su Curva S.";
                if (!HasProgram) return "Fija el programa completo para habilitar la curva planeada (PV).";
                if (!HasProgress) return "Programa disponible (PV). Registra un avance real para comparar el valor ejecutado (EV).";
                if (!HasExpenses) return "Programa y avance disponibles (PV y EV). Registra gastos para comparar el costo real (AC).";
                return (Snapshot.Earned < Snapshot.Planned ? "Avance por debajo del programa" :
                    Snapshot.Earned > Snapshot.Planned ? "Avance por encima del programa" : "Avance conforme al programa") +
                    (Snapshot.Spent > Snapshot.Earned ? " · Gastos superiores al valor ejecutado." : " · Gastos dentro del valor ejecutado.");
            }
        }
        public string SeriesGuidance
        {
            get
            {
                var missing = new List<string>();
                if (!HasProgram) missing.Add("PV: fija el programa completo.");
                if (!HasProgress) missing.Add("EV: registra un avance al corte.");
                if (!HasExpenses) missing.Add("AC: registra gastos hasta el corte.");
                return missing.Count == 0 ? "Las tres series están disponibles al corte." : string.Join("  ·  ", missing);
            }
        }
        public string Percent => HasProgress && Snapshot.Percent.HasValue
            ? Snapshot.Percent.Value.ToString("0.##", Mx.Culture) + " % del presupuesto ejecutado"
            : "Avance ponderado no disponible";
        public static string Ratio(decimal? value) => value.HasValue
            ? value.Value.ToString("0.00", Mx.Culture)
            : "No disponible";

        private decimal? EstimateAtCompletionValue => HasCostComparison && Snapshot.Cpi.HasValue && Snapshot.Cpi.Value > 0
            ? (decimal?)(Snapshot.Budget / Snapshot.Cpi.Value)
            : null;
        private decimal? EstimateToCompleteValue => EstimateAtCompletionValue.HasValue
            ? (decimal?)(EstimateAtCompletionValue.Value - Snapshot.Spent)
            : null;
        private DateTime? actualCompletionDate;
        private DateTime? EstimatedFinishDate
        {
            get
            {
                if (!HasEarnedComparison) return null;
                if (actualCompletionDate.HasValue) return actualCompletionDate.Value;
                if (!Snapshot.Spi.HasValue || Snapshot.Spi.Value <= 0) return null;
                // Scale inclusive calendar duration by current SPI; this is an indicative projection.
                var durationDays = (decimal)((Work.EndDate.Date - Work.StartDate.Date).Days + 1);
                var projectedDays = Math.Max(1m, decimal.Ceiling(durationDays / Snapshot.Spi.Value));
                var offsetDays = projectedDays - 1m;
                var availableDays = (DateTime.MaxValue.Date - Work.StartDate.Date).TotalDays;
                if (offsetDays > (decimal)availableDays) return null;
                return Work.StartDate.Date.AddDays((double)offsetDays);
            }
        }

        public ICommand Back { get; }
        public ICommand Program { get; }
        public ICommand Progress { get; }
        public ICommand CashFlow { get; }
        public ICommand Expenses { get; }
        public ICommand Pdf { get; }
        public ICommand Excel { get; }

        public PerformanceViewModel(ShellViewModel shell, LocalStore store) : this(shell, store, null, null) { }

        public PerformanceViewModel(ShellViewModel shell, LocalStore store, Work work, DateTime? cutDate = null)
        {
            this.shell = shell;
            this.store = store;
            if (cutDate.HasValue) cut = cutDate.Value.Date;

            Back = new ActionCommand(_ => { if (SelectedWork != null) shell.OpenWork(SelectedWork); }, _ => SelectedWork != null);
            Program = new ActionCommand(_ => { if (SelectedWork != null) shell.OpenProgram(SelectedWork); }, _ => SelectedWork != null);
            Progress = new ActionCommand(_ => { if (SelectedWork != null) shell.OpenAvanceReal(SelectedWork, Cut); }, _ => SelectedWork != null);
            CashFlow = new ActionCommand(_ => { if (SelectedWork != null) shell.OpenFlujo(SelectedWork); }, _ => SelectedWork != null);
            Expenses = new ActionCommand(_ => { if (SelectedWork != null) shell.OpenExpenses(SelectedWork); }, _ => SelectedWork != null);
            Pdf = new ActionCommand(async _ => await shell.ExportReport(SelectedWork, Cut.Value, true), _ => Snapshot != null && SelectedWork != null && Cut.HasValue && !shell.IsBusy);
            Excel = new ActionCommand(async _ => await shell.ExportReport(SelectedWork, Cut.Value, false), _ => Snapshot != null && SelectedWork != null && Cut.HasValue && !shell.IsBusy);
            selectedWork = work;
            Reload();
        }

        public void Reload()
        {
            Works = store.GetWorks().OrderBy(item => item.Title).ThenBy(item => item.Id).ToList();
            selectedWork = selectedWork == null ? Works.FirstOrDefault() : Works.FirstOrDefault(item => item.Id == selectedWork.Id);
            Notify(nameof(Works));
            Notify(nameof(SelectedWork));
            Notify(nameof(Work));
            Notify(nameof(HasWork));
            Load();
        }

        private void Load()
        {
            data = HasWork ? store.ReadWorkData(Work.Id, WorkParts.All & ~(WorkParts.Incomes | WorkParts.Changes)) : new WorkData();
            Notify(nameof(Frozen));
            Notify(nameof(Baseline));
            Calculate();
        }

        private void Calculate()
        {
            if (HasWork && Cut.HasValue)
            {
                actualCompletionDate = Scheduling.WorkActualDatesFor(data.Concepts, data.Progress.Where(p => p.Date.Date <= Cut.Value.Date).ToList()).EndDate;
                Snapshot = Performance.Calculate(data.Concepts, data.Plan, data.Progress, data.Expenses, Cut.Value, Work.StartDate, Work.EndDate, data.Amounts);
            }
            else
            {
                actualCompletionDate = null;
                Snapshot = null;
            }
            foreach (var name in new[]
            {
                "Snapshot", "HasProgram", "HasProgress", "HasExpenses", "HasSeries", "NoSeries", "EmptyTitle", "EmptyText", "HasEarnedComparison", "HasCostComparison",
                "Planned", "Earned", "Spent", "PlannedDisplay", "PlannedNote", "EarnedDisplay", "EarnedNote", "SpentDisplay", "SpentNote",
                "Spi", "Cpi", "SpiBadge", "SpiAlert", "SpiPositive", "CpiBadge", "CpiAlert", "CpiPositive",
                "ScheduleVariance", "CostVariance",
                "EstimateAtCompletion", "EstimateToComplete", "EstimatedFinish", "Reading", "SeriesGuidance", "Percent"
            })
                Notify(name);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public sealed partial class ShellViewModel
    {
        public bool IsBusy => busy;

        public void OpenPerformance(Work work, DateTime? cut = null) => Safe(() =>
        {
            Page = new PerformanceViewModel(this, store, work, cut);
            Location = "Curva S";
        });

        private void OpenPerformance()
        {
            Page = new PerformanceViewModel(this, store, CurrentWork);
            Location = "Curva S";
        }
    }
}
