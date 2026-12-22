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
        public const string LegacyFieldOffice = "Gastos de oficina de campo";
        public const string BondsRubric = "Seguros y fianzas";
        public const string BondNonCompliance = "Penalización por incumplimiento";
        public static readonly string[] BondTypes =
        {
            "Fianza de anticipo",
            "Fianza de cumplimiento",
            "Endoso y vicios ocultos",
            BondNonCompliance,
            "Seguros generales"
        };

        private static readonly string[] Direct = { "Materiales", "Mano de obra", "Maquinaria", "Equipo y herramienta menor", "Subcontratos" };
        private static readonly string[] Items = { "Honorarios, sueldos y prestaciones", "Depreciación, mantenimiento y rentas",
            "Servicios", "Gastos de oficina", BondsRubric };
        private static readonly string[] OverheadWithBonds = Items
            .Concat(BondTypes.Select(b => BondsRubric + " · " + b))
            .ToArray();

        public static readonly string[] Categories = Legacy.Concat(Direct)
            .Concat(OverheadWithBonds.Select(x => "Central · " + x))
            .Concat(OverheadWithBonds.Concat(new[] { "Trabajos previos y auxiliares" }).Select(x => "Campo · " + x))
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
            if (category == LegacyFieldOffice || category?.StartsWith("Campo · ", StringComparison.Ordinal) == true) return FieldCost;
            return Unclassified;
        }

        public string Group => Classify(Category);
        public static string[] CategoriesFor(string group) => Categories.Where(c => Classify(c) == group).ToArray();

        public static string[] RubricsFor(string group)
        {
            if (group == DirectCost) return Direct.ToArray();
            if (group == CentralCost) return Items.ToArray();
            if (group == FieldCost) return Items.Concat(new[] { "Trabajos previos y auxiliares" }).ToArray();
            if (group == Unclassified) return Legacy.Where(c => Classify(c) == Unclassified).ToArray();
            return new string[0];
        }

        public static string RubricOf(string category)
        {
            if (string.IsNullOrEmpty(category)) return "";
            if (category == LegacyFieldOffice) return "Gastos de oficina";
            if (category.StartsWith("Central · ", StringComparison.Ordinal)) return category.Substring("Central · ".Length);
            if (category.StartsWith("Campo · ", StringComparison.Ordinal)) return category.Substring("Campo · ".Length);
            return category;
        }

        public static string BaseRubricOf(string category)
        {
            var rubric = RubricOf(category);
            if (rubric.StartsWith(BondsRubric + " · ", StringComparison.Ordinal)) return BondsRubric;
            return rubric;
        }

        public static string BondTypeOf(string category)
        {
            var rubric = RubricOf(category);
            var prefix = BondsRubric + " · ";
            return rubric.StartsWith(prefix, StringComparison.Ordinal) ? rubric.Substring(prefix.Length) : "";
        }

        public static string ComposeCategory(string group, string baseRubric, string bondType = null)
        {
            if (!Classifications.Contains(group))
                throw new ArgumentException("Elige la clasificación del gasto.");
            var validRubrics = RubricsFor(group);
            if (string.IsNullOrWhiteSpace(baseRubric) || !validRubrics.Contains(baseRubric))
                throw new ArgumentException("Selecciona un rubro de la clasificación elegida.");

            if (group == DirectCost || group == Unclassified)
                return baseRubric;

            var prefix = group == CentralCost ? "Central · " : "Campo · ";
            if (baseRubric == BondsRubric)
            {
                if (string.IsNullOrWhiteSpace(bondType) || !BondTypes.Contains(bondType))
                    throw new ArgumentException("Selecciona el tipo de seguro o fianza.");
                return prefix + BondsRubric + " · " + bondType;
            }
            return prefix + baseRubric;
        }

        /// <summary>Categoría a partir de su clasificación y su rubro, como aparecen en los reportes. Null si no existe.</summary>
        public static string FindCategory(string group, string rubric)
            => Categories.Where(c => Classify(c) == group && RubricOf(c) == rubric).OrderBy(c => c == LegacyFieldOffice).FirstOrDefault();

        public string Rubric => RubricOf(Category);
        public string BaseRubric => BaseRubricOf(Category);
        public string BondType => BondTypeOf(Category);
    }

    public sealed class OperatingStatement
    {
        public decimal RecognizedSales { get; internal set; }
        public decimal DirectCost { get; internal set; }
        public decimal GrossProfit => RecognizedSales - DirectCost;
        public decimal? GrossMarginPercent => RecognizedSales > 0m ? (decimal?)(GrossProfit / RecognizedSales * 100m) : null;
        public decimal CentralOverhead { get; internal set; }
        public decimal FieldOverhead { get; internal set; }
        public decimal OperatingExpenses => CentralOverhead + FieldOverhead;
        public decimal UnclassifiedCosts { get; internal set; }
        public decimal BondPenalties { get; internal set; }
        public decimal OperatingResult => GrossProfit - OperatingExpenses - UnclassifiedCosts;
        public decimal? OperatingMarginPercent => RecognizedSales > 0m ? (decimal?)(OperatingResult / RecognizedSales * 100m) : null;
    }

    public sealed class CashFlow
    {
        public decimal CollectedBase { get; }
        public decimal CollectedTax { get; }
        public decimal Collected { get; }
        public decimal PaidBase { get; }
        public decimal PaidTax { get; }
        public decimal Paid { get; }
        public decimal NetBase => CollectedBase - PaidBase;
        public decimal NetTax => CollectedTax - PaidTax;
        public decimal Net => Collected - Paid;
        public decimal Direct { get; }
        public decimal Central { get; }
        public decimal Field { get; }
        public decimal OperatingExpenses => Central + Field;
        public decimal Pending { get; }
        public decimal BondPenalties { get; }

        public OperatingStatement BuildStatement(decimal recognizedSales)
        {
            if (recognizedSales < 0m || recognizedSales > 100000000000000000000m || Budget.Round(recognizedSales) != recognizedSales)
                throw new ArgumentException("Indica ventas sin IVA con hasta dos decimales.");
            return new OperatingStatement
            {
                RecognizedSales = recognizedSales,
                DirectCost = Direct,
                CentralOverhead = Central,
                FieldOverhead = Field,
                UnclassifiedCosts = Pending,
                BondPenalties = BondPenalties
            };
        }

        public decimal OperatingResult(decimal recognizedSales) => BuildStatement(recognizedSales).OperatingResult;

        public CashFlow(System.Collections.Generic.IEnumerable<Income> incomes, System.Collections.Generic.IEnumerable<Expense> costs)
        {
            var receipts = incomes.ToList();
            CollectedBase = receipts.Sum(i => i.Amount);
            CollectedTax = receipts.Sum(i => i.Tax);
            Collected = receipts.Sum(i => i.Total);
            var entries = costs.ToList();
            PaidBase = entries.Sum(e => e.Amount);
            PaidTax = entries.Sum(e => e.Tax);
            Paid = entries.Sum(e => e.Total);
            Direct = entries.Where(e => e.Group == Expense.DirectCost).Sum(e => e.Amount);
            Central = entries.Where(e => e.Group == Expense.CentralCost).Sum(e => e.Amount);
            Field = entries.Where(e => e.Group == Expense.FieldCost).Sum(e => e.Amount);
            Pending = PaidBase - Direct - Central - Field;
            BondPenalties = entries.Where(e => Expense.BondTypeOf(e.Category) == Expense.BondNonCompliance).Sum(e => e.Amount);
        }
    }
}
