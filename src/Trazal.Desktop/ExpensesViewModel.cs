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

    public sealed class ExpensesViewModel : Observable, IWorkPage
    {
        private readonly List<Expense> all;
        private readonly decimal workBudget;
        private string category = AllCategories;
        private string search = "";

        public Work Work { get; }
        public string Title { get; }
        public Work CurrentWork => Work;
        public DateTime? CurrentCut => null;
        private const string AllGroups = "Todas las clasificaciones";
        private const string AllCategories = "Todas las categorías";
        private string classification = AllGroups;
        public string[] Classifications => new[] { AllGroups }.Concat(Expense.Classifications).ToArray();
        public string Classification
        {
            get => classification;
            set
            {
                if (value == null || !Set(ref classification, value)) return;
                category = AllCategories;
                Notify(nameof(Categories));
                Notify(nameof(Category));
                Refresh(true);
            }
        }
        private IEnumerable<Expense> Classified => all.Where(e => Classification == AllGroups || e.Group == Classification);
        public string[] Categories => new[] { AllCategories }.Concat(
            Classification == AllGroups ? Expense.Categories : Expense.CategoriesFor(Classification)).ToArray();
        public string Category
        {
            get => category;
            set
            {
                if (value != null && Set(ref category, value))
                    Refresh(true);
            }
        }
        public string Search
        {
            get => search;
            set
            {
                if (Set(ref search, value ?? ""))
                    Refresh(false);
            }
        }

        public List<Expense> Items { get; private set; }

        // Filtra y suma una sola vez por cambio; las propiedades solo muestran el resultado.
        private void Calculate()
        {
            Items = Classified
                .Where(e => (Category == AllCategories || e.Category == Category) && Mx.Contains(e.Description + " " + e.Category, search.Trim()))
                .OrderByDescending(e => e.Date)
                .ThenBy(e => e.Id)
                .ToList();
            SubtotalValue = Items.Sum(e => e.Amount);
            Tax = Mx.Money(Items.Sum(e => e.Tax));
            Total = Mx.Money(Items.Sum(e => e.Total));
        }

        public bool Empty => Items.Count == 0;
        public bool HasAnyExpenses => all.Count > 0;
        public decimal SubtotalValue { get; private set; }
        public string Subtotal => Mx.Money(SubtotalValue);
        public string Tax { get; private set; }
        public string Total { get; private set; }
        public string SubtotalTitle => Classification == AllGroups && Category == AllCategories && string.IsNullOrWhiteSpace(search)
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
                return pct.ToString("0.#", Mx.Culture) + " % del presupuesto sin IVA (" + Mx.Money(workBudget) + ")";
            }
        }

        public List<ExpenseGroup> Groups => Items
            .GroupBy(e => e.Category)
            .OrderByDescending(g => g.Sum(e => e.Amount))
            .Select(g => new ExpenseGroup
            {
                Category = g.Key,
                Subtotal = Mx.Money(g.Sum(e => e.Amount))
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
                    Category = AllCategories,
                    Subtotal = Mx.Money(grandTotal),
                    PillLabel = "Todas (" + entries.Count + ")",
                    IsSelected = Category == AllCategories,
                    Select = new ActionCommand(_ => Category = AllCategories)
                });
                foreach (var group in entries.GroupBy(e => e.Category).OrderByDescending(g => g.Sum(e => e.Amount)))
                {
                    var cat = group.Key;
                    var sum = group.Sum(e => e.Amount);
                    var esMx = Mx.Culture;
                    var moneyText = sum == Math.Truncate(sum) ? sum.ToString("C0", esMx) : sum.ToString("C2", esMx);
                    var pct = grandTotal > 0 ? Math.Round(sum / grandTotal * 100m, 0).ToString("0", esMx) + " %" : "0 %";
                    list.Add(new ExpenseGroup
                    {
                        Category = cat,
                        Subtotal = Mx.Money(sum),
                        PillLabel = cat + " · " + moneyText + " (" + pct + ")",
                        IsSelected = Category == cat,
                        Select = new ActionCommand(_ => Category = Category == cat ? AllCategories : cat)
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
            Calculate();
        }

        private void Refresh(bool groupsChanged)
        {
            Calculate();
            foreach (var name in new[]
            {
                nameof(Items), nameof(SubtotalValue), nameof(Subtotal), nameof(Tax), nameof(Total),
                nameof(SubtotalTitle), nameof(CountSummary), nameof(IsOverBudget), nameof(BudgetReference),
                nameof(Empty), nameof(Groups)
            })
                Notify(name);
            if (groupsChanged) Notify(nameof(CategoryPills));
        }
    }
}
