using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.FlujoEfectivo.Presentation
{
    /// <summary>
    /// Modelo de movimiento monetario (Entrada o Pago) para el flujo de efectivo.
    /// Su identificador y workId usan 32 caracteres hexadecimales para concordar
    /// con la estructura general del documento del backend.
    /// </summary>
    public sealed class CashMovement : Observable
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string WorkId { get; set; } = "";
        public DateTime Date { get; set; }

        private string _type = "Entrada";
        public string Type
        {
            get { return _type; }
            set { _type = value; Notify(nameof(Type)); }
        }

        private string _description = "";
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

    /// <summary>
    /// ViewModel para el módulo de Flujo de Efectivo.
    /// Los datos de movimientos se precargan como prueba según requerimiento visual,
    /// listos para sincronizarse mediante el documento completo de la obra con el backend.
    /// </summary>
    public sealed class FlujoViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;

        public ICommand AddMovementCommand { get; }
        public ICommand EditWorkCommand { get; }
        public ICommand ExportCommand { get; }

        public FlujoViewModel(ShellViewModel shell, LocalStore store)
        {
            this.shell = shell;
            this.store = store;

            // Inicializar colecciones y campos antes de disparar cálculos para evitar ArgumentNullException (source null)
            _items = new ObservableCollection<CashMovement>();
            _cutDate = DateTime.Today;

            AddMovementCommand = new ActionCommand(_ => shell.AddCashMovement(this));
            EditWorkCommand = new ActionCommand(_ => { if (SelectedWork != null) shell.EditWork(SelectedWork); });
            ExportCommand = new ActionCommand(_ => { /* Exportar movimientos */ });

            LoadMockData();
        }

        // TODO: Reemplazar datos de prueba cuando se integre la sincronización completa del documento de obra con la API
        private void LoadMockData()
        {
            var works = store.GetWorks();
            var work = works != null ? works.FirstOrDefault() : null;
            var workId = work != null ? work.Id : Guid.NewGuid().ToString("N");

            if (_items == null)
                _items = new ObservableCollection<CashMovement>();

            _items.Clear();
            _items.Add(new CashMovement
            {
                Id = Guid.NewGuid().ToString("N"),
                WorkId = workId,
                Date = new DateTime(2026, 11, 17),
                Type = "Pago",
                Description = "Pago a proveedor de concreto · ejemplo",
                Amount = 45000.00m
            });
            _items.Add(new CashMovement
            {
                Id = Guid.NewGuid().ToString("N"),
                WorkId = workId,
                Date = new DateTime(2026, 11, 11),
                Type = "Entrada",
                Description = "Anticipo recibido · ejemplo",
                Amount = 80000.00m
            });

            Notify(nameof(Items));
            RefreshTotals();
        }

        private ObservableCollection<CashMovement> _items;
        public ObservableCollection<CashMovement> Items
        {
            get { return _items; }
            set { _items = value; Notify(nameof(Items)); RefreshTotals(); }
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

        /// <summary>
        /// Fórmulas del contrato del frontend:
        /// - Entradas al corte
        /// - Egresos/Pagos al corte
        /// - Flujo de efectivo / Disponible: Entradas menos pagos
        /// </summary>
        public void RefreshTotals()
        {
            if (Items == null)
            {
                EntradasDisplay = "$0.00";
                PagosDisplay = "$0.00";
                DisponibleDisplay = "$0.00";
                return;
            }

            var cut = CutDate ?? DateTime.Today;
            var filtered = Items.Where(m => m != null && m.Date <= cut).ToList();

            var entradas = filtered.Where(m => m.Type == "Entrada").Sum(m => m.Amount);
            var pagos = filtered.Where(m => m.Type == "Pago").Sum(m => m.Amount);
            var disponible = entradas - pagos;

            EntradasDisplay = ShellViewModel.Money(entradas);
            PagosDisplay = ShellViewModel.Money(pagos);
            DisponibleDisplay = ShellViewModel.Money(disponible);
        }

        public void AddItem(CashMovement movement)
        {
            if (Items == null)
                Items = new ObservableCollection<CashMovement>();

            Items.Insert(0, movement);
            RefreshTotals();
        }

        public void UpdateItem(CashMovement existing, CashMovement updated)
        {
            if (Items == null) return;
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
                return works != null ? works.FirstOrDefault() : null;
            }
        }

        public bool HasItems { get { return Items != null && Items.Count > 0; } }
    }
}
