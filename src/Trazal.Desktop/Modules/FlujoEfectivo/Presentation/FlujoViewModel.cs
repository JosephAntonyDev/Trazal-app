using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.FlujoEfectivo.Presentation
{
    /// <summary>Un renglón de «en qué se gastó» o «de dónde entró»: importe del periodo y su proporción.</summary>
    public sealed class FlowShare
    {
        public string Name { get; }
        public string Amount { get; }
        public string Percent { get; }
        public double Value { get; }
        public string Accumulated { get; }
        public bool IsPending { get; }

        public FlowShare(string name, decimal amount, decimal total, decimal? accumulated, bool isPending = false)
        {
            Name = name;
            Amount = Mx.Money(amount);
            var share = total <= 0m ? 0m : amount / total * 100m;
            Percent = Mx.Percent(share);
            Value = (double)share;
            Accumulated = accumulated.HasValue ? "Acumulado al corte: " + Mx.Money(accumulated.Value) : "";
            IsPending = isPending;
        }
    }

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
        public ICommand ShowExpensesTab { get; }
        public ICommand ShowIncomeTab { get; }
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

        /// <summary>Qué falta para calcular el resultado; vacío cuando ya se calculó.</summary>
        public string ResultDisplay { get; private set; } = "";
        public bool HasResultMessage => ResultDisplay.Length > 0;

        private void CalculateStatement()
        {
            Statement = null;
            decimal amount;
            if (string.IsNullOrWhiteSpace(Sales))
                ResultDisplay = "Escribe las ventas o elige una referencia para calcular la utilidad.";
            else if (!decimal.TryParse(Sales.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
                ResultDisplay = "Usa punto decimal y omite separadores de miles.";
            else
                try
                {
                    Statement = Period.BuildStatement(amount);
                    ResultDisplay = "";
                }
                catch (ArgumentException ex) { ResultDisplay = ex.Message; }
        }

        private static string FormatPercent(decimal? pct)
            => pct.HasValue ? pct.Value.ToString("0.#", Mx.Culture) + " % sobre ventas" : "Sin ventas base";

        public string StatementSalesDisplay => Statement == null ? "—" : Mx.Money(Statement.RecognizedSales);
        public string StatementDirectDisplay => Period == null ? Mx.Money(0m) : Mx.Money(Period.Direct);
        public string StatementGrossProfitDisplay => Statement == null ? "—" : Mx.Money(Statement.GrossProfit);
        public string StatementGrossMarginDisplay => Statement == null ? "" : FormatPercent(Statement.GrossMarginPercent);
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
        public string StatementOperatingMarginDisplay => Statement == null ? "" : FormatPercent(Statement.OperatingMarginPercent);
        public string GrossLabel => IsGrossLoss ? "Pérdida bruta" : "Utilidad bruta";
        public string OperatingLabel => IsOperatingLoss ? "Pérdida de operación" : "Utilidad de operación";
        public bool IsOperatingLoss => Statement != null && Statement.OperatingResult < 0m;

        public CashFlow Period { get; private set; }
        public CashFlow Accumulated { get; private set; }

        private static string TaxDetail(decimal subtotal, decimal tax) => tax == 0m ? "Sin IVA registrado" : "Base " + Mx.Money(subtotal) + " · IVA " + Mx.Money(tax);
        public string PeriodCollectedSubdetail => TaxDetail(Period.CollectedBase, Period.CollectedTax);
        public string PeriodPaidSubdetail => TaxDetail(Period.PaidBase, Period.PaidTax);
        public string PeriodNetSubdetail => HasPeriodStart ? "Acumulado al corte: " + Mx.Money(Accumulated.Net) : TaxDetail(Period.NetBase, Period.NetTax);
        public string NetDescription => "Base " + Mx.Money(Period.NetBase) + " · IVA " + Mx.Money(Period.NetTax) +
            "\nAcumulado al corte: " + Mx.Money(Accumulated.Net) + " (base " + Mx.Money(Accumulated.NetBase) + " · IVA " + Mx.Money(Accumulated.NetTax) + ")";
        public bool IsNetNegative => Period.Net < 0m;
        public bool HasPeriodStart => from.HasValue;
        public string RangeDisplay => HasPeriodStart ? "Del " + Mx.Day(from.Value) + " al " + Mx.Day(Cut) : "Todo lo registrado hasta el " + Mx.Day(Cut);

        public List<FlowShare> CostShares { get; private set; } = new List<FlowShare>();
        public List<FlowShare> IncomeShares { get; private set; } = new List<FlowShare>();
        public bool EmptyReceipts => Receipts.Count == 0;

        private bool incomeTab;
        public bool IsIncomeTab => incomeTab;
        public bool IsExpensesTab => !incomeTab;
        public string ExpensesTabLabel => "Gastos (" + Items.Count + ")";
        public string IncomeTabLabel => "Cobros (" + Receipts.Count + ")";
        public bool ShowEmptyExpenses => IsExpensesTab && Empty;
        public bool ShowEmptyIncome => IsIncomeTab && EmptyReceipts;

        private void ShowTab(bool income)
        {
            if (!Set(ref incomeTab, income, nameof(IsIncomeTab))) return;
            Notify(nameof(IsExpensesTab));
            Notify(nameof(ShowEmptyExpenses));
            Notify(nameof(ShowEmptyIncome));
        }

        private DateTime Cut => (cutDate ?? DateTime.Today).Date;

        public decimal SubtotalValue => Items.Sum(expense => expense.Amount);
        public string SubtotalDisplay => Mx.Money(SubtotalValue);
        public string TaxDisplay => Mx.Money(Items.Sum(expense => expense.Tax));
        public string TotalDisplay => Mx.Money(Items.Sum(expense => expense.Total));
        // El presupuesto es de toda la obra: se compara con lo gastado desde el inicio, no solo con el periodo consultado.
        public bool IsOverBudget => selectedWorkBudget > 0 && Accumulated.PaidBase > selectedWorkBudget;
        private decimal BudgetPercent => selectedWorkBudget <= 0 ? 0m : Accumulated.PaidBase / selectedWorkBudget * 100m;
        public string BudgetPercentDisplay => selectedWorkBudget <= 0 ? "—" : Mx.Percent(BudgetPercent);
        public double BudgetPercentValue => (double)Math.Min(100m, BudgetPercent);
        public string BudgetShareDisplay => selectedWork == null ? "Selecciona una obra"
            : selectedWorkBudget <= 0 ? "Sin conceptos en el presupuesto"
            : "de " + Mx.Money(selectedWorkBudget) + " sin IVA";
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
            AddIncome = new ActionCommand(_ => shell.EditIncome(selectedWork, null, () => { ShowTab(true); Load(); }, cutDate), _ => selectedWork != null);
            EditIncome = new ActionCommand(i => shell.EditIncome(selectedWork, (Income)i, Load, cutDate), i => selectedWork != null && i is Income);
            AddExpense = new ActionCommand(_ => shell.EditExpense(selectedWork, null, () => { ShowTab(false); Load(); }, cutDate), _ => selectedWork != null);
            EditExpense = new ActionCommand(e => shell.EditExpense(selectedWork, (Expense)e, Load, cutDate), e => selectedWork != null && e is Expense);
            ShowExpensesTab = new ActionCommand(_ => ShowTab(false));
            ShowIncomeTab = new ActionCommand(_ => ShowTab(true));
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
            var cut = Cut;
            earnedValueAtCut = data.Concepts.Sum(c => Scheduling.ValueAt(c, Scheduling.ActualAt(progress[c.Id], cut)));
            var incomes = data.Incomes.Where(i => i.Date <= cut).ToList();
            var costs = data.Expenses.Where(e => e.Date <= cut).ToList();
            Accumulated = new CashFlow(incomes, costs);
            Receipts = incomes.Where(i => !from.HasValue || i.Date >= from.Value.Date).ToList();
            Items = costs.Where(expense => !from.HasValue || expense.Date >= from.Value.Date)
                .OrderByDescending(expense => expense.Date).ThenBy(expense => expense.Id).ToList();

            Period = new CashFlow(Receipts, Items);
            Func<decimal, decimal?> atCut = amount => HasPeriodStart ? amount : (decimal?)null;
            CostShares = new List<FlowShare>
            {
                new FlowShare("Costo directo", Period.Direct, Period.PaidBase, atCut(Accumulated.Direct)),
                new FlowShare("Oficina central", Period.Central, Period.PaidBase, atCut(Accumulated.Central)),
                new FlowShare("Oficina de campo", Period.Field, Period.PaidBase, atCut(Accumulated.Field))
            };
            if (Period.Pending > 0m || Accumulated.Pending > 0m)
                CostShares.Add(new FlowShare("Por clasificar", Period.Pending, Period.PaidBase, atCut(Accumulated.Pending), true));
            IncomeShares = Income.Categories.Select(category => new FlowShare(category == "Estimación cobrada" ? "Estimaciones cobradas" : category + "s",
                Receipts.Where(i => i.Category == category).Sum(i => i.Amount), Period.CollectedBase,
                atCut(incomes.Where(i => i.Category == category).Sum(i => i.Amount)))).ToList();
            foreach (var prop in new[]
            {
                nameof(Items), nameof(Receipts), nameof(Period), nameof(Accumulated), nameof(HasInvalidRange), nameof(RangeWarning),
                nameof(HasPeriodStart), nameof(RangeDisplay), nameof(CostShares), nameof(IncomeShares),
                nameof(PeriodCollectedSubdetail), nameof(PeriodPaidSubdetail), nameof(PeriodNetSubdetail), nameof(NetDescription), nameof(IsNetNegative),
                nameof(ExpensesTabLabel), nameof(IncomeTabLabel), nameof(Empty), nameof(EmptyReceipts), nameof(ShowEmptyExpenses), nameof(ShowEmptyIncome),
                nameof(SubtotalValue), nameof(SubtotalDisplay), nameof(TaxDisplay), nameof(TotalDisplay),
                nameof(IsOverBudget), nameof(BudgetPercentDisplay), nameof(BudgetPercentValue), nameof(BudgetShareDisplay), nameof(HasSingleWork)
            })
                Notify(prop);
            NotifyStatement();
            CommandManager.InvalidateRequerySuggested();
        }

        private void NotifyStatement()
        {
            CalculateStatement();
            foreach (var prop in new[]
            {
                nameof(Statement), nameof(HasStatement), nameof(ResultDisplay), nameof(HasResultMessage), nameof(GrossLabel), nameof(OperatingLabel),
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
