using System;
using System.Globalization;
using System.Windows.Input;
using Trazal.Desktop.Modules.FlujoEfectivo.Presentation;

namespace Trazal.Desktop
{
    /// <summary>
    /// Extensión parcial de ShellViewModel para el módulo Flujo de Efectivo y la modal "Registrar movimiento".
    /// Cumple con las especificaciones del diseño:
    /// - Datos pedidos al usuario: Fecha *, Tipo * (Entrada de dinero / Pago), Descripción * (máx 500), Importe MXN * (positivo, máx 2 decimales).
    /// - Datos por defecto / generados por el sistema (NO pedidos): id (32 caracteres hexadecimales), workId, saldos acumulados (calculados).
    /// - No pide campos no admitidos por el contrato (proveedor, folio, método de pago, estado de pago, adjuntos).
    /// </summary>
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

        public void AddCashMovement(FlujoViewModel vm, CashMovement existing = null)
        {
            var isEdit = existing != null;

            var e = new Editor
            {
                Title = isEdit ? "Editar movimiento" : "Registrar movimiento",
                Help = "Registra las entradas y pagos del proyecto. El saldo disponible y los totales se calculan automáticamente."
            };

            var defaultDate = isEdit
                ? existing.Date.ToString("yyyy-MM-dd")
                : (vm.CutDate ?? DateTime.Today).ToString("yyyy-MM-dd");

            var defaultType = isEdit 
                ? (existing.Type == "Entrada" ? "Entrada de dinero" : "Pago") 
                : "Entrada de dinero";
            var defaultDesc = isEdit ? existing.Description : "";
            var defaultAmt = isEdit ? existing.Amount.ToString("0.##", CultureInfo.InvariantCulture) : "";

            // Campos solicitados al usuario
            e.Add("date",        "Fecha *",        defaultDate);
            e.Add("type",        "Tipo *",         defaultType, choices: new[] { "Entrada de dinero", "Pago" });
            e.Add("description", "Descripción *",  defaultDesc, max: 500, placeholder: "Ej. Anticipo recibido o pago a proveedor de concreto");
            e.Add("amount",      "Importe MXN *",  defaultAmt,  max: 20,  placeholder: "Ej. 15000.00");

            Func<CashMovement> read = () =>
            {
                DateTime date;
                if (!DateTime.TryParseExact(e.Value("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw new ArgumentException("Selecciona una fecha válida.");

                if (date.Year < 1900 || date.Year > 2100)
                    throw new ArgumentException("La fecha debe estar entre 1900 y 2100.");

                var typeSelection = e.Value("type");
                var typeStr = typeSelection == "Entrada de dinero" ? "Entrada" : "Pago";

                var desc = e.Value("description").Trim();
                if (string.IsNullOrEmpty(desc))
                    throw new ArgumentException("La descripción es obligatoria.");
                if (desc.Length > 500)
                    throw new ArgumentException("La descripción admite hasta 500 caracteres.");

                var rawAmount = e.Value("amount").Trim();
                if (rawAmount.Contains(",") || rawAmount.IndexOfAny(new[] { 'e', 'E', ' ', '\t' }) >= 0)
                    throw new ArgumentException("Revisa el importe. Usa punto decimal, sin separadores de miles ni exponentes (ej. 15000.00).");

                decimal amount;
                if (!decimal.TryParse(rawAmount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount))
                    throw new ArgumentException("Escribe un importe numérico válido.");

                if (amount <= 0)
                    throw new ArgumentException("El importe debe ser mayor a cero.");

                if (decimal.Round(amount, 2) != amount)
                    throw new ArgumentException("El importe admite como máximo dos decimales.");

                return new CashMovement
                {
                    // id: 32 caracteres hexadecimales
                    Id          = isEdit ? existing.Id : Guid.NewGuid().ToString("N"),
                    WorkId      = isEdit ? existing.WorkId : (vm.SelectedWork != null ? vm.SelectedWork.Id : Guid.NewGuid().ToString("N")),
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

                    // TODO: Sincronizar en el documento completo de la obra cuando se active el envío por API
                    Dialog = null;
                    Status = isEdit ? "Movimiento actualizado." : "Movimiento registrado correctamente.";
                },
                () => Dialog = null,
                isEdit
            );

            Dialog = e;
        }
    }
}
