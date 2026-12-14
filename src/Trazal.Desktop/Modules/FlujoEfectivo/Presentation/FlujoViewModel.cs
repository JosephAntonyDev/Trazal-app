using System;
using System.Collections.ObjectModel;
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
        private DateTime? cutDate = DateTime.Today;
        private Work selectedWork;
        private decimal selectedWorkBudget;

        public ObservableCollection<Expense> Items { get; } = new ObservableCollection<Expense>();
        public string[] WorkTitles { get; private set; } = new string[0];
        public string WorkFilter
        {
            get => selectedWork?.Title ?? "";
            set
            {
                var next = store.GetWorks().FirstOrDefault(work => work.Title == value);
                if (next == null || next.Id == selectedWork?.Id) return;
                selectedWork = next;
                Notify(nameof(WorkFilter));
                Notify(nameof(SelectedWork));
                RefreshData();
            }
        }
        public Work SelectedWork => selectedWork;
        public DateTime? CutDate
        {
            get => cutDate;
            set
            {
                if (Set(ref cutDate, value)) RefreshData();
            }
        }
        public ObservableCollection<Income> Receipts { get; } = new ObservableCollection<Income>();
        public ICommand AddIncome { get; }
        public ICommand EditIncome { get; }
        private DateTime? from;
        public DateTime? From
        {
            get => from;
            set { if (Set(ref from, value)) RefreshData(); }
        }
        private string sales = "";
        public string Sales
        {
            get => sales;
            set { if (Set(ref sales, value)) Notify(nameof(ResultDisplay)); }
        }
        public string ResultDisplay
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Sales)) return "Ingresa las ventas reconocidas para calcular el resultado.";
                if (!decimal.TryParse(Sales.Trim(), System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var amount))
                    return "Usa punto decimal y omite separadores de miles.";
                try
                {
                    var result = Period.OperatingResult(amount);
                    return (result < 0 ? "Pérdida operativa estimada " : "Resultado operativo estimado ") + ShellViewModel.Money(result);
                }
                catch (ArgumentException ex) { return ex.Message; }
            }
        }
        public CashFlow Period { get; private set; }
        public CashFlow Accumulated { get; private set; }
        public string IncomeDetails => "Base " + ShellViewModel.Money(Receipts.Sum(i => i.Amount)) +
            " · IVA " + ShellViewModel.Money(Receipts.Sum(i => i.Tax));
        public string Breakdown => Period == null ? "" : "Costos sin IVA · Directos " + ShellViewModel.Money(Period.Direct) +
            " · Indirectos central " + ShellViewModel.Money(Period.Central) + " · Indirectos campo " + ShellViewModel.Money(Period.Field) +
            " · Por clasificar " + ShellViewModel.Money(Period.Pending);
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
                return pct.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("es-MX")) + " % del presupuesto sin IVA (" + ShellViewModel.Money(selectedWorkBudget) + ")";
            }
        }
        public bool Empty => Items.Count == 0;
        public bool HasMultipleWorks => WorkTitles.Length > 1;
        public bool HasSingleWork => selectedWork != null && WorkTitles.Length <= 1;
        public ICommand ExpensesCommand { get; }

        public FlujoViewModel(ShellViewModel shell, LocalStore store)
        {
            this.shell = shell;
            this.store = store;
            AddIncome = new ActionCommand(_ => shell.EditIncome(selectedWork, null, RefreshData), _ => selectedWork != null);
            EditIncome = new ActionCommand(i => shell.EditIncome(selectedWork, (Income)i, RefreshData), i => selectedWork != null && i is Income);
            ExpensesCommand = new ActionCommand(_ =>
            {
                if (selectedWork != null) shell.OpenExpenses(selectedWork);
            }, _ => selectedWork != null);
            Reload();
        }

        private void Reload()
        {
            var works = store.GetWorks();
            WorkTitles = works.Select(work => work.Title).ToArray();
            Notify(nameof(WorkTitles));
            Notify(nameof(HasMultipleWorks));
            Notify(nameof(HasSingleWork));

            if (selectedWork == null || !works.Any(work => work.Id == selectedWork.Id))
                selectedWork = works.FirstOrDefault();

            Notify(nameof(WorkFilter));
            Notify(nameof(SelectedWork));
            RefreshData();
        }

        private void RefreshData()
        {
            Sales = "";
            Items.Clear();
            Receipts.Clear();
            Accumulated = null;
            selectedWorkBudget = 0m;
            if (selectedWork != null)
            {
                selectedWorkBudget = Budget.Calculate(store.GetConcepts(selectedWork.Id), selectedWork.Vat).Subtotal;
                var cut = cutDate ?? DateTime.Today;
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

            Period = new CashFlow(Receipts, Items);
            Notify(nameof(Period));
            Notify(nameof(Accumulated));
            Notify(nameof(IncomeDetails));
            Notify(nameof(Breakdown));
            Notify(nameof(SubtotalValue));
            Notify(nameof(SubtotalDisplay));
            Notify(nameof(TaxDisplay));
            Notify(nameof(TotalDisplay));
            Notify(nameof(CountDisplay));
            Notify(nameof(IsOverBudget));
            Notify(nameof(BudgetShareDisplay));
            Notify(nameof(HasSingleWork));
            Notify(nameof(Empty));
        }
    }
}
