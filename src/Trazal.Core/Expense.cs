using System;
using System.Linq;

namespace Trazal.Core
{
    public abstract class Movement
    {
        public abstract string[] AllowedCategories { get; }
        // Las claves históricas siguen siendo válidas al restaurar obras.
        internal static readonly string[] Legacy = { "Materiales", "Mano de obra", "Maquinaria", "Subcontratos", "Servicios", "Gastos de oficina", "Gastos de oficina de campo", "Depreciación, mantenimiento y rentas", "Indirectos", "Otros gastos" };
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string WorkId { get; set; }
        public DateTime Date { get; set; } = DateTime.Today;
        public string Category { get; set; }
        public string Description { get; set; }
        public decimal Amount { get; set; }
        public decimal Vat { get; set; }
        public decimal Tax => Budget.Round(Amount * Vat / 100m);
        public decimal Total => Amount + Tax;
        public void Validate()
        {
            Rules.Required(WorkId, "Obra", 32);
            Rules.Required(Description, "Descripción", 500);
            if (!AllowedCategories.Contains(Category)) throw new ArgumentException("Selecciona una categoría.");
            if (Date.Year < 1900 || Date.Year > 2100) throw new ArgumentException("La fecha debe estar entre 1900 y 2100.");
            if (Amount <= 0 || Amount > 1000000000000m || Budget.Round(Amount) != Amount) throw new ArgumentException("Indica un importe positivo con hasta dos decimales.");
            if (Vat < 0 || Vat > 100 || Budget.Round(Vat) != Vat) throw new ArgumentException("El IVA debe estar entre 0 y 100, con hasta dos decimales.");
        }
    }

    public sealed class Income : Movement
    {
        public static readonly string[] Categories = { "Anticipo", "Estimación cobrada" };
        public override string[] AllowedCategories => Categories;
    }

    public sealed class Expense : Movement
    {
        private static readonly string[] Direct = { "Materiales", "Mano de obra", "Maquinaria", "Equipo y herramienta menor" };
        private static readonly string[] Items = { "Honorarios, sueldos y prestaciones", "Depreciación, mantenimiento y rentas",
            "Servicios", "Gastos de oficina", "Seguros y fianzas" };
        public static readonly string[] Categories = Legacy.Concat(Direct)
            .Concat(Items.Select(x => "Central · " + x))
            .Concat(Items.Concat(new[] { "Trabajos previos y auxiliares" }).Select(x => "Campo · " + x))
            .Distinct().ToArray();
        public static bool IsLegacy(string category) => Legacy.Contains(category);
        public override string[] AllowedCategories => Categories;
        public const string DirectCost = "Costo directo";
        public const string CentralCost = "Indirecto · Oficina central";
        public const string FieldCost = "Indirecto · Oficina de campo";
        public const string Unclassified = "Por clasificar";
        public static readonly string[] Classifications = { DirectCost, CentralCost, FieldCost, Unclassified };

        public static string Classify(string category)
        {
            if (Direct.Contains(category)) return DirectCost;
            if (category?.StartsWith("Central · ", StringComparison.Ordinal) == true) return CentralCost;
            if (category?.StartsWith("Campo · ", StringComparison.Ordinal) == true) return FieldCost;
            return Unclassified;
        }

        public string Group => Classify(Category);
        public static string[] CategoriesFor(string group) => Categories.Where(c => Classify(c) == group).ToArray();
        public static string RubricOf(string category)
        {
            var separator = category.IndexOf(" · ", StringComparison.Ordinal);
            return separator < 0 ? category : category.Substring(separator + 3);
        }
        public string Rubric => RubricOf(Category);
    }

    public sealed class CashFlow
    {
        public decimal Collected { get; }
        public decimal Paid { get; }
        public decimal Net => Collected - Paid;
        public decimal Direct { get; }
        public decimal OperatingResult(decimal recognizedSales)
        {
            if (recognizedSales < 0m || recognizedSales > 100000000000000000000m || Budget.Round(recognizedSales) != recognizedSales)
                throw new ArgumentException("Indica ventas sin IVA con hasta dos decimales.");
            return recognizedSales - Direct - Central - Field - Pending;
        }
        public decimal Central { get; }
        public decimal Field { get; }
        public decimal Pending { get; }
        public CashFlow(System.Collections.Generic.IEnumerable<Income> incomes, System.Collections.Generic.IEnumerable<Expense> costs)
        {
            Collected = incomes.Sum(i => i.Total);
            var entries = costs.ToList();
            Paid = entries.Sum(e => e.Total);
            Direct = entries.Where(e => e.Group == Expense.DirectCost).Sum(e => e.Amount);
            Central = entries.Where(e => e.Group == Expense.CentralCost).Sum(e => e.Amount);
            Field = entries.Where(e => e.Group == Expense.FieldCost).Sum(e => e.Amount);
            Pending = entries.Sum(e => e.Amount) - Direct - Central - Field;
        }
    }
}
