using System.Windows.Input;
using Trazal.Core;
using Trazal.Desktop.Modules.Presupuesto.Presentation;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public ICommand ShowBudget { get; private set; }
        public bool IsBudgetSection => Page is BudgetViewModel;

        internal void ConfigureBudget()
        {
            ShowBudget = new ActionCommand(_ => Safe(OpenBudget));
        }

        private void OpenBudget()
        {
            Page = new BudgetViewModel(this, store);
            Location = "Presupuesto";
        }

        public void BudgetAddConcept(BudgetViewModel budget)
            => OpenConceptModal(
                budget.SelectedWork,
                null,
                allowWorkSwitch: budget.SelectedWork == null,
                afterSave: _ => budget.Reload());

        public void BudgetEditConcept(BudgetViewModel budget, Work work, Concept existing)
            => OpenConceptModal(
                work,
                existing,
                allowWorkSwitch: false,
                afterSave: _ => budget.Reload());
    }
}
