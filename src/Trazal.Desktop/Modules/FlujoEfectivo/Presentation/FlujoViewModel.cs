using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.FlujoEfectivo.Presentation
{
    public sealed class FlujoViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private List<Work> works = new List<Work>();
        private DateTime? cutDate = DateTime.Today;
        private Work selectedWork;
        private decimal selectedWorkBudget;
        private decimal earnedValueAtCut;

        public ObservableCollection<Expense> Items { get; } = new ObservableCollection<Expense>();
        public List<Work> Works => works;
        public string[] WorkTitles { get; private set; } = new string[0];

        public string WorkFilter
        {
            get => selectedWork?.Title ?? "";
            set
            {
                var next = works.FirstOrDefault(work => work.Title == value);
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
                Sales = "";
                Notify(nameof(SelectedWork));
                Notify(nameof(WorkFilter));
                RefreshData();
            }
        }

        public DateTime? CutDate
        {
            get => cutDate;
            set
            {
                if (Set(ref cutDate, value?.Date)) RefreshData();
            }
        }

        public ObservableCollection<Income> Receipts { get; } = new ObservableCollection<Income>();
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
            set { if (Set(ref from, value?.Date)) RefreshData(); }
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

        public OperatingStatement Statement
        {
            get
            {
                if (Period == null || string.IsNullOrWhiteSpace(Sales)) return null;
                decimal amount;
                if (!decimal.TryParse(Sales.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
                    return null;
                try { return Period.BuildStatement(amount); }
                catch (ArgumentException) { return null; }
            }
        }

        public bool HasStatement => Statement != null;

        public string ResultDisplay
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Sales))
                    return "Ingresa las ventas reconocidas sin IVA o elige una referencia rápida para calcular la cascada de resultados.";
                decimal amount;
                if (!decimal.TryParse(Sales.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
                    return "Usa punto decimal y omite separadores de miles.";
                try
                {
                    var statement = Period.BuildStatement(amount);
                    return (statement.OperatingResult < 0 ? "Pérdida de operación " : "Utilidad de operación ")
                        + ShellViewModel.Money(statement.OperatingResult);
                }
                catch (ArgumentException ex) { return ex.Message; }
            }
        }

        private static string FormatPercent(decimal? pct)
            => pct.HasValue ? pct.Value.ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " % sobre ventas" : "Sin ventas base";

        public string StatementSalesDisplay => Statement == null ? "—" : ShellViewModel.Money(Statement.RecognizedSales);
        public string StatementDirectDisplay => Period == null ? ShellViewModel.Money(0m) : ShellViewModel.Money(Period.Direct);
        public string StatementGrossProfitDisplay => Statement == null ? "—" : ShellViewModel.Money(Statement.GrossProfit);
        public string StatementGrossMarginDisplay => Statement == null ? "Pendiente de ventas" : FormatPercent(Statement.GrossMarginPercent);
        public bool IsGrossLoss => Statement != null && Statement.GrossProfit < 0m;
        public string StatementCentralDisplay => Period == null ? ShellViewModel.Money(0m) : ShellViewModel.Money(Period.Central);
        public string StatementFieldDisplay => Period == null ? ShellViewModel.Money(0m) : ShellViewModel.Money(Period.Field);
        public string StatementOperatingExpensesDisplay => Period == null ? ShellViewModel.Money(0m) : ShellViewModel.Money(Period.OperatingExpenses);
        public bool HasPendingCosts => Period != null && Period.Pending > 0m;
        public string StatementPendingDisplay => Period == null ? ShellViewModel.Money(0m) : ShellViewModel.Money(Period.Pending);
        public bool HasBondPenalties => Period != null && Period.BondPenalties > 0m;
        public string BondPenaltiesDisplay => Period != null && Period.BondPenalties > 0m
            ? "Incluye " + ShellViewModel.Money(Period.BondPenalties) + " por penalización / incumplimiento de fianza."
            : "";
        public string StatementOperatingResultDisplay => Statement == null ? "—" : ShellViewModel.Money(Statement.OperatingResult);
        public string StatementOperatingMarginDisplay => Statement == null ? "Captura ventas reconocidas" : FormatPercent(Statement.OperatingMarginPercent);
        public bool IsOperatingLoss => Statement != null && Statement.OperatingResult < 0m;

        public CashFlow Period { get; private set; }
        public CashFlow Accumulated { get; private set; }

        public string PeriodCollectedSubdetail => Period == null ? "" : "Base " + ShellViewModel.Money(Period.CollectedBase) + " · IVA " + ShellViewModel.Money(Period.CollectedTax);
        public string PeriodPaidSubdetail => Period == null ? "" : "Base " + ShellViewModel.Money(Period.PaidBase) + " · IVA " + ShellViewModel.Money(Period.PaidTax);
        public string PeriodNetSubdetail => Period == null ? "" : "Base " + ShellViewModel.Money(Period.NetBase) + " · IVA " + ShellViewModel.Money(Period.NetTax);
        public string AccumulatedNetSubdetail => Accumulated == null ? "" : "Base " + ShellViewModel.Money(Accumulated.NetBase) + " · IVA " + ShellViewModel.Money(Accumulated.NetTax);

        public string IncomeDetails => "Base " + ShellViewModel.Money(Receipts.Sum(i => i.Amount)) +
            " · IVA " + ShellViewModel.Money(Receipts.Sum(i => i.Tax)) +
            " · Total " + ShellViewModel.Money(Receipts.Sum(i => i.Total));
        public bool EmptyReceipts => Receipts.Count == 0;
        public string Breakdown => Period == null ? "" : "Periodo sin IVA · Directos " + ShellViewModel.Money(Period.Direct) +
            " · Indirectos central " + ShellViewModel.Money(Period.Central) + " · Indirectos campo " + ShellViewModel.Money(Period.Field) +
            " · Por clasificar " + ShellViewModel.Money(Period.Pending);
        public string AccumulatedBreakdown => Accumulated == null ? "" : "Acumulado al corte sin IVA · Directos " + ShellViewModel.Money(Accumulated.Direct) +
            " · Indirectos central " + ShellViewModel.Money(Accumulated.Central) + " · Indirectos campo " + ShellViewModel.Money(Accumulated.Field) +
            " · Por clasificar " + ShellViewModel.Money(Accumulated.Pending);

        public decimal SubtotalValue => Items.Sum(expense => expense.Amount);
        public string SubtotalDisplay => ShellViewModel.Money(SubtotalValue);
        public string TaxDisplay => ShellViewModel.Money(Items.Sum(expense => expense.Tax));
        public string TotalDisplay => ShellViewModel.Money(Items.Sum(expense => expense.Total));
        public string CountDisplay => Items.Count + (Items.Count == 1 ? " gasto del periodo" : " gastos del periodo");
        public bool IsOverBudget => selectedWorkBudget > 0 && SubtotalValue > selectedWorkBudget;
        public string BudgetShareDisplay
        {
            get
            {
                if (selectedWork == null) return "Selecciona una obra";
                if (selectedWorkBudget <= 0) return "Sin presupuesto base capturado";
                var pct = Math.Round(SubtotalValue / selectedWorkBudget * 100m, 1);
                return pct.ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " % del presupuesto sin IVA (" + ShellViewModel.Money(selectedWorkBudget) + ")";
            }
        }
        public bool Empty => Items.Count == 0;
        public bool HasMultipleWorks => works.Count > 1;
        public bool HasSingleWork => selectedWork != null && works.Count <= 1;
        public ICommand ExpensesCommand { get; }

        public FlujoViewModel(ShellViewModel shell, LocalStore store, Work initialWork = null)
        {
            this.shell = shell;
            this.store = store;
            selectedWork = initialWork;
            AddIncome = new ActionCommand(_ => shell.EditIncome(selectedWork, null, RefreshData, cutDate), _ => selectedWork != null);
            EditIncome = new ActionCommand(i => shell.EditIncome(selectedWork, (Income)i, RefreshData, cutDate), i => selectedWork != null && i is Income);
            AddExpense = new ActionCommand(_ => shell.EditExpense(selectedWork, null, RefreshData, cutDate), _ => selectedWork != null);
            EditExpense = new ActionCommand(e => shell.EditExpense(selectedWork, (Expense)e, RefreshData, cutDate), e => selectedWork != null && e is Expense);
            UsePeriodCollectedSales = new ActionCommand(_ => Sales = (Period?.CollectedBase ?? 0m).ToString("0.00", CultureInfo.InvariantCulture), _ => Period != null);
            UseAccumulatedCollectedSales = new ActionCommand(_ => Sales = (Accumulated?.CollectedBase ?? 0m).ToString("0.00", CultureInfo.InvariantCulture), _ => Accumulated != null);
            UseEarnedValueSales = new ActionCommand(_ => Sales = earnedValueAtCut.ToString("0.00", CultureInfo.InvariantCulture), _ => selectedWork != null);
            ExpensesCommand = new ActionCommand(_ =>
            {
                if (selectedWork != null) shell.OpenExpenses(selectedWork);
            }, _ => selectedWork != null);
            Reload();
        }

        private void Reload()
        {
            var previousId = selectedWork?.Id;
            works = store.GetWorks();
            WorkTitles = works.Select(work => work.Title).ToArray();
            Notify(nameof(Works));
            Notify(nameof(WorkTitles));
            Notify(nameof(HasMultipleWorks));
            Notify(nameof(HasSingleWork));

            selectedWork = previousId != null
                ? works.FirstOrDefault(work => work.Id == previousId) ?? works.FirstOrDefault()
                : works.FirstOrDefault();

            Notify(nameof(WorkFilter));
            Notify(nameof(SelectedWork));
            RefreshData();
        }

        private void RefreshData()
        {
            Items.Clear();
            Receipts.Clear();
            earnedValueAtCut = 0m;
            selectedWorkBudget = 0m;
            if (selectedWork != null)
            {
                var concepts = store.GetConcepts(selectedWork.Id);
                selectedWorkBudget = Budget.Calculate(concepts, selectedWork.Vat).Subtotal;
                var cut = cutDate ?? DateTime.Today;
                var progress = store.GetProgress(selectedWork.Id);
                earnedValueAtCut = concepts.Sum(c =>
                    Scheduling.ValueAt(c, Scheduling.ActualAt(progress.Where(p => p.ConceptId == c.Id), cut)));

                var incomes = store.GetIncomes(selectedWork.Id).Where(i => i.Date <= cut.Date).ToList();
                var costs = store.GetExpenses(selectedWork.Id).Where(e => e.Date <= cut.Date).ToList();
                Accumulated = new CashFlow(incomes, costs);
                foreach (var income in incomes.Where(i => !from.HasValue || i.Date >= from.Value.Date))
                    Receipts.Add(income);
                foreach (var expense in costs
                    .Where(expense => !from.HasValue || expense.Date >= from.Value.Date)
                    .OrderByDescending(expense => expense.Date)
                    .ThenBy(expense => expense.Id))
                    Items.Add(expense);
            }
            else
            {
                Accumulated = new CashFlow(new Income[0], new Expense[0]);
            }

            Period = new CashFlow(Receipts, Items);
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
