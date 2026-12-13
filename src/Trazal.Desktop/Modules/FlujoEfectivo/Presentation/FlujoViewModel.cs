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
        public decimal SubtotalValue => Items.Sum(expense => expense.Amount);
        public string SubtotalDisplay => ShellViewModel.Money(SubtotalValue);
        public string TaxDisplay => ShellViewModel.Money(Items.Sum(expense => expense.Tax));
        public string TotalDisplay => ShellViewModel.Money(Items.Sum(expense => expense.Total));
        public string CountDisplay => Items.Count + (Items.Count == 1 ? " gasto registrado al corte" : " gastos registrados al corte");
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
            Items.Clear();
            selectedWorkBudget = 0m;
            if (selectedWork != null)
            {
                selectedWorkBudget = Budget.Calculate(store.GetConcepts(selectedWork.Id), selectedWork.Vat).Subtotal;
                var cut = cutDate ?? DateTime.Today;
                foreach (var expense in store.GetExpenses(selectedWork.Id)
                    .Where(expense => expense.Date.Date <= cut.Date)
                    .OrderByDescending(expense => expense.Date)
                    .ThenBy(expense => expense.Id))
                    Items.Add(expense);
            }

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
