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
                Section = "TRAZAL / AVANCE REAL",
                Title = "Capturar avance",
                Help = "La cantidad se captura acumulada. Si eliges porcentaje adicional, se suma al acumulado del corte anterior. Puedes registrar avances en varias fechas de la obra hasta completar el 100 %."
            };

            // Campos pedidos al usuario
            var conceptField = e.Add("concept", "Concepto *", defaultChoice, choices: conceptChoices, placeholder: "Selecciona el concepto");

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
            var dateField = e.Add("date", "Fecha de corte *", suggestedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            dateField.DateMinimum = earliestProgressDate;
            dateField.DateMaximum = latestProgressDate;
            dateField.Help = "Selecciona una fecha libre dentro del periodo de la obra (" + earliestProgressDate.ToString("dd/MM/yyyy") + " – " + latestProgressDate.ToString("dd/MM/yyyy") + ").";
            var modeField = e.Add("mode", "Modo de captura *", "Cantidad acumulada", choices: new[] { "Cantidad acumulada", "Porcentaje adicional", "Completar al 100 %" });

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
                            dateField.Value = Scheduling.SuggestProgressDate(conceptHistory, currentDate, earliestProgressDate, latestProgressDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        }
                        catch (InvalidOperationException)
                        {
                            Status = "No hay otra fecha de corte disponible para este concepto dentro del periodo de la obra.";
                        }
                    }
                };
            }

            var curConcept = getSelectedConcept();
            var qtyField = e.Add("quantity", "Cantidad acumulada (" + curConcept.Unit + ") *", "",
                help: "Contratado: " + curConcept.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + curConcept.Unit + ". Máximo: 100 % contratado.",
                max: 24,
                placeholder: "Ej. " + curConcept.Quantity.ToString("0.####", CultureInfo.InvariantCulture),
                detailHelp: "El avance se guarda acumulado a la fecha de corte (no puede disminuir respecto a un corte anterior ni superar el 100 % contratado o un corte posterior). Cada fecha admite un solo registro por concepto.");
            e.Add("note", "Observación (opcional)", max: 500, placeholder: "Ej. Avance medido y verificado en campo", isMultiline: true);

            Action updateLabels = () =>
            {
                var c = getSelectedConcept();
                var mode = e.Value("mode");
                DateTime selectedDate;
                if (!DateTime.TryParseExact(dateField.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out selectedDate))
                    selectedDate = suggestedDate;
                var conceptHistory = history.Where(entry => entry.ConceptId == c.Id).ToList();
                var prev = conceptHistory.Where(entry => entry.Date.Date < selectedDate.Date).OrderByDescending(entry => entry.Date).FirstOrDefault();
                var next = conceptHistory.Where(entry => entry.Date.Date > selectedDate.Date).OrderBy(entry => entry.Date).FirstOrDefault();
                var prevQty = prev?.Quantity ?? 0m;
                var maxQty = next?.Quantity ?? c.Quantity;

                if (qtyField != null)
                {
                    if (mode == "Completar al 100 %")
                    {
                        qtyField.Label = "Cantidad final contratada (" + c.Unit + ")";
                        qtyField.Value = c.Quantity.ToString("0.####", CultureInfo.InvariantCulture);
                        qtyField.Help = "Se registrará el total contratado. Se conserva el historial previo.";
                    }
                    else if (mode == "Porcentaje adicional")
                    {
                        var maxPct = c.Quantity > 0 ? Math.Max(0m, decimal.Round((maxQty - prevQty) / c.Quantity * 100m, 4)) : 0m;
                        qtyField.Label = "Porcentaje adicional del corte (%) *";
                        qtyField.Placeholder = maxPct > 0 ? "Ej. " + Math.Min(25m, maxPct).ToString("0.####", CultureInfo.InvariantCulture) : "0";
                        qtyField.Help = "Previo: " + prevQty.ToString("0.####") + " " + c.Unit + " · Máx. disponible: " + maxPct.ToString("0.####") + " %.";
                    }
                    else
                    {
                        qtyField.Label = "Cantidad acumulada (" + c.Unit + ") *";
                        qtyField.Placeholder = "Ej. " + maxQty.ToString("0.####", CultureInfo.InvariantCulture);
                        qtyField.Help = "Contratado: " + c.Quantity.ToString("0.####") + " " + c.Unit + " · Previo: " + prevQty.ToString("0.####") + " · Máx.: " + maxQty.ToString("0.####") + ".";
                    }
                }
            };

            if (conceptField != null) conceptField.PropertyChanged += (_, args) => { if (args.PropertyName == "Value") updateLabels(); };
            if (modeField != null) modeField.PropertyChanged += (_, args) => { if (args.PropertyName == "Value") updateLabels(); };
            if (dateField != null) dateField.PropertyChanged += (_, args) => { if (args.PropertyName == "Value") updateLabels(); };
            updateLabels();

            Func<ProgressEntry> read = () =>
            {
                var c = getSelectedConcept();

                DateTime date;
                if (!DateTime.TryParseExact(e.Value("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw new ArgumentException("Selecciona una fecha de corte válida.");

                if (date.Year < 1900 || date.Year > 2100)
                    throw new ArgumentException("La fecha debe estar entre 1900 y 2100.");

                var rawQty = e.Value("quantity").Trim();
                if (e.Value("mode") == "Completar al 100 %" && rawQty != c.Quantity.ToString("0.####", CultureInfo.InvariantCulture))
                    throw new ArgumentException("Para completar el concepto usa la cantidad contratada o cambia el modo de captura.");
                var isPercent = e.Value("mode") == "Porcentaje adicional";
                if (string.IsNullOrEmpty(rawQty))
                    throw new ArgumentException(isPercent ? "Indica el porcentaje adicional del corte." : "Indica la cantidad acumulada ejecutada.");

                if (rawQty.Contains(",") || rawQty.IndexOfAny(new[] { 'e', 'E', ' ', '\t' }) >= 0)
                    throw new ArgumentException("Revisa la cantidad: usa punto decimal, sin comas ni espacios.");

                decimal value;
                if (!decimal.TryParse(rawQty, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
                    throw new ArgumentException("Escribe una cantidad numérica válida con punto decimal.");

                if (isPercent)
                {
                    if (value <= 0 || value > 100 || decimal.Round(value, 4) != value)
                        throw new ArgumentException("El porcentaje adicional debe ser mayor a 0 y máximo 100 %, con hasta 4 decimales.");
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
                    throw new ArgumentException("La cantidad acumulada (" + value.ToString("0.####") + ") supera lo contratado (" + c.Quantity.ToString("0.####") + " " + c.Unit + ").");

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
