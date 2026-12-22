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
        public string PlannedNote => HasProgram ? PartOfBudget(Snapshot.Planned) : "Fija el programa";
        public string EarnedDisplay => HasEarnedComparison ? Earned : "Sin avances";
        public string EarnedNote => HasEarnedComparison ? PartOfBudget(Snapshot.Earned) : "Registra avances";
        public string SpentDisplay => HasExpenses ? Spent : Mx.Money(0m);
        public string SpentNote => HasExpenses ? PartOfBudget(Snapshot.Spent) : "Sin gastos al corte";
        private string PartOfBudget(decimal value) => Snapshot.Budget == 0 ? "Sin IVA" : Mx.Percent(value / Snapshot.Budget * 100m) + " del presupuesto";
        public DateTime PeriodEnd => HasWork ? Work.EndDate.Date : DateTime.MinValue;
        public string Spi => !Frozen ? "Sin línea base" : HasEarnedComparison ? Ratio(Snapshot.Spi) : "No disponible";
        public string Cpi => !Frozen ? "Sin línea base" : HasCostComparison ? Ratio(Snapshot.Cpi) : "No disponible";
        public string SpiBadge => !Frozen ? "Borrador" : HasEarnedComparison ? Snapshot.ScheduleLabel : "Pendiente";
        public bool SpiAlert => HasEarnedComparison && Snapshot.Spi.HasValue && PerformanceSnapshot.IsLow(Snapshot.Spi);
        public bool SpiPositive => HasEarnedComparison && Snapshot.Spi.HasValue && !PerformanceSnapshot.IsLow(Snapshot.Spi);
        public string CpiBadge => !Frozen ? "Borrador" : HasCostComparison ? Snapshot.CostLabel : "Pendiente";
        public bool CpiAlert => HasCostComparison && Snapshot.Cpi.HasValue && PerformanceSnapshot.IsLow(Snapshot.Cpi);
        public bool CpiPositive => HasCostComparison && Snapshot.Cpi.HasValue && !PerformanceSnapshot.IsLow(Snapshot.Cpi);
        public string ScheduleVariance => HasEarnedComparison ? Mx.Money(Snapshot.Earned - Snapshot.Planned) : "No disponible";
        public string CostVariance => HasCostComparison ? Mx.Money(Snapshot.Earned - Snapshot.Spent) : "No disponible";
        public string EstimateAtCompletion => HasCostComparison && Snapshot.EstimateAtCompletion.HasValue ? Mx.Money(Snapshot.EstimateAtCompletion.Value) : "No disponible";
        public string EstimateToComplete => HasCostComparison && Snapshot.EstimateToComplete.HasValue ? Mx.Money(Snapshot.EstimateToComplete.Value) : "No disponible";
        public string EstimatedFinish => finish.HasValue ? Mx.Day(finish.Value) : "No disponible";
        public string EstimatedFinishNote
        {
            get
            {
                if (!finish.HasValue) return "Requiere programa fijado y avance real.";
                var days = (finish.Value - Work.EndDate.Date).Days;
                var completed = Snapshot.Earned >= Snapshot.Budget ? "Terminada " : "";
                var text = days == 0 ? "en la fecha planeada" : Mx.Quantity(Math.Abs(days)) + (Math.Abs(days) == 1 ? " día " : " días ") + (days > 0 ? "después" : "antes") + " de lo planeado";
                return completed == "" ? char.ToUpper(text[0], Mx.Culture) + text.Substring(1) : completed + text;
            }
        }
        /// <summary>Primero la conclusión; los números que la sostienen van debajo.</summary>
        public string Reading
        {
            get
            {
                if (!HasWork) return "Selecciona una obra para consultar su Curva S.";
                if (!HasProgram) return HasExpenses ? "Solo hay gastos: fija el programa para comparar." : "Fija el programa para ver la Curva S.";
                if (!HasProgress) return "Falta avance real a esta fecha para saber cómo va la obra.";
                var difference = Snapshot.Earned - Snapshot.Planned;
                var time = SpiAlert ? "La obra va atrasada: faltan " + Mx.Money(-difference) + " por ejecutar"
                    : difference > 0 && !(Snapshot.Spi <= 1.005m) ? "La obra va adelantada por " + Mx.Money(difference)
                    : "La obra va conforme al programa";
                return !HasExpenses ? time + "." : time + (Snapshot.Spent > Snapshot.Earned ? ", y se ha gastado más de lo ejecutado." : ", y el gasto está dentro de lo ejecutado.");
            }
        }
        /// <summary>Qué falta capturar para completar las tres curvas. Vacío si no falta nada.</summary>
        public string SeriesGuidance
        {
            get
            {
                if (!HasSeries) return "";
                // Lo primero que falta ya lo dice la lectura; aquí va solo lo demás.
                var missing = new List<string>();
                if (!HasProgress && !HasProgram) missing.Add("registrar avance real");
                if (!HasExpenses) missing.Add("registrar gastos");
                return missing.Count == 0 ? "" : "Para completar la comparación también falta " + string.Join(" y ", missing) + ".";
            }
        }
        public bool HasGuidance => SeriesGuidance != "";
        public string Percent => HasProgress && Snapshot.Percent.HasValue
            ? Snapshot.Percent.Value.ToString("0.##", Mx.Culture) + " % del presupuesto ejecutado"
            : "Avance ponderado no disponible";
        public static string Ratio(decimal? value) => value.HasValue
            ? value.Value.ToString("0.00", Mx.Culture)
            : "No disponible";

        private DateTime? finish;

        public ICommand Back { get; }
        public ICommand Program { get; }
        public ICommand Progress { get; }
        public ICommand CashFlow { get; }
        public ICommand Expenses { get; }
        public ICommand Pdf { get; }
        public ICommand Excel { get; }
        public ICommand WholeWork { get; }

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
            Func<ExportKind, ICommand> export = kind => new ActionCommand(async _ => await shell.Export(kind, SelectedWork, Cut.Value), _ => Snapshot != null && SelectedWork != null && Cut.HasValue && !shell.IsBusy);
            Pdf = export(ExportKind.Pdf);
            Excel = export(ExportKind.Curve);
            WholeWork = export(ExportKind.Work);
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
                Snapshot = Performance.Calculate(data.Concepts, data.Plan, data.Progress, data.Expenses, Cut.Value, Work.StartDate, Work.EndDate, data.Amounts);
                finish = Frozen ? Performance.EstimateFinish(Work, data.Concepts, data.Progress, Snapshot) : null;
            }
            else
            {
                finish = null;
                Snapshot = null;
            }
            foreach (var name in new[]
            {
                "Snapshot", "HasProgram", "HasProgress", "HasExpenses", "HasSeries", "NoSeries", "EmptyTitle", "EmptyText", "HasEarnedComparison", "HasCostComparison",
                "Planned", "Earned", "Spent", "PlannedDisplay", "PlannedNote", "EarnedDisplay", "EarnedNote", "SpentDisplay", "SpentNote",
                "Spi", "Cpi", "SpiBadge", "SpiAlert", "SpiPositive", "CpiBadge", "CpiAlert", "CpiPositive",
                "ScheduleVariance", "CostVariance",
                "EstimateAtCompletion", "EstimateToComplete", "EstimatedFinish", "EstimatedFinishNote", "PeriodEnd", "Reading", "SeriesGuidance", "HasGuidance", "Percent"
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
