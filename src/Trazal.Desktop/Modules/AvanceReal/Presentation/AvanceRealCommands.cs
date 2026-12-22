using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public ICommand ShowAvanceReal { get; private set; }
        public bool IsAvanceRealSection => Page is AvanceRealViewModel || Page is ProgramViewModel view && view.IsProgress || Page is WorkImportViewModel import && import.Target == ImportTarget.Progress;

        internal void ConfigureAvanceReal()
        {
            ShowAvanceReal = new ActionCommand(_ => Safe(() => OpenAvanceReal()));
        }

        public void OpenAvanceReal(Work work = null, DateTime? cut = null)
        {
            var selected = work ?? CurrentWork;
            var effectiveCut = cut ?? (Page as IWorkPage)?.CurrentCut;
            Page = new AvanceRealViewModel(this, store, selected, effectiveCut);
            Location = "Avance real";
        }

        public void CaptureAvance(AvanceRealViewModel vm, Concept specificConcept = null) => Safe(() =>
            OpenProgressCaptureModal(
                vm.SelectedWork,
                specificConcept,
                vm.CutDate,
                lockConcept: false,
                onSaved: (entry, concept) =>
                {
                    // Solo avanza: con un registro de fecha anterior, retroceder el corte ocultaría los avances más nuevos.
                    if (!(vm.CutDate >= entry.Date)) vm.CutDate = entry.Date;
                    vm.Reload();
                    Status = entry.Quantity == concept.Quantity
                        ? "Concepto completado al 100 %."
                        : "Avance acumulado registrado correctamente.";
                }));

        internal void OpenProgressCaptureModal(Work work, Concept specificConcept, DateTime? preferredCut, bool lockConcept, Action<ProgressEntry, Concept> onSaved)
        {
            if (work == null)
            {
                Status = "Selecciona o crea una obra antes de registrar avances.";
                return;
            }

            var data = store.ReadWorkData(work.Id, WorkParts.Concepts | WorkParts.Plan | WorkParts.Amounts | WorkParts.Progress);
            var concepts = data.Concepts;
            if (concepts.Count == 0)
            {
                Status = "La obra no tiene conceptos registrados en el presupuesto.";
                return;
            }

            if (!data.Frozen)
            {
                Status = "Primero fija el programa de obra (línea base) antes de registrar avances reales.";
                return;
            }

            // De la medición más reciente a la más antigua.
            var history = data.Progress.OrderByDescending(entry => entry.Date).ToLookup(entry => entry.ConceptId);
            if (data.Progress.Count >= 5000)
            {
                Status = "Se ha alcanzado el límite máximo de 5,000 cortes para esta obra.";
                return;
            }

            var availableConcepts = concepts.Where(concept =>
            {
                var latest = history[concept.Id].FirstOrDefault();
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

            var today = DateTime.Today;
            var suggestionStart = work.StartDate.Date <= today ? work.StartDate.Date : today;
            Func<List<ProgressEntry>, DateTime, DateTime> suggestDate = (conceptHistory, preferred) =>
            {
                var target = preferred.Date > today ? today : preferred.Date;
                try
                {
                    return Scheduling.SuggestProgressDate(conceptHistory, target, suggestionStart, today);
                }
                catch (InvalidOperationException)
                {
                    return Scheduling.SuggestProgressDate(conceptHistory, suggestionStart.AddDays(-1), new DateTime(1900, 1, 1), today);
                }
            };

            var targetConcept = specificConcept != null
                ? availableConcepts.First(c => c.Id == specificConcept.Id)
                : availableConcepts[0];

            var e = new Editor
            {
                Section = "TRAZAL / AVANCE REAL",
                Title = lockConcept ? "Registrar avance" : "Capturar avance",
                Help = "La cantidad se captura acumulada hasta la fecha de medición (nunca futura). Si la obra presenta atraso o inicio anticipado, puedes registrar fechas fuera del plazo planeado sin alterar la línea base."
            };

            Field conceptField = null;
            var conceptChoices = availableConcepts.Select(c => c.Code + " · " + c.Description).ToArray();
            if (!lockConcept)
            {
                var defaultChoice = targetConcept.Code + " · " + targetConcept.Description;
                conceptField = e.Add("concept", "Concepto *", defaultChoice, choices: conceptChoices, placeholder: "Selecciona el concepto");
            }

            Func<Concept> getSelectedConcept = () =>
            {
                if (lockConcept || conceptField == null) return targetConcept;
                var val = e.Value("concept");
                return availableConcepts.FirstOrDefault(c => (c.Code + " · " + c.Description) == val) ?? targetConcept;
            };

            DateTime suggestedDate;
            try
            {
                suggestedDate = suggestDate(
                    history[getSelectedConcept().Id].ToList(),
                    preferredCut ?? today);
            }
            catch (InvalidOperationException)
            {
                Status = "No hay otra fecha disponible hasta hoy para registrar un nuevo corte en este concepto.";
                return;
            }

            var dateField = e.Add("date", "Fecha de corte *", suggestedDate.ToFieldDate());
            dateField.DateMaximum = today;
            dateField.Help = "Plazo planeado de la obra: " + work.StartDate.ToString("dd/MM/yyyy") + " – " + work.EndDate.ToString("dd/MM/yyyy")
                + " · Máximo permitido: " + today.ToString("dd/MM/yyyy") + ".";

            var modeField = e.Add("mode", "Modo de captura *", "Cantidad acumulada",
                choices: new[] { "Cantidad acumulada", "Porcentaje adicional", "Completar al 100 %" });

            if (conceptField != null)
            {
                conceptField.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(Field.Value)) return;
                    DateTime currentDate;
                    if (!DateTime.TryParseExact(dateField.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out currentDate))
                        currentDate = preferredCut ?? today;
                    var selectedConcept = getSelectedConcept();
                    var conceptHistory = history[selectedConcept.Id].ToList();
                    if (conceptHistory.Any(entry => entry.Date.Date == currentDate.Date) || currentDate.Date > today)
                    {
                        try
                        {
                            dateField.Value = suggestDate(conceptHistory, currentDate).ToFieldDate();
                        }
                        catch (InvalidOperationException)
                        {
                            Status = "No hay otra fecha disponible hasta hoy para este concepto.";
                        }
                    }
                };
            }

            var curConcept = getSelectedConcept();
            var qtyField = e.Add("quantity", "Cantidad acumulada (" + curConcept.Unit + ") *", "",
                help: "Contratado: " + curConcept.Quantity.ToString("0.####", CultureInfo.InvariantCulture) + " " + curConcept.Unit + ". Máximo: 100 % contratado.",
                max: 24,
                placeholder: "Ej. " + curConcept.Quantity.ToString("0.####", CultureInfo.InvariantCulture),
                detailHelp: "El avance se guarda acumulado a la fecha de corte (hasta 10 decimales; no puede disminuir respecto a un corte anterior ni superar el 100 % contratado o un corte posterior).");
            e.Add("note", "Observación (opcional)", max: 500, placeholder: "Ej. Avance medido y verificado en campo", isMultiline: true);

            Action updateLabels = () =>
            {
                var c = getSelectedConcept();
                var mode = e.Value("mode");
                DateTime selectedDate;
                if (!DateTime.TryParseExact(dateField.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out selectedDate))
                    selectedDate = suggestedDate;
                var prev = history[c.Id].FirstOrDefault(entry => entry.Date.Date < selectedDate.Date);
                var next = history[c.Id].LastOrDefault(entry => entry.Date.Date > selectedDate.Date);
                var prevQty = prev?.Quantity ?? 0m;
                var maxQty = next?.Quantity ?? c.Quantity;

                if (mode == "Completar al 100 %")
                {
                    qtyField.Label = "Cantidad final contratada (" + c.Unit + ")";
                    qtyField.Value = c.Quantity.ToString("0.##########", CultureInfo.InvariantCulture);
                    qtyField.Help = "Se registrará el 100 % contratado. Se conserva el historial previo.";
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
            };

            if (conceptField != null) conceptField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateLabels(); };
            modeField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateLabels(); };
            dateField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateLabels(); };
            updateLabels();

            // Antes de guardar se ve en cuánto quedaría el concepto y qué pedía el programa ese día.
            var amounts = Scheduling.EffectiveAmounts(concepts, data.Plan, data.Amounts).ToLookup(day => day.ConceptId);
            var plan = data.Plan.ToLookup(day => day.ConceptId);
            Func<ProgressEntry> read = null;
            Action updateSummary = () =>
            {
                var c = getSelectedConcept();
                ProgressEntry result = null;
                try { result = read(); } catch (ArgumentException) { /* El formulario ya explica qué falta. */ }
                var date = result?.Date ?? dateField.DateValue ?? suggestedDate;
                var row = new AvanceConceptRow
                {
                    Concept = c, Work = work, Frozen = true, Plan = plan[c.Id].ToList(), Amounts = amounts[c.Id].ToList(),
                    History = history[c.Id].Concat(result == null ? new ProgressEntry[0] : new[] { result }).OrderBy(entry => entry.Date).ToList()
                };
                row.ApplyCut(date.Date);
                e.SummaryText = (lockConcept ? c.Code + " · " + c.Description + "\n" : "")
                    + (result == null ? "Al " + Mx.Day(date) + " lleva " : "Quedará en ") + row.PercentDisplay + " (" + row.QuantityDisplay + "), "
                    + row.ExecutedAmountDisplay + " ejecutados. El programa marca " + Mx.Percent(row.PlannedPercent) + (result == null ? "." : " ese día.");
            };

            read = () =>
            {
                var c = getSelectedConcept();
                var date = ReadDate(e, "date");
                var mode = e.Value("mode");
                var rawQty = e.Value("quantity").Trim();

                decimal value;
                if (mode == "Completar al 100 %")
                {
                    if (rawQty != c.Quantity.ToString("0.##########", CultureInfo.InvariantCulture)
                        && rawQty != c.Quantity.ToString("0.####", CultureInfo.InvariantCulture))
                        throw new ArgumentException("Para completar el concepto usa la cantidad contratada o cambia el modo de captura.");
                    value = c.Quantity;
                }
                else if (mode == "Porcentaje adicional")
                {
                    value = Parse(rawQty, "el porcentaje adicional");
                    if (value <= 0 || value > 100 || decimal.Round(value, 4) != value)
                        throw new ArgumentException("El porcentaje adicional debe ser mayor a 0 y máximo 100 %, con hasta 4 decimales.");
                    var previous = history[c.Id].FirstOrDefault(entry => entry.Date.Date < date.Date);
                    value = (previous?.Quantity ?? 0m) + c.Quantity * value / 100m;
                }
                else
                {
                    value = Parse(rawQty, "la cantidad acumulada");
                    if (decimal.Round(value, 10) != value)
                        throw new ArgumentException("La cantidad acumulada admite como máximo diez decimales.");
                }

                if (value <= 0)
                    throw new ArgumentException("La cantidad acumulada ejecutada debe ser mayor a cero.");
                if (value > c.Quantity)
                    throw new ArgumentException("El acumulado resultante (" + value.ToString("0.####") + " " + c.Unit + ") supera lo contratado (" + c.Quantity.ToString("0.####") + " " + c.Unit + ").");

                var p = new ProgressEntry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ConceptId = c.Id,
                    Date = date,
                    Quantity = value,
                    Note = e.Value("note")?.Trim() ?? ""
                };

                Scheduling.ValidateProgress(c, p, history[c.Id]);
                return p;
            };

            foreach (var field in e.Fields.Where(field => field.Key != "note"))
                field.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateSummary(); };
            updateSummary();

            e.Configure(
                () => read(),
                () =>
                {
                    var p = read();
                    var c = getSelectedConcept();
                    store.AddProgress(work.Id, p);
                    Dialog = null;
                    onSaved?.Invoke(p, c);
                },
                () => Dialog = null,
                false);

            Dialog = e;
        }
    }
}
