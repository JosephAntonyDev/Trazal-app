using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;

namespace Trazal.Desktop
{
    public sealed class ExpenseGroup
    {
        public string Category { get; set; }
        public string Subtotal { get; set; }
        public string PillLabel { get; set; }
        public bool IsSelected { get; set; }
        public ICommand Select { get; set; }
    }

    public sealed class ExpensesViewModel : Observable
    {
        private readonly List<Expense> all;
        private readonly decimal workBudget;
        private string category = "Todas las categorías";
        private string search = "";

        public Work Work { get; }
        public string Title { get; }
        private const string AllGroups = "Todas las clasificaciones";
        private string classification = AllGroups;
        public string[] Classifications => new[] { AllGroups }.Concat(Expense.Classifications).ToArray();
        public string Classification
        {
            get => classification;
            set
            {
                if (value == null || !Set(ref classification, value)) return;
                category = "Todas las categorías";
                Notify(nameof(Categories));
                Notify(nameof(Category));
                NotifyAll();
            }
        }
        private IEnumerable<Expense> Classified => all.Where(e => Classification == AllGroups || e.Group == Classification);
        public string[] Categories => new[] { "Todas las categorías" }.Concat(
            Classification == AllGroups ? Expense.Categories : Expense.CategoriesFor(Classification)).ToArray();
        public string Category
        {
            get => category;
            set
            {
                if (value != null && Set(ref category, value))
                    NotifyAll();
            }
        }
        public string Search
        {
            get => search;
            set
            {
                if (Set(ref search, value ?? ""))
                    NotifyAll();
            }
        }

        public List<Expense> Items
        {
            get
            {
                var compare = CultureInfo.GetCultureInfo("es-MX").CompareInfo;
                return Classified
                    .Where(e => (Category == "Todas las categorías" || e.Category == Category) &&
                                (string.IsNullOrWhiteSpace(search) ||
                                 compare.IndexOf(e.Description + " " + e.Category, search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0))
                    .OrderByDescending(e => e.Date)
                    .ThenBy(e => e.Id)
                    .ToList();
            }
        }

        public bool Empty => Items.Count == 0;
        public bool HasAnyExpenses => all.Count > 0;
        public decimal SubtotalValue => Items.Sum(e => e.Amount);
        public string Subtotal => ShellViewModel.Money(SubtotalValue);
        public string Tax => ShellViewModel.Money(Items.Sum(e => e.Tax));
        public string Total => ShellViewModel.Money(Items.Sum(e => e.Total));
        public string SubtotalTitle => Classification == AllGroups && Category == "Todas las categorías" && string.IsNullOrWhiteSpace(search)
            ? "Gasto acumulado sin IVA"
            : "Gasto filtrado sin IVA";
        public string CountSummary => Items.Count + (Items.Count == 1 ? " registro mostrado" : " registros mostrados");
        public bool IsOverBudget => workBudget > 0 && SubtotalValue > workBudget;
        public string BudgetReference
        {
            get
            {
                if (workBudget <= 0) return "Sin presupuesto base capturado para comparar";
                var pct = Math.Round(SubtotalValue / workBudget * 100m, 1);
                return pct.ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " % del presupuesto sin IVA (" + ShellViewModel.Money(workBudget) + ")";
            }
        }

        public List<ExpenseGroup> Groups => Items
            .GroupBy(e => e.Category)
            .OrderByDescending(g => g.Sum(e => e.Amount))
            .Select(g => new ExpenseGroup
            {
                Category = g.Key,
                Subtotal = ShellViewModel.Money(g.Sum(e => e.Amount))
            })
            .ToList();

        public List<ExpenseGroup> CategoryPills
        {
            get
            {
                var list = new List<ExpenseGroup>();
                var entries = Classified.ToList();
                if (entries.Count == 0) return list;
                var grandTotal = entries.Sum(e => e.Amount);
                list.Add(new ExpenseGroup
                {
                    Category = "Todas las categorías",
                    Subtotal = ShellViewModel.Money(grandTotal),
                    PillLabel = "Todas (" + entries.Count + ")",
                    IsSelected = Category == "Todas las categorías",
                    Select = new ActionCommand(_ => Category = "Todas las categorías")
                });
                foreach (var group in entries.GroupBy(e => e.Category).OrderByDescending(g => g.Sum(e => e.Amount)))
                {
                    var cat = group.Key;
                    var sum = group.Sum(e => e.Amount);
                    var esMx = CultureInfo.GetCultureInfo("es-MX");
                    var moneyText = sum == Math.Truncate(sum) ? sum.ToString("C0", esMx) : sum.ToString("C2", esMx);
                    var pct = grandTotal > 0 ? Math.Round(sum / grandTotal * 100m, 0).ToString("0", esMx) + " %" : "0 %";
                    list.Add(new ExpenseGroup
                    {
                        Category = cat,
                        Subtotal = ShellViewModel.Money(sum),
                        PillLabel = cat + " · " + moneyText + " (" + pct + ")",
                        IsSelected = Category == cat,
                        Select = new ActionCommand(_ => Category = Category == cat ? "Todas las categorías" : cat)
                    });
                }
                return list;
            }
        }

        public ICommand Budget { get; }
        public ICommand CashFlow { get; }
        public ICommand Add { get; }
        public ICommand Edit { get; }

        public ExpensesViewModel(ShellViewModel shell, Work work, List<Expense> entries, decimal? budgetSubtotal = null)
        {
            Work = work;
            all = entries;
            workBudget = budgetSubtotal ?? work.Subtotal;
            Title = work.Title;
            Budget = new ActionCommand(_ => shell.OpenWork(work));
            CashFlow = new ActionCommand(_ => shell.OpenFlujo(work));
            Add = new ActionCommand(_ => shell.EditExpense(work, null));
            Edit = new ActionCommand(e => shell.EditExpense(work, (Expense)e));
        }

        private void NotifyAll()
        {
            foreach (var name in new[]
            {
                nameof(Items), nameof(SubtotalValue), nameof(Subtotal), nameof(Tax), nameof(Total),
                nameof(SubtotalTitle), nameof(CountSummary), nameof(IsOverBudget), nameof(BudgetReference),
                nameof(Empty), nameof(Groups), nameof(CategoryPills)
            })
                Notify(name);
        }
    }
}
