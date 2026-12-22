using System.Linq;

namespace Trazal.Desktop
{
    /// <summary>
    /// Navegación lateral al flujo completo de programa por obra.
    /// </summary>
    public sealed partial class ShellViewModel
    {
        public System.Windows.Input.ICommand ShowPrograma { get; private set; }
        public bool IsProgramaSection => Page is ProgramViewModel view && !view.IsProgress || Page is WorkImportViewModel import && import.Target == ImportTarget.Program;

        internal void ConfigurePrograma()
        {
            ShowPrograma = new ActionCommand(_ => Safe(OpenPrograma));
        }

        private void OpenPrograma()
        {
            var currentProgram = Page as ProgramViewModel;
            var works = store.GetWorks();
            var selected = CurrentWork;
            var work = works.FirstOrDefault(item => item.Id == selected?.Id) ?? works.FirstOrDefault();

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
