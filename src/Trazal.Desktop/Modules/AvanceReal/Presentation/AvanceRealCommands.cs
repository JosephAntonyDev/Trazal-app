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
    /// - Datos pedidos al usuario: conceptId, date dentro del periodo de la obra, quantity acumulada y note opcional.
    /// - Datos por defecto / generados por el sistema (NO pedidos): id (32 caracteres hexadecimales), avance acumulado económico y porcentajes (calculados).
    /// - Limitaciones: máx 5,000 cortes, frozen requerido, acumulado no puede disminuir, máx 100% contratado, un corte por concepto/fecha.
    /// </summary>
    public sealed partial class ShellViewModel
    {
        public ICommand ShowAvanceReal { get; private set; }
        public bool IsAvanceRealSection => Page is AvanceRealViewModel || Page is ProgramViewModel view && view.IsProgress;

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
            var earliestProgressDate = work.StartDate.Date;
            var latestProgressDate = work.EndDate.Date;
            if (earliestProgressDate > latestProgressDate)
            {
                Status = "Todavía no hay fechas disponibles para registrar avances dentro del plazo de la obra.";
                return;
            }

            // Regla del contrato: Máximo 5,000 cortes
            if (history.Count >= 5000)
            {
                Status = "Se ha alcanzado el límite máximo de 5,000 cortes para esta obra.";
                return;
            }

            var availableConcepts = concepts.Where(concept =>
            {
                var latest = history.Where(entry => entry.ConceptId == concept.Id).OrderByDescending(entry => entry.Date).FirstOrDefault();
                return latest == null || latest.Quantity < concept.Quantity;
            }).ToList();
            if (specificConcept != null && !availableConcepts.Any(concept => concept.Id == specificConcept.Id))
            {
                Status = "Este concepto ya alcanzó el 100 % contratado.";
                return;
            }
            if (availableConcepts.Count == 0)
            {
                Status = "Todos los conceptos de esta obra ya alcanzaron el 100 % contratado.";
                return;
            }

            var conceptChoices = availableConcepts.Select(c => c.Code + " · " + c.Description).ToArray();
            var defaultChoice = specificConcept != null 
                ? (specificConcept.Code + " · " + specificConcept.Description) 
                : conceptChoices[0];

            var e = new Editor
            {
                Title = "Capturar avance",
                Help = "La cantidad se captura acumulada. Si eliges porcentaje adicional, se suma al acumulado del corte anterior. Puedes registrar avances en varias fechas de la obra hasta completar el 100 %."
            };

            // Campos pedidos al usuario
            e.Add("concept", "Concepto *", defaultChoice, choices: conceptChoices, placeholder: "Selecciona el concepto");

            Func<Concept> getSelectedConcept = () =>
            {
                var val = e.Value("concept");
                return availableConcepts.FirstOrDefault(c => (c.Code + " · " + c.Description) == val) ?? availableConcepts[0];
            };

            DateTime suggestedDate;
            try
            {
                suggestedDate = Scheduling.SuggestProgressDate(
                    history.Where(entry => entry.ConceptId == getSelectedConcept().Id),
                    vm.CutDate ?? DateTime.Today,
                    earliestProgressDate,
                    latestProgressDate);
            }
            catch (InvalidOperationException)
            {
                Status = "No hay otra fecha de corte disponible para este concepto dentro del periodo de la obra.";
                return;
            }
            e.Add("date", "Fecha de corte *", suggestedDate.ToString("yyyy-MM-dd"));
            var progressDateField = e.Fields.First(field => field.Key == "date");
            progressDateField.DateMinimum = earliestProgressDate;
            progressDateField.DateMaximum = latestProgressDate;
            progressDateField.Help = "Selecciona cualquier fecha dentro del periodo de la obra. Los días fuera del periodo aparecen en gris.";
            e.Add("mode", "Modo de captura *", "Cantidad acumulada", choices: new[] { "Cantidad acumulada", "Porcentaje adicional" });

            var dateField = progressDateField;
            var conceptField = e.Fields.FirstOrDefault(field => field.Key == "concept");
            if (conceptField != null && dateField != null)
            {
                conceptField.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != "Value") return;
                    DateTime currentDate;
                    if (!DateTime.TryParseExact(dateField.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out currentDate))
                        currentDate = vm.CutDate ?? DateTime.Today;
                    var selectedConcept = getSelectedConcept();
                    var conceptHistory = history.Where(entry => entry.ConceptId == selectedConcept.Id).ToList();
                    if (conceptHistory.Any(entry => entry.Date.Date == currentDate.Date))
                    {
                        try
                        {
                            dateField.Value = Scheduling.SuggestProgressDate(conceptHistory, currentDate, earliestProgressDate, latestProgressDate).ToString("yyyy-MM-dd");
                        }
                        catch (InvalidOperationException)
                        {
                            Status = "No hay otra fecha de corte disponible para este concepto dentro del periodo de la obra.";
                        }
                    }
                };
            }

            var curConcept = getSelectedConcept();
            e.Add("quantity", "Cantidad acumulada (" + curConcept.Unit + ") *", "", 
                "Contratado: " + curConcept.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + curConcept.Unit + ". Máximo: 100 % contratado.", 
                24);
            e.Add("note", "Observación (opcional)", max: 500);

            Action updateLabels = () =>
            {
                var c = getSelectedConcept();
                var mode = e.Value("mode");
                var qtyField = e.Fields.FirstOrDefault(f => f.Key == "quantity");
                if (qtyField != null)
                {
                    if (mode == "Porcentaje adicional")
                    {
                        qtyField.Label = "Porcentaje adicional del corte (%) *";
                        qtyField.Help = "Se suma al corte anterior. Contratado: " + c.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + c.Unit + " (equivale al 100 %).";
                    }
                    else
                    {
                        qtyField.Label = "Cantidad acumulada (" + c.Unit + ") *";
                        qtyField.Help = "Contratado: " + c.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + c.Unit + ". Máximo: 100 % contratado.";
                    }
                }
            };

            if (conceptField != null) conceptField.PropertyChanged += (_, args) => { if (args.PropertyName == "Value") updateLabels(); };
            var modeField = e.Fields.FirstOrDefault(f => f.Key == "mode");
            if (modeField != null) modeField.PropertyChanged += (_, args) => { if (args.PropertyName == "Value") updateLabels(); };

            Func<ProgressEntry> read = () =>
            {
                var c = getSelectedConcept();

                DateTime date;
                if (!DateTime.TryParseExact(e.Value("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw new ArgumentException("Selecciona una fecha válida.");

                // Regla del contrato: Fechas entre 1900-01-01 y 2100-12-31
                if (date.Year < 1900 || date.Year > 2100)
                    throw new ArgumentException("La fecha debe estar entre 1900 y 2100.");

                var rawQty = e.Value("quantity").Trim();
                if (rawQty.Contains(",") || rawQty.IndexOfAny(new[] { 'e', 'E', ' ', '\t' }) >= 0)
                    throw new ArgumentException("Revisa la cantidad. Usa punto decimal, sin comas ni exponentes.");

                decimal value;
                if (!decimal.TryParse(rawQty, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
                    throw new ArgumentException("Escribe una cantidad numérica válida.");

                if (e.Value("mode") == "Porcentaje adicional")
                {
                    if (value <= 0 || value > 100 || decimal.Round(value, 4) != value)
                        throw new ArgumentException("El porcentaje adicional debe ser mayor a 0 y como máximo 100 %, con hasta cuatro decimales.");
                    var previous = history.Where(entry => entry.ConceptId == c.Id && entry.Date.Date < date.Date)
                        .OrderByDescending(entry => entry.Date).FirstOrDefault();
                    value = (previous?.Quantity ?? 0m) + c.Quantity * value / 100m;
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

                Scheduling.ValidateProgressRange(work, p);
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
                    vm.CutDate = p.Date;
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
