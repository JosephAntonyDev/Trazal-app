using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Trazal.Data;

namespace Trazal.Desktop
{
    public sealed class WorkPackageRow : Observable
    {
        private readonly PackageWork source;
        private bool include;
        public string Id => source.Work.Id;
        public string Title => source.Work.Title;
        public string Content => Mx.Money(source.Work.Subtotal) + " · " + source.Incoming;
        public string Type => source.Work.Type;
        public bool Available => source.CanImport;
        public bool Replaces => source.State == PackageWorkState.Different;
        public bool Include { get => include; set { if (Available && Set(ref include, value)) { Notify(nameof(State)); Notify(nameof(Warns)); } } }
        public bool Warns => Replaces && Include;
        public string State => source.State == PackageWorkState.New ? Include ? "Se agregará" : "No se agregará"
            : source.State == PackageWorkState.Same ? "Ya la tienes, igual"
            : source.State == PackageWorkState.InCloud ? "Ya la tienes y está en la nube"
            : Include ? "Reemplazará la de este equipo" : "Ya la tienes, con otros datos";
        public string Note => source.State == PackageWorkState.InCloud ? "Se conserva. Usa Sincronización para traer sus cambios."
            : Replaces ? "Aquí: " + source.Current + (Include ? "" : ". Márcala solo si quieres reemplazarla.") : "";
        public bool HasNote => Note != "";
        public WorkPackageRow(PackageWork source)
        {
            this.source = source;
            // Lo nuevo entra; lo que ya existe se queda como está hasta que la persona decida lo contrario.
            include = source.State == PackageWorkState.New;
            PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Notify(nameof(Note)); };
        }
    }

    /// <summary>Elegir qué obras del archivo se agregan a este equipo.</summary>
    public sealed class WorkPackageViewModel : Observable, IDisposable
    {
        private readonly PreparedWorkPackage prepared;
        public List<WorkPackageRow> Rows { get; }
        public string Subtitle => prepared.SourceName;
        public string AccountNote { get; }
        public bool HasAccountNote => AccountNote != "";
        public int Added => Rows.Count(r => r.Include && !r.Replaces);
        public int Replaced => Rows.Count(r => r.Include && r.Replaces);
        public string Summary
        {
            get
            {
                var kept = Rows.Count(r => !r.Available);
                return Works(Rows.Count) + " en el archivo · " + (Added + Replaced) + (Added + Replaced == 1 ? " seleccionada" : " seleccionadas") + (kept == 0 ? "" : " · " + kept + " sin cambios");
            }
        }
        public string Blocking => Added + Replaced > 0 ? ""
            : Rows.All(r => !r.Available) ? "Ya tienes todas estas obras. No hay nada que importar." : "Marca al menos una obra para importarla.";
        public bool HasBlocking => Blocking != "";
        public string SaveLabel => Added + Replaced == 0 ? "Importar obras"
            : Replaced == 0 ? "Importar " + Works(Added)
            : Added == 0 ? "Reemplazar " + Works(Replaced)
            : "Agregar " + Added + " y reemplazar " + Replaced;
        public ICommand SelectAll { get; }
        public ICommand SelectNone { get; }
        public ICommand Save { get; }
        public ICommand Back { get; }

        public WorkPackageViewModel(ShellViewModel shell, PreparedWorkPackage prepared, bool signedIn)
        {
            this.prepared = prepared;
            Rows = prepared.Works.Select(w => new WorkPackageRow(w)).ToList();
            AccountNote = !prepared.FromAnotherAccount ? ""
                : signedIn ? "Estas obras vienen de otra cuenta. Se agregarán a la que tienes abierta."
                : "Estas obras se sincronizaban con una cuenta. Si vas a seguir haciéndolo, inicia sesión con ella antes de importarlas.";
            foreach (var row in Rows) row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WorkPackageRow.Include) && !selecting) Refresh(); };
            SelectAll = new ActionCommand(_ => Select(true), _ => !shell.IsBusy && Rows.Any(r => r.Available && !r.Include));
            SelectNone = new ActionCommand(_ => Select(false), _ => !shell.IsBusy && Rows.Any(r => r.Include));
            Save = new ActionCommand(_ => shell.ConfirmPackage(this), _ => !shell.IsBusy && Rows.Any(r => r.Include));
            Back = new ActionCommand(_ => shell.OpenHome(), _ => !shell.IsBusy);
        }

        private bool selecting;
        private void Select(bool include)
        {
            selecting = true;
            foreach (var row in Rows) row.Include = include;
            selecting = false;
            Refresh();
        }
        private void Refresh()
        {
            foreach (var name in new[] { nameof(Summary), nameof(Blocking), nameof(HasBlocking), nameof(SaveLabel) }) Notify(name);
            CommandManager.InvalidateRequerySuggested();
        }
        internal WorkPackageResult Import(LocalStore store) => store.ImportWorks(prepared, Rows.Where(r => r.Include).Select(r => r.Id));
        internal static string Works(int count) => count + (count == 1 ? " obra" : " obras");
        public void Dispose() => prepared.Dispose();
    }
}
