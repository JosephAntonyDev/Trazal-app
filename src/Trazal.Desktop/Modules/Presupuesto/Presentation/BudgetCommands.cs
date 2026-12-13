using System;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Desktop.Modules.Presupuesto.Presentation;

namespace Trazal.Desktop
{
    /// <summary>
    /// Extensión parcial de ShellViewModel para el módulo Presupuesto y sus modales
    /// de "Agregar concepto" y "Editar concepto" (contrato schemaVersion 2).
    /// - Datos pedidos al usuario: code (máx 40), description (máx 500), unit (máx 30),
    ///   quantity (> 0, máx 4 decimales), unitPrice (>= 0, máx 4 decimales),
    ///   plannedStartDate y plannedEndDate (dentro del rango de la obra).
    /// - Datos por defecto / generados por el sistema (NO pedidos): id (32 hex), workId, presupuesto calculado.
    /// </summary>
    public sealed partial class ShellViewModel
    {
        private static void SetConceptDateRange(Editor editor, Work work)
        {
            foreach (var field in editor.Fields.Where(item => item.Key == "start" || item.Key == "end"))
            {
                field.DateMinimum = work.StartDate;
                field.DateMaximum = work.EndDate;
            }
            var endField = editor.Fields.FirstOrDefault(item => item.Key == "end");
            if (endField != null)
                endField.Help = "Periodo de la obra: " + work.StartDate.ToString("dd/MM/yyyy") + " – " + work.EndDate.ToString("dd/MM/yyyy") + ".";
        }

        public ICommand ShowBudget { get; private set; }
        public bool IsBudgetSection => Page is BudgetViewModel;

        internal void ConfigureBudget()
        {
            ShowBudget = new ActionCommand(_ => Safe(OpenBudget));
        }

        private void OpenBudget()
        {
            Page = new BudgetViewModel(this, store);
            Location = "Presupuesto";
        }

        private static decimal ParseDecimalContract(string text, string label, int maxDecimals, bool allowZero)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Indica " + label + " para continuar.");

            var trimmed = text.Trim();
            if (trimmed.Contains(",") || trimmed.IndexOfAny(new[] { 'e', 'E', ' ', '\t' }) >= 0)
                throw new ArgumentException("Revisa " + label + ": usa punto decimal, sin comas ni espacios.");

            decimal result;
            if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
                throw new ArgumentException("Revisa " + label + ": escribe un número decimal válido.");

            if (allowZero)
            {
                if (result < 0) throw new ArgumentException("Revisa " + label + ": no puede ser negativo.");
            }
            else
            {
                if (result <= 0) throw new ArgumentException("Indica un valor mayor a cero en " + label + ".");
            }

            if (result > 100000000m)
                throw new ArgumentException("Revisa " + label + ": no puede exceder 100 millones.");

            if (decimal.Round(result, maxDecimals) != result)
                throw new ArgumentException("Usa como máximo " + maxDecimals + " decimales en " + label + ".");

            return result;
        }

