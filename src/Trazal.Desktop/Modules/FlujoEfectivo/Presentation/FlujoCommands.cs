using System;
using System.Globalization;
using System.Windows.Input;
using Trazal.Desktop.Modules.FlujoEfectivo.Presentation;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public ICommand ShowFlujoEfectivo { get; private set; }
        public bool IsFlujoRealSection { get { return Page is FlujoViewModel; } }

        internal void ConfigureFlujoEfectivo()
        {
            ShowFlujoEfectivo = new ActionCommand(_ => Safe(OpenFlujo));
        }

        private void OpenFlujo()
        {
            Page = new FlujoViewModel(this, store);
            Location = "Flujo de efectivo";
        }

        public void AddCashMovement(FlujoViewModel vm, CashMovement existing = null)
        {
            var isEdit = existing != null;

            var e = new Editor
            {
                Title = isEdit ? "Editar movimiento" : "Registrar movimiento",
                Help = "Registra entradas de dinero (anticipos, pagos de cliente) o pagos realizados (proveedores, subcontratistas)."
            };

            var defaultDate = isEdit
                ? existing.Date.ToString("yyyy-MM-dd")
                : (vm.CutDate ?? DateTime.Today).ToString("yyyy-MM-dd");

            var defaultType = isEdit ? (existing.Type == "Entrada" ? "Entrada de dinero" : "Pago") : "Entrada de dinero";
            var defaultDesc = isEdit ? existing.Description : "";
            var defaultAmt  = isEdit ? existing.Amount.ToString("0.##", CultureInfo.InvariantCulture) : "";

            e.Add("date",        "Fecha *",        defaultDate);
            e.Add("type",        "Tipo *",         defaultType, choices: new[] { "Entrada de dinero", "Pago" });
            e.Add("description", "Descripci\u00f3n *", defaultDesc, max: 300, placeholder: "Ej. Anticipo recibido o pago a proveedor de concreto");
            e.Add("amount",      "Importe MXN *",  defaultAmt,  max: 20,  placeholder: "Ej. 15000.00");

            Func<CashMovement> read = () =>
            {
                DateTime date;
                if (!DateTime.TryParseExact(e.Value("date"), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw new ArgumentException("Selecciona una fecha v\u00e1lida.");

                var typeStr = e.Value("type") == "Entrada de dinero" ? "Entrada" : "Pago";
                var desc = e.Value("description").Trim();
                if (string.IsNullOrEmpty(desc))
                    throw new ArgumentException("La descripci\u00f3n es obligatoria.");

                var amount = Parse(e.Value("amount"), "el importe");
                if (amount <= 0)
                    throw new ArgumentException("El importe debe ser mayor a cero.");

                return new CashMovement
                {
                    Id          = isEdit ? existing.Id : Guid.NewGuid(),
                    WorkId      = isEdit ? existing.WorkId : (vm.SelectedWork != null ? vm.SelectedWork.Id : string.Empty),
                    Date        = date,
                    Type        = typeStr,
                    Description = desc,
                    Amount      = amount
                };
            };

            e.Configure(
                () => read(),
                () =>
                {
                    var movement = read();
                    if (isEdit)
                        vm.UpdateItem(existing, movement);
                    else
                        vm.AddItem(movement);

                    // TODO: Persist to backend API when integrated
                    Dialog = null;
                    Status = isEdit ? "Movimiento actualizado." : "Movimiento registrado correctamente.";
                },
                () => Dialog = null,
                false
            );

            Dialog = e;
        }
    }
}
