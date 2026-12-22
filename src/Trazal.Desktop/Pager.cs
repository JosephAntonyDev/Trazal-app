using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace Trazal.Desktop
{
    /// <summary>Un botón del paginador: un número de página o los puntos que separan páginas lejanas.</summary>
    public sealed class PageSlot : Observable
    {
        private int number;
        private bool isCurrent;
        public int Number { get => number; internal set { if (Set(ref number, value)) { Notify(nameof(Label)); Notify(nameof(Name)); Notify(nameof(IsGap)); } } }
        public bool IsCurrent { get => isCurrent; internal set { if (Set(ref isCurrent, value)) Notify(nameof(Name)); } }
        public bool IsGap => Number == 0;
        public string Label => IsGap ? "…" : Number.ToString();
        public string Name => IsGap ? "Más páginas" : "Página " + Number + (IsCurrent ? ", actual" : "");
        public ICommand Open { get; internal set; }
    }

    /// <summary>Divide una lista en páginas. Muestra siempre la primera, la última y las cercanas a la actual.</summary>
    public sealed class Pager : Observable
    {
        private const int MaxSlots = 7;
        private readonly Action changed;
        private int total, page = 1, size;
        public static readonly int[] Sizes = { 12, 24, 48 };
        public List<PageSlot> Slots { get; private set; } = new List<PageSlot>();
        public int Page => page;
        public int Pages => Math.Max(1, (total + size - 1) / size);
        public int Size
        {
            get => size;
            set
            {
                if (!Sizes.Contains(value) || value == size) return;
                // Al cambiar el tamaño se queda en la página que contiene lo que se estaba viendo.
                var first = (page - 1) * size;
                size = value;
                page = first / size + 1;
                Refresh();
                changed();
            }
        }
        public string[] SizeOptions => Sizes.Select(Text).ToArray();
        public string SizeOption { get => Text(size); set => Size = Sizes.FirstOrDefault(s => Text(s) == value); }
        public bool Visible => total > Sizes[0];
        public bool HasPages => Pages > 1;
        public string Range => total == 0 ? "" : "Mostrando " + ((page - 1) * size + 1) + "–" + Math.Min(total, page * size) + " de " + total;
        public ICommand Previous { get; }
        public ICommand Next { get; }

        public Pager(int size, int page, Action changed)
        {
            this.changed = changed;
            this.size = Sizes.Contains(size) ? size : Sizes[0];
            this.page = Math.Max(1, page);
            Previous = new ActionCommand(_ => Go(this.page - 1), _ => this.page > 1);
            Next = new ActionCommand(_ => Go(this.page + 1), _ => this.page < Pages);
        }

        public void Go(int target)
        {
            target = Math.Max(1, Math.Min(Pages, target));
            if (target == page) return;
            page = target;
            Refresh();
            changed();
        }

        /// <summary>Recorta la lista a la página actual. Con <paramref name="first"/> vuelve a la primera, por ejemplo al filtrar.</summary>
        public List<T> Slice<T>(IList<T> items, bool first = false)
        {
            total = items.Count;
            page = first ? 1 : Math.Min(page, Pages);
            Refresh();
            return items.Skip((page - 1) * size).Take(size).ToList();
        }

        private void Refresh()
        {
            var numbers = Numbers(page, Pages);
            // Los botones se reutilizan: así el teclado no pierde el foco al cambiar de página.
            if (Slots.Count != numbers.Length)
            {
                Slots = numbers.Select(_ => { var slot = new PageSlot(); slot.Open = new ActionCommand(__ => Go(slot.Number), __ => !slot.IsGap); return slot; }).ToList();
                Notify(nameof(Slots));
            }
            for (int i = 0; i < numbers.Length; i++) { Slots[i].Number = numbers[i]; Slots[i].IsCurrent = numbers[i] == page; }
            Notify(nameof(Page)); Notify(nameof(Pages)); Notify(nameof(Size)); Notify(nameof(SizeOption)); Notify(nameof(Visible)); Notify(nameof(HasPages)); Notify(nameof(Range));
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>Números que se muestran; 0 son los puntos suspensivos.</summary>
        internal static int[] Numbers(int page, int pages)
        {
            if (pages <= MaxSlots) return Enumerable.Range(1, pages).ToArray();
            if (page <= 4) return new[] { 1, 2, 3, 4, 5, 0, pages };
            if (page >= pages - 3) return new[] { 1, 0, pages - 4, pages - 3, pages - 2, pages - 1, pages };
            return new[] { 1, 0, page - 1, page, page + 1, 0, pages };
        }
        private static string Text(int size) => size + " por página";
    }

    /// <summary>Lo que se estaba viendo en Mis obras, para volver al mismo lugar después de abrir una obra.</summary>
    public sealed class WorksPlace
    {
        public const string AllTypes = "Todos los tipos";
        public string Search { get; set; } = "";
        public string Type { get; set; } = AllTypes;
        public int Page { get; set; } = 1;
        public int Size { get; set; } = Pager.Sizes[0];
        /// <summary>Después de agregar obras se muestra todo desde el principio: un filtro anterior podría ocultarlas.</summary>
        public void Reset() { Search = ""; Type = AllTypes; Page = 1; }
    }
}
