using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.FlujoEfectivo.Presentation
{
    public sealed class FlujoViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private List<Work> works = new List<Work>();
        private DateTime? cutDate = DateTime.Today;
        private Work selectedWork;
        private decimal selectedWorkBudget;
        private decimal earnedValueAtCut;
        private WorkData data = new WorkData();
        private ILookup<string, ProgressEntry> progress;

        public List<Expense> Items { get; private set; } = new List<Expense>();
        public List<Work> Works => works;
        public Work CurrentWork => selectedWork;
        public DateTime? CurrentCut => null;

        public Work SelectedWork
        {
            get => selectedWork;
            set
            {
                if (value == null || selectedWork?.Id == value.Id) return;
                var resolved = works.FirstOrDefault(w => w.Id == value.Id);
                if (resolved == null) return;
                selectedWork = resolved;
                sales = "";
                Notify(nameof(Sales));
                Notify(nameof(SelectedWork));
                Load();
            }
        }

        public DateTime? CutDate
        {
            get => cutDate;
            set
            {
                if (Set(ref cutDate, value?.Date)) ApplyRange();
            }
        }

        public List<Income> Receipts { get; private set; } = new List<Income>();
        public ICommand AddIncome { get; }
        public ICommand EditIncome { get; }
        public ICommand AddExpense { get; }
        public ICommand EditExpense { get; }
        public ICommand UsePeriodCollectedSales { get; }
        public ICommand UseAccumulatedCollectedSales { get; }
        public ICommand UseEarnedValueSales { get; }

        private DateTime? from;
        public DateTime? From
        {
            get => from;
            set { if (Set(ref from, value?.Date)) ApplyRange(); }
        }

        public bool HasInvalidRange => from.HasValue && cutDate.HasValue && from.Value.Date > cutDate.Value.Date;
        public string RangeWarning => HasInvalidRange
            ? "La fecha «Desde» es posterior a la fecha de corte. Ajusta el intervalo para consultar movimientos del periodo."
            : "";

        private string sales = "";
        private string salesInputWarning = "";
        public string SalesInputWarning
        {
            get => salesInputWarning;
            set { if (Set(ref salesInputWarning, value ?? "")) Notify(nameof(HasSalesInputWarning)); }
        }
        public bool HasSalesInputWarning => !string.IsNullOrEmpty(salesInputWarning);

        public string Sales
        {
            get => sales;
            set
            {
                if (Set(ref sales, value ?? ""))
                    NotifyStatement();
            }
        }

        /// <summary>Se calcula una vez por cambio de ventas o periodo; la pantalla lo consulta en varios campos.</summary>
        public OperatingStatement Statement { get; private set; }

        public bool HasStatement => Statement != null;

        public string ResultDisplay { get; private set; } = "";

        private void CalculateStatement()
        {
            Statement = null;
            decimal amount;
            if (string.IsNullOrWhiteSpace(Sales))
                ResultDisplay = "Ingresa las ventas reconocidas sin IVA o elige una referencia rápida para calcular la cascada de resultados.";
            else if (!decimal.TryParse(Sales.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
                ResultDisplay = "Usa punto decimal y omite separadores de miles.";
            else
                try
                {
                    Statement = Period.BuildStatement(amount);
                    ResultDisplay = (Statement.OperatingResult < 0 ? "Pérdida de operación " : "Utilidad de operación ") + Mx.Money(Statement.OperatingResult);
                }
                catch (ArgumentException ex) { ResultDisplay = ex.Message; }
        }

        private static string FormatPercent(decimal? pct)
            => pct.HasValue ? pct.Value.ToString("0.#", Mx.Culture) + " % sobre ventas" : "Sin ventas base";

        public string StatementSalesDisplay => Statement == null ? "—" : Mx.Money(Statement.RecognizedSales);
        public string StatementDirectDisplay => Period == null ? Mx.Money(0m) : Mx.Money(Period.Direct);
        public string StatementGrossProfitDisplay => Statement == null ? "—" : Mx.Money(Statement.GrossProfit);
        public string StatementGrossMarginDisplay => Statement == null ? "Pendiente de ventas" : FormatPercent(Statement.GrossMarginPercent);
        public bool IsGrossLoss => Statement != null && Statement.GrossProfit < 0m;
        public string StatementCentralDisplay => Period == null ? Mx.Money(0m) : Mx.Money(Period.Central);
        public string StatementFieldDisplay => Period == null ? Mx.Money(0m) : Mx.Money(Period.Field);
        public string StatementOperatingExpensesDisplay => Period == null ? Mx.Money(0m) : Mx.Money(Period.OperatingExpenses);
        public bool HasPendingCosts => Period != null && Period.Pending > 0m;
        public string StatementPendingDisplay => Period == null ? Mx.Money(0m) : Mx.Money(Period.Pending);
        public bool HasBondPenalties => Period != null && Period.BondPenalties > 0m;
        public string BondPenaltiesDisplay => Period != null && Period.BondPenalties > 0m
            ? "Incluye " + Mx.Money(Period.BondPenalties) + " por penalización / incumplimiento de fianza."
            : "";
        public string StatementOperatingResultDisplay => Statement == null ? "—" : Mx.Money(Statement.OperatingResult);
        public string StatementOperatingMarginDisplay => Statement == null ? "Captura ventas reconocidas" : FormatPercent(Statement.OperatingMarginPercent);
        public bool IsOperatingLoss => Statement != null && Statement.OperatingResult < 0m;

        public CashFlow Period { get; private set; }
        public CashFlow Accumulated { get; private set; }

        public string PeriodCollectedSubdetail => Period == null ? "" : "Base " + Mx.Money(Period.CollectedBase) + " · IVA " + Mx.Money(Period.CollectedTax);
        public string PeriodPaidSubdetail => Period == null ? "" : "Base " + Mx.Money(Period.PaidBase) + " · IVA " + Mx.Money(Period.PaidTax);
        public string PeriodNetSubdetail => Period == null ? "" : "Base " + Mx.Money(Period.NetBase) + " · IVA " + Mx.Money(Period.NetTax);
        public string AccumulatedNetSubdetail => Accumulated == null ? "" : "Base " + Mx.Money(Accumulated.NetBase) + " · IVA " + Mx.Money(Accumulated.NetTax);

        public string IncomeDetails => "Base " + Mx.Money(Receipts.Sum(i => i.Amount)) +
            " · IVA " + Mx.Money(Receipts.Sum(i => i.Tax)) +
            " · Total " + Mx.Money(Receipts.Sum(i => i.Total));
        public bool EmptyReceipts => Receipts.Count == 0;
        public string Breakdown => Period == null ? "" : "Periodo sin IVA · Directos " + Mx.Money(Period.Direct) +
            " · Indirectos central " + Mx.Money(Period.Central) + " · Indirectos campo " + Mx.Money(Period.Field) +
            " · Por clasificar " + Mx.Money(Period.Pending);
        public string AccumulatedBreakdown => Accumulated == null ? "" : "Acumulado al corte sin IVA · Directos " + Mx.Money(Accumulated.Direct) +
            " · Indirectos central " + Mx.Money(Accumulated.Central) + " · Indirectos campo " + Mx.Money(Accumulated.Field) +
            " · Por clasificar " + Mx.Money(Accumulated.Pending);

        public decimal SubtotalValue => Items.Sum(expense => expense.Amount);
        public string SubtotalDisplay => Mx.Money(SubtotalValue);
        public string TaxDisplay => Mx.Money(Items.Sum(expense => expense.Tax));
        public string TotalDisplay => Mx.Money(Items.Sum(expense => expense.Total));
        public string CountDisplay => Items.Count + (Items.Count == 1 ? " gasto del periodo" : " gastos del periodo");
        public bool IsOverBudget => selectedWorkBudget > 0 && SubtotalValue > selectedWorkBudget;
        public string BudgetShareDisplay
        {
            get
            {
                if (selectedWork == null) return "Selecciona una obra";
                if (selectedWorkBudget <= 0) return "Sin presupuesto base capturado";
                var pct = Math.Round(SubtotalValue / selectedWorkBudget * 100m, 1);
                return pct.ToString("0.#", Mx.Culture) + " % del presupuesto sin IVA (" + Mx.Money(selectedWorkBudget) + ")";
            }
        }
        public bool Empty => Items.Count == 0;
        public bool HasMultipleWorks => works.Count > 1;
        public bool HasSingleWork => selectedWork != null && works.Count <= 1;
        public ICommand ExpensesCommand { get; }
        public ICommand ImportCommand { get; }

        public FlujoViewModel(ShellViewModel shell, LocalStore store, Work initialWork = null)
        {
            this.shell = shell;
            this.store = store;
            selectedWork = initialWork;
            AddIncome = new ActionCommand(_ => shell.EditIncome(selectedWork, null, Load, cutDate), _ => selectedWork != null);
            EditIncome = new ActionCommand(i => shell.EditIncome(selectedWork, (Income)i, Load, cutDate), i => selectedWork != null && i is Income);
            AddExpense = new ActionCommand(_ => shell.EditExpense(selectedWork, null, Load, cutDate), _ => selectedWork != null);
            EditExpense = new ActionCommand(e => shell.EditExpense(selectedWork, (Expense)e, Load, cutDate), e => selectedWork != null && e is Expense);
            UsePeriodCollectedSales = new ActionCommand(_ => Sales = (Period?.CollectedBase ?? 0m).ToString("0.00", CultureInfo.InvariantCulture), _ => Period != null);
            UseAccumulatedCollectedSales = new ActionCommand(_ => Sales = (Accumulated?.CollectedBase ?? 0m).ToString("0.00", CultureInfo.InvariantCulture), _ => Accumulated != null);
            UseEarnedValueSales = new ActionCommand(_ => Sales = earnedValueAtCut.ToString("0.00", CultureInfo.InvariantCulture), _ => selectedWork != null);
            ImportCommand = new ActionCommand(_ => shell.OpenDataImport(selectedWork, ImportTarget.Cash), _ => selectedWork != null);
            ExpensesCommand = new ActionCommand(_ =>
            {
                if (selectedWork != null) shell.OpenExpenses(selectedWork);
            }, _ => selectedWork != null);
            Reload();
        }

        public void Reload()
        {
            works = store.GetWorks();
            selectedWork = works.FirstOrDefault(work => work.Id == selectedWork?.Id) ?? works.FirstOrDefault();
            Notify(nameof(Works));
            Notify(nameof(HasMultipleWorks));
            Notify(nameof(HasSingleWork));
            Notify(nameof(SelectedWork));
            Load();
        }

        private void Load()
        {
            data = selectedWork == null ? new WorkData()
                : store.ReadWorkData(selectedWork.Id, WorkParts.Concepts | WorkParts.Progress | WorkParts.Incomes | WorkParts.Expenses);
            progress = data.Progress.ToLookup(p => p.ConceptId);
            selectedWorkBudget = data.Concepts.Sum(c => c.Amount);
            ApplyRange();
        }

        // Cambiar fechas filtra lo ya leído, sin volver a consultar la base.
        private void ApplyRange()
        {
            var cut = (cutDate ?? DateTime.Today).Date;
            earnedValueAtCut = data.Concepts.Sum(c => Scheduling.ValueAt(c, Scheduling.ActualAt(progress[c.Id], cut)));
            var incomes = data.Incomes.Where(i => i.Date <= cut).ToList();
            var costs = data.Expenses.Where(e => e.Date <= cut).ToList();
            Accumulated = new CashFlow(incomes, costs);
            Receipts = incomes.Where(i => !from.HasValue || i.Date >= from.Value.Date).ToList();
            Items = costs.Where(expense => !from.HasValue || expense.Date >= from.Value.Date)
                .OrderByDescending(expense => expense.Date).ThenBy(expense => expense.Id).ToList();

            Period = new CashFlow(Receipts, Items);
            Notify(nameof(Items));
            Notify(nameof(Receipts));
            Notify(nameof(Period));
            Notify(nameof(Accumulated));
            Notify(nameof(HasInvalidRange));
            Notify(nameof(RangeWarning));
            Notify(nameof(PeriodCollectedSubdetail));
            Notify(nameof(PeriodPaidSubdetail));
            Notify(nameof(PeriodNetSubdetail));
            Notify(nameof(AccumulatedNetSubdetail));
            Notify(nameof(IncomeDetails));
            Notify(nameof(EmptyReceipts));
            Notify(nameof(Breakdown));
            Notify(nameof(AccumulatedBreakdown));
            Notify(nameof(SubtotalValue));
            Notify(nameof(SubtotalDisplay));
            Notify(nameof(TaxDisplay));
            Notify(nameof(TotalDisplay));
            Notify(nameof(CountDisplay));
            Notify(nameof(IsOverBudget));
            Notify(nameof(BudgetShareDisplay));
            Notify(nameof(HasSingleWork));
            Notify(nameof(Empty));
            NotifyStatement();
            CommandManager.InvalidateRequerySuggested();
        }

        private void NotifyStatement()
        {
            CalculateStatement();
            foreach (var prop in new[]
            {
                nameof(Statement), nameof(HasStatement), nameof(ResultDisplay),
                nameof(StatementSalesDisplay), nameof(StatementDirectDisplay),
                nameof(StatementGrossProfitDisplay), nameof(StatementGrossMarginDisplay), nameof(IsGrossLoss),
                nameof(StatementCentralDisplay), nameof(StatementFieldDisplay), nameof(StatementOperatingExpensesDisplay),
                nameof(HasPendingCosts), nameof(StatementPendingDisplay),
                nameof(HasBondPenalties), nameof(BondPenaltiesDisplay),
                nameof(StatementOperatingResultDisplay), nameof(StatementOperatingMarginDisplay), nameof(IsOperatingLoss)
            })
                Notify(prop);
        }
    }
}