        private static void WireConceptAmountPreview(Field qtyField, Field priceField)
        {
            Action update = () =>
            {
                decimal q, p;
                if (decimal.TryParse(qtyField.Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out q) && q > 0 &&
                    decimal.TryParse(priceField.Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out p) && p >= 0)
                    priceField.Help = "Sin IVA · Importe calculado: " + Money(Budget.Round(q * p));
                else
                    priceField.Help = "Sin IVA · hasta 4 decimales (puede ser 0).";
            };
            qtyField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) update(); };
            priceField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) update(); };
            update();
        }

        public void BudgetAddConcept(BudgetViewModel budget)
        {
            var works = store.GetWorks();
            if (works.Count == 0)
            {
                Status = "Crea al menos una obra antes de agregar conceptos al presupuesto.";
                return;
            }

            var targetWork = works.FirstOrDefault(w => w.Title == budget.WorkFilter) ?? works[0];
            var existingConcepts = store.GetConcepts(targetWork.Id);

            if (existingConcepts.Count >= 2000)
            {
                Status = "Esta obra ya alcanzó el límite máximo de 2,000 conceptos.";
                return;
            }

            var workTitles = works.Select(w => w.Title).ToArray();
            var e = new Editor
            {
                Section = "TRAZAL / PRESUPUESTO",
                Title = "Agregar concepto",
                Help = "Captura el concepto y sus fechas planeadas dentro del rango de la obra. El precio unitario es sin IVA y los importes se calculan automáticamente."
            };

            if (works.Count > 1)
            {
                e.Add("obra", "Obra *", targetWork.Title, choices: workTitles, placeholder: "Selecciona una obra");
            }

            e.Add("code",        "Clave / partida *",     "", help: "Única dentro de la obra seleccionada.", max: 40, placeholder: "Ej. PRE-001");
            e.Add("description", "Descripción *",         "", max: 500, placeholder: "Describe el trabajo, materiales y alcances...", isMultiline: true);
            e.Add("unit",        "Unidad de medida *",    "", max: 30, placeholder: "Ej. m², m³, ml, pza, kg, lote");
            var qtyField = e.Add("quantity", "Cantidad contratada *", "", help: "Mayor a 0 · hasta 4 decimales.", max: 20, placeholder: "Ej. 100");
            var priceField = e.Add("price", "Precio unitario sin IVA (MXN) *", "",
                help: "Sin IVA · hasta 4 decimales (puede ser 0).",
                max: 20,
                placeholder: "Ej. 250.00",
                detailHelp: "Captura el precio unitario antes de IVA usando punto decimal (hasta 4 decimales). El importe del concepto (Cantidad × Precio) se redondea a centavos.");
            e.Add("start",       "Inicio planeado *",     targetWork.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            e.Add("end",         "Término planeado *",    targetWork.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            SetConceptDateRange(e, targetWork);
            WireConceptAmountPreview(qtyField, priceField);

            Func<Work> getWork = () =>
            {
                if (works.Count > 1)
                {
                    var title = e.Value("obra");
                    return works.FirstOrDefault(w => w.Title == title) ?? targetWork;
                }
                return targetWork;
            };

            var obraField = e.Fields.FirstOrDefault(f => f.Key == "obra");
            if (obraField != null)
            {
                obraField.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != "Value") return;
                    var w = getWork();
                    SetConceptDateRange(e, w);
                    var sf = e.Fields.FirstOrDefault(f => f.Key == "start");
                    var ef = e.Fields.FirstOrDefault(f => f.Key == "end");
                    if (sf != null) sf.Value = w.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (ef != null) ef.Value = w.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                };
            }

            Func<Concept> read = () =>
            {
                var w = getWork();
                if (store.IsFrozen(w.Id))
                    throw new ArgumentException("El programa de «" + w.Title + "» ya está fijado y su catálogo está protegido.");
                var currentConcepts = store.GetConcepts(w.Id);
                if (currentConcepts.Count >= 2000)
                    throw new ArgumentException("No se pueden registrar más de 2,000 conceptos en esta obra.");

                var code = e.Value("code").Trim();
                if (string.IsNullOrEmpty(code)) throw new ArgumentException("Escribe la clave o partida del concepto.");
                if (code.Length > 40) throw new ArgumentException("La clave admite hasta 40 caracteres.");
                if (currentConcepts.Any(item => string.Equals(item.Code.Trim(), code, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("La clave «" + code + "» ya existe en esta obra.");

                var desc = e.Value("description").Trim();
                if (string.IsNullOrEmpty(desc)) throw new ArgumentException("Escribe la descripción del concepto.");
                if (desc.Length > 500) throw new ArgumentException("La descripción admite hasta 500 caracteres.");

                var unit = e.Value("unit").Trim();
                if (string.IsNullOrEmpty(unit)) throw new ArgumentException("Indica la unidad de medida (ej. m², ml, pza).");
                if (unit.Length > 30) throw new ArgumentException("La unidad admite hasta 30 caracteres.");

                var qty = ParseDecimalContract(e.Value("quantity"), "la cantidad contratada", 4, false);
                var price = ParseDecimalContract(e.Value("price"), "el precio unitario", 4, true);
                var pStart = ReadDate(e, "start");
                var pEnd = ReadDate(e, "end");

                var concept = new Concept
                {
                    Id = Guid.NewGuid().ToString("N"),
                    WorkId = w.Id,
                    Code = code,
                    Description = desc,
                    Unit = unit,
                    Quantity = qty,
                    UnitPrice = price,
                    PlannedStartDate = pStart,
                    PlannedEndDate = pEnd
                };
                concept.Validate();
                Rules.ValidateConceptRange(w, concept);
                return concept;
            };

            e.Configure(
                () => read(),
                () =>
                {
                    var concept = read();
                    store.SaveConcept(concept);
                    Dialog = null;
                    budget.Reload();
                    Status = "Concepto guardado en el presupuesto.";
                },
                () => Dialog = null,
                false);

            Dialog = e;
        }

        public void BudgetEditConcept(BudgetViewModel budget, Work work, Concept existing)
        {
            if (store.IsFrozen(work.Id))
            {
                Status = "El programa de esta obra ya está fijado y el catálogo está protegido.";
                return;
            }
            var existingCodes = new System.Collections.Generic.HashSet<string>(
                store.GetConcepts(work.Id).Where(item => item.Id != existing.Id).Select(item => item.Code.Trim()),
                StringComparer.OrdinalIgnoreCase);

            var e = new Editor
            {
                Section = "TRAZAL / PRESUPUESTO",
                Title = "Editar concepto",
                Help = "Modifica los datos contractuales del concepto. Las fechas planeadas deben quedar dentro del rango de la obra (" + work.StartDate.ToString("dd/MM/yyyy") + " – " + work.EndDate.ToString("dd/MM/yyyy") + ")."
            };

            e.Add("code",        "Clave / partida *",     existing.Code, help: "Única dentro de esta obra.", max: 40, placeholder: "Ej. PRE-001");
            e.Add("description", "Descripción *",         existing.Description, max: 500, placeholder: "Describe el trabajo, materiales y alcances...", isMultiline: true);
            e.Add("unit",        "Unidad de medida *",    existing.Unit, max: 30, placeholder: "Ej. m², m³, ml, pza, kg, lote");
            var qtyField = e.Add("quantity", "Cantidad contratada *", existing.Quantity.ToString("0.####", CultureInfo.InvariantCulture), help: "Mayor a 0 · hasta 4 decimales.", max: 20, placeholder: "Ej. 100");
            var priceField = e.Add("price", "Precio unitario sin IVA (MXN) *", existing.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture),
                help: "Sin IVA · hasta 4 decimales (puede ser 0).",
                max: 20,
                placeholder: "Ej. 250.00",
                detailHelp: "Captura el precio unitario antes de IVA usando punto decimal (hasta 4 decimales). El importe del concepto (Cantidad × Precio) se redondea a centavos.");
            e.Add("start",       "Inicio planeado *",     existing.PlannedStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            e.Add("end",         "Término planeado *",    existing.PlannedEndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            SetConceptDateRange(e, work);
            WireConceptAmountPreview(qtyField, priceField);

            Func<Concept> read = () =>
            {
                var code = e.Value("code").Trim();
                if (string.IsNullOrEmpty(code)) throw new ArgumentException("Escribe la clave o partida del concepto.");
                if (code.Length > 40) throw new ArgumentException("La clave admite hasta 40 caracteres.");
                if (existingCodes.Contains(code)) throw new ArgumentException("La clave «" + code + "» ya existe en esta obra.");

                var desc = e.Value("description").Trim();
                if (string.IsNullOrEmpty(desc)) throw new ArgumentException("Escribe la descripción del concepto.");
                if (desc.Length > 500) throw new ArgumentException("La descripción admite hasta 500 caracteres.");

                var unit = e.Value("unit").Trim();
                if (string.IsNullOrEmpty(unit)) throw new ArgumentException("Indica la unidad de medida (ej. m², ml, pza).");
                if (unit.Length > 30) throw new ArgumentException("La unidad admite hasta 30 caracteres.");

                var qty = ParseDecimalContract(e.Value("quantity"), "la cantidad contratada", 4, false);
                var price = ParseDecimalContract(e.Value("price"), "el precio unitario", 4, true);
                var pStart = ReadDate(e, "start");
                var pEnd = ReadDate(e, "end");

                var concept = new Concept
                {
                    Id = existing.Id,
                    WorkId = work.Id,
                    Code = code,
                    Description = desc,
                    Unit = unit,
                    Quantity = qty,
                    UnitPrice = price,
                    PlannedStartDate = pStart,
                    PlannedEndDate = pEnd
                };
                concept.Validate();
                Rules.ValidateConceptRange(work, concept);
                return concept;
            };

            e.Configure(
                () => read(),
                () =>
                {
                    var concept = read();
                    store.SaveConcept(concept);
                    Dialog = null;
                    budget.Reload();
                    Status = "Concepto actualizado en el presupuesto.";
                },
                () => Dialog = null,
                true);

            Dialog = e;
        }
    }
}
