using System;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop
{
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

            if (!store.IsFrozen(work.Id))
            {
                Status = "Primero fija el programa de obra antes de registrar avances reales.";
                return;
            }

            var conceptChoices = concepts.Select(c => c.Code + " · " + c.Description).ToArray();
            var defaultChoice = specificConcept != null 
                ? (specificConcept.Code + " · " + specificConcept.Description) 
                : conceptChoices[0];

            var history = store.GetProgress(work.Id);

            var e = new Editor
            {
                Title = "Capturar avance",
                Help = "Captura lo ejecutado acumulado hasta la fecha, no solo lo realizado ese día. Puede ser cantidad o porcentaje. No modifica el programa original."
            };

            e.Add("concept", "Concepto *", defaultChoice, choices: conceptChoices, placeholder: "Selecciona el concepto");
            e.Add("date", "Fecha de medición *", (vm.CutDate ?? DateTime.Today).ToString("yyyy-MM-dd"));
            e.Add("mode", "Capturar como *", "Cantidad acumulada", choices: new[] { "Cantidad acumulada", "Porcentaje acumulado" });

            Func<Concept> getSelectedConcept = () =>
            {
                var val = e.Value("concept");
                return concepts.FirstOrDefault(c => (c.Code + " · " + c.Description) == val) ?? concepts[0];
            };

            var curConcept = getSelectedConcept();
            e.Add("quantity", "Cantidad acumulada (" + curConcept.Unit + ") *", "", 
                "Contratado: " + curConcept.Quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + curConcept.Unit + ". Máximo: 100 %.", 
                24, placeholder: "Ej. 24");
            e.Add("note", "Observación (opcional)", max: 500, placeholder: "Ej. Medición verificada en sitio");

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
                        qtyField.Help = "Contratado: " + c.Quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + c.Unit + " (equivale al 100 %).";
                    }
                    else
                    {
                        qtyField.Label = "Cantidad acumulada (" + c.Unit + ") *";
                        qtyField.Help = "Contratado: " + c.Quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + c.Unit + ". Máximo: 100 %.";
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

                var value = Parse(e.Value("quantity"), "el acumulado");
                if (e.Value("mode") == "Porcentaje acumulado")
                {
                    if (value <= 0 || value > 100 || decimal.Round(value, 4) != value)
                        throw new ArgumentException("El porcentaje debe ser mayor a 0 y como máximo 100, con hasta cuatro decimales.");
                    value = c.Quantity * value / 100m;
                }

                var p = new ProgressEntry
                {
                    ConceptId = c.Id,
                    Date = date,
                    Quantity = value,
                    Note = e.Value("note")
                };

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
                        ? "Concepto completado: 100 %." 
                        : "Avance guardado correctamente.";
                },
                () => Dialog = null,
                false
            );

            Dialog = e;
        }
    }
}
