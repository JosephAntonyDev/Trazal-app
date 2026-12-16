using System.Windows.Input;
using Trazal.Core;
using Trazal.Desktop.Modules.AvanceReal.Presentation;
using Trazal.Desktop.Modules.FlujoEfectivo.Presentation;
using Trazal.Desktop.Modules.Presupuesto.Presentation;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public ICommand ShowFlujoEfectivo { get; private set; }
        public bool IsFlujoRealSection => Page is FlujoViewModel;

        internal void ConfigureFlujoEfectivo()
        {
            ShowFlujoEfectivo = new ActionCommand(_ => Safe(() => OpenFlujo()));
        }

        public void OpenFlujo(Work work = null)
        {
            var selected = work
                ?? (Page as WorkViewModel)?.Work
                ?? (Page as ExpensesViewModel)?.Work
                ?? (Page as ProgramViewModel)?.Work
                ?? (Page as AvanceRealViewModel)?.SelectedWork
                ?? (Page as PerformanceViewModel)?.SelectedWork
                ?? (Page as BudgetViewModel)?.SelectedWork
                ?? (Page as FlujoViewModel)?.SelectedWork;
            Page = new FlujoViewModel(this, store, selected);
            Location = "Flujo de efectivo";
        }
    }
}
