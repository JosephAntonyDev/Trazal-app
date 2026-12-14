using System.Windows.Input;
using Trazal.Desktop.Modules.FlujoEfectivo.Presentation;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public ICommand ShowFlujoEfectivo { get; private set; }
        public bool IsFlujoRealSection => Page is FlujoViewModel;

        internal void ConfigureFlujoEfectivo()
        {
            ShowFlujoEfectivo = new ActionCommand(_ => Safe(OpenFlujo));
        }

        private void OpenFlujo()
        {
            Page = new FlujoViewModel(this, store);
            Location = "Flujo de efectivo";
        }
    }
}
