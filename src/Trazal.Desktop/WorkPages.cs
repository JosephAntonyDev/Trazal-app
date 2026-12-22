using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Trazal.Core;

namespace Trazal.Desktop
{
    /// <summary>Pantalla asociada a una obra: al cambiar de sección se conserva la misma obra.</summary>
    public interface IWorkPage
    {
        Work CurrentWork { get; }
        /// <summary>Fecha de corte elegida, o null si la pantalla no la comparte.</summary>
        DateTime? CurrentCut { get; }
    }

    internal static class WorkLabels
    {
        /// <summary>Nombre visible por id. Si dos obras se llaman igual, agrega su fecha y parte del id.</summary>
        public static Dictionary<string, string> For(IEnumerable<Work> works)
        {
            var list = works.ToList();
            var repeated = new HashSet<string>(list.GroupBy(w => w.Title, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
            return list.ToDictionary(w => w.Id, w => repeated.Contains(w.Title)
                ? w.Title + " (" + Mx.Day(w.StartDate) + " · " + w.Id.Substring(0, 6) + ")"
                : w.Title);
        }
    }

    /// <summary>Colección que se reemplaza completa con un solo aviso a la tabla, en lugar de uno por fila.</summary>
    public sealed class BulkCollection<T> : ObservableCollection<T>
    {
        public void Replace(IEnumerable<T> items)
        {
            var next = items.ToList();
            if (Count == 0 && next.Count == 0) return;
            Items.Clear();
            foreach (var item in next) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    public sealed partial class ShellViewModel
    {
        private Work CurrentWork => (Page as IWorkPage)?.CurrentWork;
    }
}
