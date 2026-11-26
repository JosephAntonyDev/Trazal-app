using System;
using System.Collections.ObjectModel;
using System.Linq;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.FlujoEfectivo.Presentation
{
    public sealed class CashMovement : Observable
    {
        public Guid Id { get; set; }
        public string WorkId { get; set; }
        public DateTime Date { get; set; }

        private string _type;
        public string Type
        {
            get { return _type; }
            set { _type = value; Notify(nameof(Type)); }
        }

        private string _description;
        public string Description
        {
            get { return _description; }
            set { _description = value; Notify(nameof(Description)); }
        }

        private decimal _amount;
        public decimal Amount
        {
            get { return _amount; }
            set { _amount = value; Notify(nameof(Amount)); }
        }

        public bool IsEntrada { get { return Type == "Entrada"; } }
        public bool IsPago { get { return Type == "Pago"; } }
    }

    public sealed class FlujoViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;

        public FlujoViewModel(ShellViewModel shell, LocalStore store)
        {
            this.shell = shell;
            this.store = store;

            Items = new ObservableCollection<CashMovement>();
            CutDate = DateTime.Today;

            LoadMockData();
        }

        // TODO: Replace mock data with API call when backend is integrated
        private void LoadMockData()
        {
            var works = store.GetWorks();
            var work = works.FirstOrDefault();
            var workId = work != null ? work.Id : string.Empty;

            Items.Clear();
            Items.Add(new CashMovement
            {
                Id = Guid.NewGuid(),
                WorkId = workId,
                Date = new DateTime(2026, 11, 17),
                Type = "Pago",
                Description = "Pago a proveedor de concreto \u00b7 ejemplo",
                Amount = 45000m
            });
            Items.Add(new CashMovement
            {
                Id = Guid.NewGuid(),
                WorkId = workId,
                Date = new DateTime(2026, 11, 11),
                Type = "Entrada",
                Description = "Anticipo recibido \u00b7 ejemplo",
                Amount = 80000m
            });

            RefreshTotals();
        }

        private ObservableCollection<CashMovement> _items;
        public ObservableCollection<CashMovement> Items
        {
            get { return _items; }
            set { _items = value; Notify(nameof(Items)); }
        }

        private DateTime? _cutDate;
        public DateTime? CutDate
        {
            get { return _cutDate; }
            set
            {
                _cutDate = value;
                Notify(nameof(CutDate));
                RefreshTotals();
            }
        }

        private string _entradasDisplay = "$0.00";
        public string EntradasDisplay
        {
            get { return _entradasDisplay; }
            private set { _entradasDisplay = value; Notify(nameof(EntradasDisplay)); }
        }

        private string _pagosDisplay = "$0.00";
        public string PagosDisplay
        {
            get { return _pagosDisplay; }
            private set { _pagosDisplay = value; Notify(nameof(PagosDisplay)); }
        }

        private string _disponibleDisplay = "$0.00";
        public string DisponibleDisplay
        {
            get { return _disponibleDisplay; }
            private set { _disponibleDisplay = value; Notify(nameof(DisponibleDisplay)); }
        }

        public void RefreshTotals()
        {
            var cut = CutDate ?? DateTime.Today;
            var filtered = Items.Where(m => m.Date <= cut).ToList();

            var entradas = filtered.Where(m => m.Type == "Entrada").Sum(m => m.Amount);
            var pagos = filtered.Where(m => m.Type == "Pago").Sum(m => m.Amount);
            var disponible = entradas - pagos;

            EntradasDisplay = ShellViewModel.Money(entradas);
            PagosDisplay = ShellViewModel.Money(pagos);
            DisponibleDisplay = ShellViewModel.Money(disponible);
        }

        public void AddItem(CashMovement movement)
        {
            Items.Insert(0, movement);
            RefreshTotals();
        }

        public void UpdateItem(CashMovement existing, CashMovement updated)
        {
            var idx = Items.IndexOf(existing);
            if (idx >= 0)
                Items[idx] = updated;
            RefreshTotals();
        }

        public Work SelectedWork
        {
            get
            {
                var works = store.GetWorks();
                return works.FirstOrDefault();
            }
        }

        public bool HasItems { get { return Items.Count > 0; } }
    }
}
