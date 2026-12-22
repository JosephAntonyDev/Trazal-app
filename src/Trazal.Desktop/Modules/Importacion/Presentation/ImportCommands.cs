using System.Windows.Input;
using Trazal.Core;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public ICommand ImportWork { get; private set; }

        internal void ConfigureImport()
        {
            ImportWork = new ActionCommand(_ => OpenWorkImport());
        }

        public void OpenWorkImport() => Safe(() =>
        {
            Page = new WorkImportViewModel(this, store, ImportTarget.NewWork, null);
            Location = "Mis obras / Importar desde Excel";
        });

        /// <summary>Agrega a una obra existente el programa, los avances o los movimientos de un Excel.</summary>
        public void OpenDataImport(Work work, ImportTarget target) => Safe(() =>
        {
            Page = new WorkImportViewModel(this, store, target, work);
            Location = target == ImportTarget.Program ? "Programa / Importar desde Excel"
                : target == ImportTarget.Progress ? "Avance real / Importar desde Excel" : "Flujo de efectivo / Importar desde Excel";
        });
    }
}
