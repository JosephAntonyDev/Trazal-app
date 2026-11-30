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
    /// de "Agregar concepto" y "Editar concepto".
    /// Cumple con el contrato del backend:
    /// - Datos pedidos al usuario: code (máx 40), description (máx 500), unit (máx 30), quantity (> 0, máx 4 decimales), unitPrice (>= 0, máx 4 decimales).
    /// - Datos por defecto / generados por el sistema (NO pedidos): id (32 caracteres hexadecimales), workId, presupuesto calculado (quantity * unitPrice).
    /// - Sin exponentes ni separadores de miles.
    /// - Máximo 2,000 conceptos por obra.
    /// </summary>
    public sealed partial class ShellViewModel
    {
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

        /// <summary>
        /// Valida y analiza un número decimal en texto sin permitir exponentes ni separadores de miles.
        /// </summary>
        private static decimal ParseDecimalContract(string text, string label, int maxDecimals, bool allowZero)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("El campo " + label + " es obligatorio.");

            var trimmed = text.Trim();

            // Regla del contrato: No se aceptan exponentes ni separadores de miles
            if (trimmed.Contains(",") || trimmed.IndexOfAny(new[] { 'e', 'E', ' ', '\t' }) >= 0)
                throw new ArgumentException("Revisa " + label + ". Usa punto decimal, sin separadores de miles ni exponentes (ej. 25.50).");

            decimal result;
            if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
                throw new ArgumentException("Revisa " + label + ". Debe ser un número decimal válido.");

            if (allowZero)
            {
                if (result < 0) throw new ArgumentException(label + " no puede ser negativo.");
            }
            else
            {
                if (result <= 0) throw new ArgumentException(label + " debe ser mayor a cero.");
            }

            if (result > 100000000m)
                throw new ArgumentException(label + " no puede exceder 100 millones.");

            if (decimal.Round(result, maxDecimals) != result)
                throw new ArgumentException(label + " acepta como máximo " + maxDecimals + " decimales.");

            return result;
        }

        /// <summary>
        /// Abre la modal "Agregar concepto" solicitando únicamente los campos de captura al usuario.
        /// </summary>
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

            // Limitación del contrato: Máximo 2,000 conceptos
            if (existingConcepts.Count >= 2000)
            {
                Status = "Esta obra ya alcanzó el límite máximo de 2,000 conceptos.";
                return;
            }

            var workTitles = works.Select(w => w.Title).ToArray();
            var e = new Editor
            {
                Title = "Agregar concepto",
                Help = "Captura los datos del concepto presupuestal. El precio unitario es sin IVA y los importes totales son calculados automáticamente."
            };

            // Si hay múltiples obras, permite seleccionar la obra
            if (works.Count > 1)
            {
                e.Add("obra", "Obra *", targetWork.Title, choices: workTitles, placeholder: "Selecciona una obra");
            }

            // Campos pedidos al usuario según contrato
            e.Add("code",        "Clave / partida *",     "", max: 40,  placeholder: "Ej. 0001");
            e.Add("description", "Descripción *",        "", max: 500, placeholder: "Ej. Construcción de banqueta");
            e.Add("unit",        "Unidad de medida *",    "", max: 30,  placeholder: "Ej. m², m³, kg, pieza");
            e.Add("quantity",    "Cantidad contratada *", "", "Máximo cuatro decimales. Usa punto decimal.", 20, placeholder: "Ej. 100");
            e.Add("price",       "Precio unitario *",     "", "Precio unitario sin IVA. Hasta cuatro decimales. Usa punto decimal.", 20, placeholder: "Ej. 25.50");

            Func<Work> getWork = () =>
            {
                if (works.Count > 1)
                {
                    var title = e.Value("obra");
                    return works.FirstOrDefault(w => w.Title == title) ?? targetWork;
                }
                return targetWork;
            };

            Func<Concept> read = () =>
            {
                var w = getWork();
                var currentConcepts = store.GetConcepts(w.Id);
                if (currentConcepts.Count >= 2000)
                    throw new ArgumentException("No se pueden registrar más de 2,000 conceptos en esta obra.");

                var code = e.Value("code").Trim();
                if (string.IsNullOrEmpty(code)) throw new ArgumentException("La clave o número de partida es obligatoria.");
                if (code.Length > 40) throw new ArgumentException("La clave admite hasta 40 caracteres.");

                var desc = e.Value("description").Trim();
                if (string.IsNullOrEmpty(desc)) throw new ArgumentException("La descripción del concepto es obligatoria.");
                if (desc.Length > 500) throw new ArgumentException("La descripción admite hasta 500 caracteres.");

                var unit = e.Value("unit").Trim();
                if (string.IsNullOrEmpty(unit)) throw new ArgumentException("La unidad de medida es obligatoria.");
                if (unit.Length > 30) throw new ArgumentException("La unidad admite hasta 30 caracteres.");

                var qty = ParseDecimalContract(e.Value("quantity"), "la cantidad contratada", 4, false);
                var price = ParseDecimalContract(e.Value("price"), "el precio unitario", 4, true);

                return new Concept
                {
                    // id: 32 caracteres hexadecimales generado por el sistema
                    Id = Guid.NewGuid().ToString("N"),
                    WorkId = w.Id,
                    Code = code,
                    Description = desc,
                    Unit = unit,
                    Quantity = qty,
                    UnitPrice = price
                };
            };

            e.Configure(
                () => read().Validate(),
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

        /// <summary>
        /// Abre la modal "Editar concepto" precargada con los valores del concepto.
        /// </summary>
        public void BudgetEditConcept(BudgetViewModel budget, Work work, Concept existing)
        {
            var e = new Editor
            {
                Title = "Editar concepto",
                Help = "Modifica los datos contractuales del concepto. Los importes totales se recalculan automáticamente."
            };

            e.Add("code",        "Clave / partida *",     existing.Code,                                                  max: 40,  placeholder: "Ej. 0001");
            e.Add("description", "Descripción *",        existing.Description,                                           max: 500, placeholder: "Ej. Construcción de banqueta");
            e.Add("unit",        "Unidad de medida *",    existing.Unit,                                                  max: 30,  placeholder: "Ej. m²");
            e.Add("quantity",    "Cantidad contratada *", existing.Quantity.ToString("0.####", CultureInfo.InvariantCulture),  "Hasta cuatro decimales. Usa punto decimal.", 20, placeholder: "Ej. 100");
            e.Add("price",       "Precio unitario *",     existing.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture), "Precio unitario sin IVA. Hasta cuatro decimales. Usa punto decimal.", 20, placeholder: "Ej. 25.50");

            Func<Concept> read = () =>
            {
                var code = e.Value("code").Trim();
                if (string.IsNullOrEmpty(code)) throw new ArgumentException("La clave o número de partida es obligatoria.");
                if (code.Length > 40) throw new ArgumentException("La clave admite hasta 40 caracteres.");

                var desc = e.Value("description").Trim();
                if (string.IsNullOrEmpty(desc)) throw new ArgumentException("La descripción del concepto es obligatoria.");
                if (desc.Length > 500) throw new ArgumentException("La descripción admite hasta 500 caracteres.");

                var unit = e.Value("unit").Trim();
                if (string.IsNullOrEmpty(unit)) throw new ArgumentException("La unidad de medida es obligatoria.");
                if (unit.Length > 30) throw new ArgumentException("La unidad admite hasta 30 caracteres.");

                var qty = ParseDecimalContract(e.Value("quantity"), "la cantidad contratada", 4, false);
                var price = ParseDecimalContract(e.Value("price"), "el precio unitario", 4, true);

                return new Concept
                {
                    Id = existing.Id,
                    WorkId = work.Id,
                    Code = code,
                    Description = desc,
                    Unit = unit,
                    Quantity = qty,
                    UnitPrice = price
                };
            };

            e.Configure(
                () => read().Validate(),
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
