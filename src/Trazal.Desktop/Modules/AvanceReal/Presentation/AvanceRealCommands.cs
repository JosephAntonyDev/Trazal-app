using System;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop
{
    /// <summary>
    /// Extensión parcial de ShellViewModel para el módulo Avance Real y la modal "Capturar avance".
    /// Cumple con el contrato del backend:
    /// - Datos pedidos al usuario: conceptId, date (AAAA-MM-DD, no posterior a hoy), quantity (acumulada ejecutada > 0, máx 4 decimales), note (máx 500 opcional).
    /// - Datos por defecto / generados por el sistema (NO pedidos): id (32 caracteres hexadecimales), avance acumulado económico y porcentajes (calculados).
    /// - Limitaciones: máx 5,000 cortes, frozen requerido, acumulado no puede disminuir, máx 100% contratado, un corte por concepto/fecha.
    /// </summary>
    public sealed partial class ShellViewModel
    {
        public ICommand ShowAvanceReal { get; private set; }
        public bool IsAvanceRealSection => Page is AvanceRealViewModel;

        internal void ConfigureAvanceReal()
        {
            ShowAvanceReal = new ActionCommand(_ => Safe(OpenAvanceReal));
        }

        public void OpenAvanceReal()
        {
            Page = new AvanceRealViewModel(this, store);
            Location = "Avance real";
        }

        public void CaptureAvance(AvanceRealViewModel vm, Concept specificConcept = null)
        {
            var work = vm.SelectedWork;
            if (work == null)
            {
                Status = "Selecciona o crea una obra antes de registrar avances.";
                return;
            }

            var concepts = store.GetConcepts(work.Id);
            if (concepts.Count == 0)
            {
                Status = "La obra no tiene conceptos registrados en el presupuesto.";
                return;
            }

            // Regla del contrato: Para capturar avances, frozen debe ser verdadero
            if (!store.IsFrozen(work.Id))
            {
                Status = "Primero fija el programa de obra (línea base) antes de registrar avances reales.";
                return;
            }

            var history = store.GetProgress(work.Id);

            // Regla del contrato: Máximo 5,000 cortes
            if (history.Count >= 5000)
            {
                Status = "Se ha alcanzado el límite máximo de 5,000 cortes para esta obra.";
                return;
            }

            var conceptChoices = concepts.Select(c => c.Code + " · " + c.Description).ToArray();
            var defaultChoice = specificConcept != null 
                ? (specificConcept.Code + " · " + specificConcept.Description) 
                : conceptChoices[0];

            var e = new Editor
            {
                Title = "Capturar avance",
                Help = "Captura la cantidad ejecutada acumulada a la fecha de corte (no solo lo ejecutado ese día). No se permiten fechas futuras."
            };

            // Campos pedidos al usuario
            e.Add("concept", "Concepto *", defaultChoice, choices: conceptChoices, placeholder: "Selecciona el concepto");
            e.Add("date", "Fecha de corte *", (vm.CutDate ?? DateTime.Today).ToString("yyyy-MM-dd"));
            e.Add("mode", "Modo de captura *", "Cantidad acumulada", choices: new[] { "Cantidad acumulada", "Porcentaje acumulado" });

            Func<Concept> getSelectedConcept = () =>
            {
                var val = e.Value("concept");
                return concepts.FirstOrDefault(c => (c.Code + " · " + c.Description) == val) ?? concepts[0];
            };

            var curConcept = getSelectedConcept();
            e.Add("quantity", "Cantidad acumulada (" + curConcept.Unit + ") *", "", 
                "Contratado: " + curConcept.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + curConcept.Unit + ". Máximo: 100 % contratado.", 
                24, placeholder: "Ej. 25");
            e.Add("note", "Observación (opcional)", max: 500, placeholder: "Ej. Primer corte medido en sitio");

            Action updateLabels = () =>
            {
                var c = getSelectedConcept();
                var mode = e.Value("mode");
                var qtyField = e.Fields.FirstOrDefault(f => f.Key == "quantity");
                if (qtyField != null)
                {
                    if (mode == "Porcentaje acumulado")
                    {
                        qtyField.Label = "Avance acumulado (%) *";
                        qtyField.Help = "Contratado: " + c.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + c.Unit + " (equivale al 100 %).";
                    }
                    else
                    {
                        qtyField.Label = "Cantidad acumulada (" + c.Unit + ") *";
                        qtyField.Help = "Contratado: " + c.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + c.Unit + ". Máximo: 100 % contratado.";
                    }
                }
            };

            var conceptField = e.Fields.FirstOrDefault(f => f.Key == "concept");
            if (conceptField != null) conceptField.PropertyChanged += (_, args) => { if (args.PropertyName == "Value") updateLabels(); };
            var modeField = e.Fields.FirstOrDefault(f => f.Key == "mode");
            if (modeField != null) modeField.PropertyChanged += (_, args) => { if (args.PropertyName == "Value") updateLabels(); };

            Func<ProgressEntry> read = () =>
            {
                var c = getSelectedConcept();

                DateTime date;
                if (!DateTime.TryParseExact(e.Value("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw new ArgumentException("Selecciona una fecha válida.");

                // Regla del contrato: No se permiten fechas futuras
                if (date.Date > DateTime.Today)
                    throw new ArgumentException("No se permiten fechas futuras para el corte de avance.");

                // Regla del contrato: Fechas entre 1900-01-01 y 2100-12-31
                if (date.Year < 1900 || date.Year > 2100)
                    throw new ArgumentException("La fecha debe estar entre 1900 y 2100.");

                var rawQty = e.Value("quantity").Trim();
                if (rawQty.Contains(",") || rawQty.IndexOfAny(new[] { 'e', 'E', ' ', '\t' }) >= 0)
                    throw new ArgumentException("Revisa la cantidad. Usa punto decimal, sin comas ni exponentes.");

                decimal value;
                if (!decimal.TryParse(rawQty, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
                    throw new ArgumentException("Escribe una cantidad numérica válida.");

                if (e.Value("mode") == "Porcentaje acumulado")
                {
                    if (value <= 0 || value > 100)
                        throw new ArgumentException("El porcentaje acumulado debe ser mayor a 0 y como máximo 100 %.");
                    value = decimal.Round(c.Quantity * value / 100m, 4);
                }
                else
                {
                    if (decimal.Round(value, 4) != value)
                        throw new ArgumentException("La cantidad acumulada admite como máximo cuatro decimales.");
                }

                if (value <= 0)
                    throw new ArgumentException("La cantidad acumulada ejecutada debe ser mayor a cero.");

                if (value > c.Quantity)
                    throw new ArgumentException("La cantidad acumulada (" + value + ") supera la cantidad contratada (" + c.Quantity + " " + c.Unit + ").");

                var p = new ProgressEntry
                {
                    // id: identificador de 32 caracteres hexadecimales generado por el sistema
                    Id = Guid.NewGuid().ToString("N"),
                    ConceptId = c.Id,
                    Date = date,
                    Quantity = value,
                    Note = e.Value("note")?.Trim() ?? ""
                };

                // Valida que el acumulado no disminuya y que no haya corte duplicado en la misma fecha
                Scheduling.ValidateProgress(c, p, history.Where(x => x.ConceptId == c.Id));
                return p;
            };

            e.Configure(
                () => read(),
                () =>
                {
                    var p = read();
                    store.AddProgress(work.Id, p);
                    Dialog = null;
                    vm.Reload();
                    Status = p.Quantity == getSelectedConcept().Quantity 
                        ? "Concepto completado al 100 %." 
                        : "Avance acumulado registrado correctamente.";
                },
                () => Dialog = null,
                false
            );

            Dialog = e;
        }
    }
}
