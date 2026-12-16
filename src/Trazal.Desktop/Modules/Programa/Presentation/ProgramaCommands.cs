using System.Linq;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop
{
    /// <summary>
    /// Navegación lateral al flujo completo de programa por obra.
    /// </summary>
    public sealed partial class ShellViewModel
    {
        public System.Windows.Input.ICommand ShowPrograma { get; private set; }
        public bool IsProgramaSection => Page is ProgramViewModel view && !view.IsProgress;

        internal void ConfigurePrograma()
        {
            ShowPrograma = new ActionCommand(_ => Safe(OpenPrograma));
        }

        private void OpenPrograma()
        {
            var currentProgram = Page as ProgramViewModel;
            var workPage = Page as WorkViewModel;
            var progressPage = Page as AvanceRealViewModel;
            var budgetPage = Page as Modules.Presupuesto.Presentation.BudgetViewModel;
            var flowPage = Page as Modules.FlujoEfectivo.Presentation.FlujoViewModel;
            var perfPage = Page as PerformanceViewModel;
            var expPage = Page as ExpensesViewModel;
            var works = store.GetWorks();
            var selected = currentProgram?.Work
                ?? workPage?.Work
                ?? progressPage?.SelectedWork
                ?? budgetPage?.SelectedWork
                ?? flowPage?.SelectedWork
                ?? perfPage?.SelectedWork
                ?? expPage?.Work;
            var work = selected == null
                ? works.FirstOrDefault()
                : works.FirstOrDefault(item => item.Id == selected.Id) ?? works.FirstOrDefault();

            if (work == null)
            {
                OpenHome();
                Status = "Crea una obra antes de abrir el programa de obra.";
                return;
            }

            Page = new ProgramViewModel(this, store, work, false, currentProgram?.Selected?.Concept.Id, currentProgram?.Cut, true);
            Location = "Programa de obra";
        }
    }
}
