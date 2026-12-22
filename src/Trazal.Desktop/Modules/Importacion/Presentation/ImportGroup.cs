using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace Trazal.Desktop
{
    /// <summary>Renglón encontrado en Excel que el usuario puede marcar o desmarcar.</summary>
    public sealed class ImportPick : Observable
    {
        private bool include;
        public bool Include { get => include; set => Set(ref include, value && Available); }
        public bool Available { get; set; } = true;
        /// <summary>Qué resolvió Trazal en este renglón, o por qué no se puede importar.</summary>
        public string Note { get; set; } = "";
        public bool HasNote => Note.Length > 0;
        public int Row { get; set; }
        public string Code { get; set; } = "";
        public string Description { get; set; } = "";
        public string Section { get; set; } = "";
        public bool HasSection => Section.Length > 0;
        public string Quantity { get; set; } = "";
        public string Price { get; set; } = "";
        public string Period { get; set; } = "";
        public string Category { get; set; } = "";
        public DateTime Date { get; set; }
        public decimal Value { get; set; }
        public string Amount => Mx.Money(Value);
        public object Source { get; set; }
    }

    /// <summary>Una parte de lo que se importará: conceptos, programa, avance, gastos o cobros.</summary>
    public sealed class ImportGroup : Observable
    {
        private readonly Action changed;
        private bool include, enabled = true, isOpen, bulk;
        private string detail = "";
        public string Title { get; }
        public BulkCollection<ImportPick> Rows { get; } = new BulkCollection<ImportPick>();
        public ICommand Open { get; }
        public ICommand SelectAll { get; }
        public ICommand SelectNone { get; }

        public ImportGroup(string title, Action<ImportGroup> open, Action changed)
        {
            Title = title;
            this.changed = changed;
            Open = new ActionCommand(_ => open(this), _ => HasRows);
            SelectAll = new ActionCommand(_ => SetAll(true), _ => Rows.Any(r => r.Available && !r.Include));
            SelectNone = new ActionCommand(_ => SetAll(false), _ => Rows.Any(r => r.Include));
        }

        public bool Include { get => include; set { if (Set(ref include, value)) changed(); } }
        /// <summary>Falso si el Excel no trae esta parte o si depende de otra que no se eligió.</summary>
        public bool Enabled { get => enabled; private set => Set(ref enabled, value); }
        public bool Active => Enabled && Include;
        public string Detail { get => detail; private set => Set(ref detail, value); }
        public bool HasRows => Rows.Count > 0;
        public bool IsOpen { get => isOpen; set => Set(ref isOpen, value); }
        public string TabLabel => Title + " (" + Rows.Count(r => r.Include) + " de " + Rows.Count + ")";

        /// <summary>Renglones que sí se importarán.</summary>
        public List<ImportPick> Selected => Active ? Rows.Where(r => r.Include).ToList() : new List<ImportPick>();
        public List<T> Sources<T>() => Selected.Select(r => (T)r.Source).ToList();

        public void Load(IEnumerable<ImportPick> rows)
        {
            var next = rows.ToList();
            foreach (var row in next)
            {
                row.Include = row.Available;
                row.PropertyChanged += (_, args) => { if (!bulk && args.PropertyName == nameof(ImportPick.Include)) changed(); };
            }
            Rows.Replace(next);
            Set(ref include, next.Any(r => r.Include), nameof(Include));
            Notify(nameof(HasRows));
        }

        /// <summary>Opción sin renglones propios, como fijar el programa.</summary>
        public void Offer(bool value) => Set(ref include, value, nameof(Include));

        public void Describe(bool available, string text)
        {
            Enabled = available;
            Detail = text;
            Notify(nameof(TabLabel));
        }

        private void SetAll(bool value)
        {
            bulk = true;
            try { foreach (var row in Rows) row.Include = value; }
            finally { bulk = false; }
            changed();
        }
    }
}
