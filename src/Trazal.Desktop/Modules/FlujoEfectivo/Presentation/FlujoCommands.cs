using System.Windows.Input;
using Trazal.Core;
using Trazal.Desktop.Modules.FlujoEfectivo.Presentation;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public ICommand ShowFlujoEfectivo { get; private set; }
        public bool IsFlujoRealSection => Page is FlujoViewModel || Page is WorkImportViewModel import && import.Target == ImportTarget.Cash;

        internal void ConfigureFlujoEfectivo()
        {
            ShowFlujoEfectivo = new ActionCommand(_ => Safe(() => OpenFlujo()));
        }

        public void OpenFlujo(Work work = null)
        {
            Page = new FlujoViewModel(this, store, work ?? CurrentWork);
            Location = "Flujo de efectivo";
        }
    }
}
