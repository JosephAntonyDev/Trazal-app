using System;
using System.Collections.Generic;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    /// <summary>Concepto encontrado en una hoja de Excel, con su reparto por día si la hoja lo trae.</summary>
    public sealed class DetectedConcept
    {
        public int Row { get; internal set; }
        public string Section { get; internal set; } = "";
        /// <summary>Clave tal como viene en Excel; puede repetirse.</summary>
        public string SourceCode { get; internal set; } = "";
        /// <summary>Clave con la que se guardará; única dentro del catálogo.</summary>
        public string Code { get; internal set; } = "";
        public string Description { get; internal set; } = "";
        public string Unit { get; internal set; } = "";
        public decimal Quantity { get; internal set; }
        public decimal UnitPrice { get; internal set; }
        /// <summary>Importe escrito en Excel, antes de redondear el precio unitario.</summary>
        public decimal SourceAmount { get; internal set; }
        public DateTime? Start { get; internal set; }
        public DateTime? End { get; internal set; }
        public string Error { get; internal set; } = "";
        public List<string> Notes { get; } = new List<string>();
        /// <summary>Parte del concepto por fecha: 1 equivale al 100 %.</summary>
        public SortedDictionary<DateTime, decimal> Daily { get; } = new SortedDictionary<DateTime, decimal>();
        public decimal DailyTotal => Daily.Values.Sum();
        public decimal Amount => Budget.Round(Quantity * UnitPrice);

        public Concept ToConcept(string workId, DateTime start, DateTime end) => new Concept
        {
            WorkId = workId, Code = Code, Description = Description, Unit = Unit,
            Quantity = Quantity, UnitPrice = UnitPrice, PlannedStartDate = start, PlannedEndDate = end
        };
    }

    public sealed class DetectedCatalog
    {
        public CatalogSheet Sheet { get; internal set; }
        public int HeaderRow { get; internal set; }
        public List<DetectedConcept> Concepts { get; } = new List<DetectedConcept>();
        public IEnumerable<DetectedConcept> Valid => Concepts.Where(c => c.Error == "");
        public bool HasPrices { get; internal set; }
        public bool HasDays => Concepts.Any(c => c.Daily.Count > 0);
    }

    /// <summary>
    /// Encuentra los conceptos de una hoja sin que el usuario indique filas ni columnas. Ignora encabezados de la
    /// dependencia, títulos de partida, renglones vacíos y totales.
    /// </summary>
    public static class ExcelConcepts
    {
        private sealed class Columns
        {
            public int Row, Code = -1, Description = -1, Unit = -1, Quantity = -1, Price = -1, Amount = -1, Start = -1, End = -1;
            public List<Period> Days = new List<Period>();
            public int Score => new[] { Code, Description, Unit, Quantity, Price, Amount }.Count(c => c >= 0);
            public bool Usable => Description >= 0 && Quantity >= 0 && Score >= 3;
        }
        private struct Period { public int Column; public DateTime First, Last; }

        public static DetectedCatalog Find(CatalogSheet sheet)
        {
            // Se prueban los encabezados más completos y gana el que realmente tenga conceptos debajo.
            var headers = Enumerable.Range(0, sheet.Rows.Count).Select(row => ReadHeader(sheet, row)).Where(h => h != null)
                .OrderByDescending(h => h.Score).ThenBy(h => h.Row).Take(5);
            DetectedCatalog best = null;
            foreach (var header in headers)
            {
                var found = Read(sheet, header);
                if (found.Concepts.Count == 0) continue;
                int valid = found.Valid.Count(), before = best == null ? -1 : best.Valid.Count();
                // A igual número de conceptos gana la lectura con menos renglones inválidos: es la que empieza donde debe.
                if (valid > before || (valid == before && found.Concepts.Count < best.Concepts.Count)) best = found;
            }
            return best;
        }

        private static Columns ReadHeader(CatalogSheet sheet, int row)
        {
            var cells = sheet.Rows[row];
            if (cells.Count(c => !string.IsNullOrWhiteSpace(c)) < 3) return null;
            var days = ReadPeriods(sheet, row);
            // A la derecha del calendario suele haber totales de control que no pertenecen al catálogo.
            var width = days.Count > 0 ? days[0].Column : sheet.Width;
            var names = new string[width];
            for (int c = 0; c < width; c++)
            {
                names[c] = Name(sheet.Cell(row, c));
                // Los encabezados combinados reparten sus títulos en dos renglones.
                if (names[c] == "" && row + 1 < sheet.Rows.Count) names[c] = Name(sheet.Cell(row + 1, c));
            }
            var used = new HashSet<int>();
            Func<string, string, int> take = (exact, starts) =>
            {
                var exactNames = exact.Split('|');
                var prefixes = starts.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                for (int c = 0; c < width; c++)
                {
                    if (names[c] == "" || used.Contains(c) || names[c].Contains("LETRA")) continue;
                    if (!exactNames.Contains(names[c]) && !prefixes.Any(p => names[c].StartsWith(p, StringComparison.Ordinal))) continue;
                    used.Add(c);
                    return c;
                }
                return -1;
            };
            var h = new Columns { Row = row, Days = days };
            h.Quantity = take("CANT|VOL", "CANTIDAD|VOLUMEN");
            if (h.Quantity < 0) return null;
            h.Unit = take("U|UM|UND|UDM|UNID", "UNIDAD");
            h.Code = take("CVE|COD", "CLAVE|CODIGO|NOCONCEPTO|NUMEROCONCEPTO|NUMCONCEPTO");
            h.Price = take("PU", "PRECIOUNIT|PUNIT|COSTOUNIT|PUCON|PUSIN|PRECIO");
            h.Amount = take("TOTAL|MONTO", "IMPORTE|MONTOTOTAL|TOTALSIN");
            h.Start = take("INICIA", "INICIO|FECHAINICI|FECHADEINICI");
            h.End = take("TERMINA|FIN", "TERMINO|FECHATERMIN|FECHADETERMIN|FECHAFIN|FECHADEFIN");
            h.Description = take("", "DESCRIPCION");
            if (h.Description < 0) h.Description = take("", "CONCEPTO|TRABAJO|ACTIVIDAD");
            if (h.Code < 0) h.Code = take("CONCEPTO", "");
            if (h.Code < 0) h.Code = take("NO|NUM|NUMERO|ITEM|PARTIDA|ID", "");
            return h.Usable ? h : null;
        }

        private static string Name(string cell) => cell.Length > 80 ? "" : ExcelCatalog.Normalize(cell);

        // Columnas con fecha del calendario. Si van por semana o por mes, cada una abarca hasta la siguiente.
        private static List<Period> ReadPeriods(CatalogSheet sheet, int row)
        {
            var best = new List<Period>();
            for (int r = Math.Max(0, row - 1); r <= Math.Min(sheet.Rows.Count - 1, row + 1); r++)
            {
                var found = new List<Period>();
                for (int c = 0; c < sheet.Width; c++)
                {
                    DateTime date;
                    if (!ExcelReading.TryDate(sheet.Cell(r, c), out date)) continue;
                    if (found.Count > 0 && date <= found[found.Count - 1].First) { if (found.Count > 1) break; found.Clear(); }
                    found.Add(new Period { Column = c, First = date, Last = date });
                }
                if (found.Count > best.Count) best = found;
            }
            // Dos fechas sueltas son el inicio y el término de un renglón, no un calendario.
            if (best.Count < 3) return new List<Period>();
            var gaps = best.Skip(1).Select((p, i) => (p.First - best[i].First).Days).OrderBy(g => g).ToList();
            var gap = gaps[gaps.Count / 2];
            if (gap < 5) return best;
            return best.Select((p, i) => new Period
            {
                Column = p.Column, First = p.First,
                Last = i + 1 < best.Count ? best[i + 1].First.AddDays(-1) : gap >= 28 ? p.First.AddMonths(1).AddDays(-1) : p.First.AddDays(gap - 1)
            }).ToList();
        }

        private static DetectedCatalog Read(CatalogSheet sheet, Columns h)
        {
            var catalog = new DetectedCatalog { Sheet = sheet, HeaderRow = h.Row + 1 };
            var section = "";
            for (int r = h.Row + 1; r < sheet.Rows.Count; r++)
            {
                var description = ExcelReading.Clean(sheet.Cell(r, h.Description));
                var code = h.Code < 0 ? "" : ExcelReading.Clean(sheet.Cell(r, h.Code));
                var unit = h.Unit < 0 ? "" : ExcelReading.Clean(sheet.Cell(r, h.Unit));
                var quantityText = sheet.Cell(r, h.Quantity);
                if (description == "" || IsTotal(description) || (code != "" && IsTotal(code))) continue;
                // El encabezado se repite en cada página impresa.
                if (Name(quantityText) != "" && Name(quantityText) == Name(sheet.Cell(h.Row, h.Quantity))) continue;
                decimal quantity;
                var numeric = ExcelReading.TryNumber(quantityText, out quantity);
                if (!numeric && string.IsNullOrWhiteSpace(quantityText) && unit == "") { section = description.Trim('"', ' '); continue; }
                if (code == "" && unit == "") continue;
                var item = new DetectedConcept { Row = r + 1, Section = Cut(section, 120), SourceCode = code };
                if (!numeric || quantity <= 0)
                {
                    if (code == "" || unit == "") continue;
                    item.Error = "La cantidad está vacía o no es un número mayor a cero.";
                }
                item.Quantity = Limit(quantity, item, "La cantidad");
                item.Description = Cut(description, 500);
                if (item.Description != description) item.Notes.Add("La descripción se recortó a 500 caracteres.");
                item.Unit = Cut(unit, 30);
                if (unit == "") { item.Unit = "s/u"; item.Notes.Add("El Excel no trae unidad."); }
                if (code == "") { item.SourceCode = "C-" + (catalog.Concepts.Count + 1).ToString("000"); item.Notes.Add("El Excel no trae clave; se asignó una."); }
                if (item.SourceCode.Length > 36) item.SourceCode = item.SourceCode.Substring(0, 36).Trim();
                item.Start = Date(sheet, r, h.Start);
                item.End = Date(sheet, r, h.End);
                if (item.End < item.Start) { item.Start = item.End = null; item.Notes.Add("Las fechas del Excel están invertidas y no se usaron."); }
                catalog.Concepts.Add(item);
            }
            ReadPrices(sheet, h, catalog);
            ReadDays(sheet, h, catalog);
            foreach (var item in catalog.Concepts.Where(c => c.Error == ""))
            {
                item.Code = item.SourceCode;
                try { item.ToConcept("importación", DateTime.Today, DateTime.Today).Validate(); }
                catch (ArgumentException ex) { item.Error = ex.Message; }
            }
            AssignCodes(catalog.Concepts, new string[0]);
            return catalog;
        }

        private static bool IsTotal(string text)
        {
            var name = ExcelCatalog.Normalize(text);
            return name == "TOTAL" || name == "SUMA" || name == "SUBTOTAL" || name == "IVA" || name == "ACUMULADO"
                || new[] { "TOTALDE", "SUMADE", "SUBTOTALDE", "TOTALPRESUPUESTO", "TOTALPARTIDA", "TOTALCAPITULO", "IMPORTETOTAL", "SUMATOTAL" }.Any(p => name.StartsWith(p, StringComparison.Ordinal));
        }

        internal static string Cut(string text, int max) => text.Length <= max ? text : text.Substring(0, max - 1).TrimEnd() + "…";

        private static DateTime? Date(CatalogSheet sheet, int row, int column)
        { DateTime date; return column >= 0 && ExcelReading.TryDate(sheet.Cell(row, column), out date) ? date : (DateTime?)null; }

        private static decimal Limit(decimal value, DetectedConcept item, string label)
        {
            var rounded = decimal.Round(value, 4, MidpointRounding.AwayFromZero);
            // Los residuos de fórmulas (0.1+0.2) no se avisan; un quinto decimal escrito a propósito sí.
            if (Math.Abs(rounded - value) > 0.0000001m) item.Notes.Add(label + " se redondeó a cuatro decimales.");
            return rounded;
        }

        private static void ReadPrices(CatalogSheet sheet, Columns h, DetectedCatalog catalog)
        {
            var rows = new HashSet<int>(catalog.Concepts.Select(c => c.Row));
            // El programa de obra escribe el importe completo debajo de la fecha de término.
            var below = -1;
            if (h.Price < 0 && h.Amount < 0)
            {
                var limit = h.Days.Count > 0 ? h.Days[0].Column : sheet.Width;
                var candidates = new[] { h.End, h.Start, h.Quantity }.Concat(Enumerable.Range(0, limit).Reverse()).Where(c => c >= 0).Distinct();
                foreach (var column in candidates)
                {
                    var hits = catalog.Concepts.Count(c => !rows.Contains(c.Row + 1) && ExcelReading.NumberOrNull(sheet.Cell(c.Row, column)) > 0);
                    if (hits * 10 < catalog.Concepts.Count * 7) continue;
                    below = column;
                    break;
                }
            }
            foreach (var item in catalog.Concepts.Where(c => c.Error == ""))
            {
                var price = h.Price < 0 ? null : ExcelReading.NumberOrNull(sheet.Cell(item.Row - 1, h.Price));
                var amount = h.Amount >= 0 ? ExcelReading.NumberOrNull(sheet.Cell(item.Row - 1, h.Amount))
                    : below >= 0 && !rows.Contains(item.Row + 1) ? ExcelReading.NumberOrNull(sheet.Cell(item.Row, below)) : null;
                if (price < 0 || amount < 0) { item.Error = "El precio o el importe es negativo."; continue; }
                if (price.HasValue)
                {
                    item.UnitPrice = Limit(price.Value, item, "El precio unitario");
                    item.SourceAmount = Budget.Round(item.Quantity * price.Value);
                    if (amount > 0 && Math.Abs(amount.Value - item.SourceAmount) > Math.Max(1m, amount.Value * 0.0001m))
                        item.Notes.Add("El Excel muestra un importe de " + Money(amount.Value) + ", distinto a cantidad × precio.");
                }
                else if (amount.HasValue)
                {
                    item.SourceAmount = Budget.Round(amount.Value);
                    if (amount.Value > item.Quantity * 100000000m) { item.Error = "El importe no corresponde a un precio unitario válido."; continue; }
                    item.UnitPrice = ExcelCatalog.UnitPriceFor(item.Quantity, amount.Value);
                }
                else item.Notes.Add("Sin precio en el Excel; se importa en $0.00.");
                if (item.UnitPrice > 0) catalog.HasPrices = true;
            }
        }

        internal static string Money(decimal value) => "$" + value.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture);

        private static void ReadDays(CatalogSheet sheet, Columns h, DetectedCatalog catalog)
        {
            if (h.Days.Count == 0) return;
            var rows = new HashSet<int>(catalog.Concepts.Select(c => c.Row));
            foreach (var item in catalog.Concepts.Where(c => c.Error == ""))
            {
                var own = Values(sheet, item.Row - 1, h.Days);
                var next = rows.Contains(item.Row + 1) ? new List<KeyValuePair<Period, decimal>>() : Values(sheet, item.Row, h.Days);
                // El renglón de importes es el más confiable; el de arriba puede traer cantidades, fracciones o importes.
                var values = next.Count > 0 && item.SourceAmount > 0 ? next : own;
                if (values.Count == 0) continue;
                var whole = values == next ? item.SourceAmount : Whole(own, item);
                if (whole <= 0) continue;
                foreach (var value in values)
                {
                    DateTime first = value.Key.First, last = value.Key.Last;
                    // Una semana o un mes puede empezar antes o acabar después del concepto; solo cuentan sus días.
                    if (item.Start.HasValue && item.End >= item.Start && item.Start <= last && item.End >= first)
                    {
                        if (item.Start > first) first = item.Start.Value;
                        if (item.End < last) last = item.End.Value;
                    }
                    var days = (last - first).Days + 1;
                    for (int i = 0; i < days; i++)
                    {
                        decimal previous;
                        var date = first.AddDays(i);
                        item.Daily.TryGetValue(date, out previous);
                        item.Daily[date] = previous + value.Value / whole / days;
                    }
                }
            }
        }

        private static List<KeyValuePair<Period, decimal>> Values(CatalogSheet sheet, int row, List<Period> days)
        {
            var result = new List<KeyValuePair<Period, decimal>>();
            foreach (var day in days)
            {
                decimal value;
                if (ExcelReading.TryNumber(sheet.Cell(row, day.Column), out value) && value > 0.0000001m)
                    result.Add(new KeyValuePair<Period, decimal>(day, value));
            }
            return result;
        }

        // A cuánto equivale el 100 % según la unidad en que esté escrito el renglón.
        private static decimal Whole(List<KeyValuePair<Period, decimal>> values, DetectedConcept item)
        {
            if (values.Count == 0) return 0m;
            var sum = values.Sum(v => v.Value);
            Func<decimal, bool> matches = total => total > 0 && Math.Abs(sum - total) <= total * 0.005m;
            if (matches(item.SourceAmount)) return item.SourceAmount;
            if (matches(item.Quantity)) return item.Quantity;
            if (matches(1m) || (sum <= 1m && item.Quantity > 1m)) return 1m;
            return sum > item.Quantity * 1.005m && item.SourceAmount > 0 ? item.SourceAmount : item.Quantity;
        }

        /// <summary>
        /// Trazal exige claves únicas. La misma clave puede aparecer en dos partidas del Excel: la segunda se guarda
        /// con «-2» y así no se pierde ningún concepto.
        /// </summary>
        public static void AssignCodes(IEnumerable<DetectedConcept> concepts, IEnumerable<string> taken)
        {
            var items = concepts.Where(c => c.Error == "").ToList();
            var used = new HashSet<string>(taken.Select(c => c.Trim()), StringComparer.OrdinalIgnoreCase);
            var sources = new HashSet<string>(items.Select(c => c.SourceCode), StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                item.Notes.RemoveAll(n => n.StartsWith(RepeatedCode, StringComparison.Ordinal));
                item.Code = item.SourceCode;
                for (int i = 2; used.Contains(item.Code) || (i > 2 && sources.Contains(item.Code)); i++)
                    item.Code = item.SourceCode + "-" + i;
                if (item.Code != item.SourceCode) item.Notes.Insert(0, RepeatedCode + item.Code + ".");
                used.Add(item.Code);
            }
        }
        private const string RepeatedCode = "La clave se repite; se guardará como ";

        /// <summary>
        /// Relaciona los conceptos de una hoja con los de otra lista. Con claves repetidas decide por descripción y
        /// cantidad; si aun así hay duda, no los relaciona.
        /// </summary>
        public static Dictionary<DetectedConcept, T> Match<T>(IEnumerable<DetectedConcept> found, IEnumerable<T> targets,
            Func<T, string> code, Func<T, string> description, Func<T, decimal> quantity)
        {
            var pool = targets.Select(t => new Candidate<T> { Item = t, Code = code(t).Trim(), Text = ExcelCatalog.Normalize(description(t)), Quantity = quantity(t) }).ToList();
            var byCode = pool.ToLookup(c => c.Code, StringComparer.OrdinalIgnoreCase);
            // «ACAPAV20-2» también responde a «ACAPAV20», la clave que trae el Excel.
            var bySource = pool.ToLookup(c => Suffix.Replace(c.Code, ""), StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<DetectedConcept, T>();
            foreach (var item in found.Where(c => c.Error == ""))
            {
                var text = ExcelCatalog.Normalize(item.Description);
                var options = byCode[item.SourceCode].Concat(bySource[item.SourceCode]).Distinct().Where(c => !c.Used).ToList();
                var match = options.FirstOrDefault(c => c.Text == text && c.Quantity == item.Quantity)
                    ?? options.FirstOrDefault(c => c.Text == text)
                    ?? options.FirstOrDefault(c => c.Quantity == item.Quantity && c.Code.Equals(item.SourceCode, StringComparison.OrdinalIgnoreCase));
                if (match == null) continue;
                match.Used = true;
                result[item] = match.Item;
            }
            return result;
        }
        private sealed class Candidate<T> { public T Item; public string Code, Text; public decimal Quantity; public bool Used; }
        private static readonly System.Text.RegularExpressions.Regex Suffix = new System.Text.RegularExpressions.Regex(@"-\d{1,3}$");
    }
}
