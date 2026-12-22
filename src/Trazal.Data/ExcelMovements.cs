using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Trazal.Core;

namespace Trazal.Data
{
    /// <summary>Cobro o gasto encontrado en una hoja de Excel.</summary>
    public sealed class DetectedMovement
    {
        public int Row { get; internal set; }
        public bool IsIncome { get; internal set; }
        public DateTime Date { get; internal set; }
        public string Category { get; internal set; }
        public string Description { get; internal set; }
        public decimal Amount { get; internal set; }
        /// <summary>Tasa de IVA. Solo la traen las listas que la escriben en una columna «IVA %».</summary>
        public decimal Vat { get; internal set; }
        /// <summary>El Excel dice la tasa, aunque sea 0; no hace falta avisar que falta el IVA.</summary>
        public bool HasVat { get; internal set; }

        public Movement ToMovement(string workId)
        {
            var movement = IsIncome ? (Movement)new Income() : new Expense();
            movement.WorkId = workId; movement.Date = Date; movement.Category = Category;
            movement.Description = Description; movement.Amount = Amount; movement.Vat = Vat;
            return movement;
        }
        /// <summary>Para reconocer un movimiento que ya se importó antes.</summary>
        public static string Key(bool income, DateTime date, string description, decimal amount)
            => (income ? "I" : "E") + date.ToString("yyyyMMdd") + "|" + ExcelCatalog.Normalize(description) + "|" + amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    }

    public sealed class DetectedCash
    {
        public CatalogSheet Sheet { get; internal set; }
        public List<DetectedMovement> Movements { get; } = new List<DetectedMovement>();
        /// <summary>Años posibles cuando el Excel solo escribe el mes y el día. Vacío si trae fechas completas.</summary>
        public int[] Years { get; internal set; } = new int[0];
        public int Year { get; internal set; }
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// Lee dos formas de llevar el dinero: el flujo con un día por columna y la lista con fecha, descripción e importe.
    /// </summary>
    public static class ExcelMovements
    {
        private sealed class DayColumn { public int Column, Month, Day, Offset; public DateTime? Date; }

        public static DetectedCash Find(CatalogSheet sheet, DateTime? workStart = null, DateTime? workEnd = null, int? year = null)
            => FindCalendar(sheet, workStart, workEnd, year) ?? FindList(sheet);

        // ---- Flujo por día ----
        private static DetectedCash FindCalendar(CatalogSheet sheet, DateTime? workStart, DateTime? workEnd, int? year)
        {
            for (int row = 0; row < Math.Min(sheet.Rows.Count, 60); row++)
            {
                DateTime? anchor;
                var days = ReadCalendar(sheet, row, out anchor);
                if (days == null) continue;
                var cash = new DetectedCash { Sheet = sheet };
                var entries = ReadRows(sheet, row, days, cash);
                if (entries.Count == 0) continue;
                if (days.Any(d => !d.Date.HasValue)) ChooseYear(sheet, row, days, entries, anchor, cash, workStart, workEnd, year);
                foreach (var entry in entries)
                {
                    var day = entry.Item1;
                    if (day.Date.HasValue) entry.Item2.Date = day.Date.Value;
                    else
                    {
                        var y = cash.Year + day.Offset;
                        if (y < 1990 || y > 2100 || day.Day > DateTime.DaysInMonth(y, day.Month))
                        { cash.Notes.Add("Fila " + entry.Item2.Row + ": el día " + day.Day + " no existe en ese mes; no se importó " + ExcelConcepts.Money(entry.Item2.Amount) + "."); continue; }
                        entry.Item2.Date = new DateTime(y, day.Month, day.Day);
                    }
                    cash.Movements.Add(entry.Item2);
                }
                return cash;
            }
            return null;
        }

        private static List<DayColumn> ReadCalendar(CatalogSheet sheet, int row, out DateTime? anchor)
        {
            anchor = null;
            var dated = new List<DayColumn>();
            var numbered = new List<DayColumn>();
            for (int c = 1; c < sheet.Width; c++)
            {
                DateTime date; decimal number;
                var cell = sheet.Cell(row, c);
                if (ExcelReading.TryDate(cell, out date)) dated.Add(new DayColumn { Column = c, Date = date });
                else if (ExcelReading.TryNumber(cell, out number) && number >= 1 && number <= 31 && number == decimal.Truncate(number))
                    numbered.Add(new DayColumn { Column = c, Day = (int)number });
            }
            if (dated.Count >= 7 && dated.Zip(dated.Skip(1), (a, b) => a.Date < b.Date).All(ok => ok)) return dated;
            // Los días avanzan de uno en uno y vuelven a empezar con cada mes.
            if (numbered.Count < 15 || numbered.Zip(numbered.Skip(1), (a, b) => b.Day == a.Day + 1 || b.Day == 1).Count(ok => ok) < (numbered.Count - 1) * 0.95) return null;
            for (int r = row - 1; r >= Math.Max(0, row - 4); r--)
            {
                var starts = new List<Tuple<int, int, DateTime?>>();
                for (int c = 0; c < sheet.Width; c++)
                {
                    DateTime date;
                    var month = ExcelReading.Month(sheet.Cell(r, c));
                    if (month > 0) starts.Add(Tuple.Create(c, month, (DateTime?)null));
                    else if (ExcelReading.TryDate(sheet.Cell(r, c), out date)) starts.Add(Tuple.Create(c, date.Month, (DateTime?)date));
                }
                if (starts.Count == 0) continue;
                int offset = 0, index = -1;
                var result = new List<DayColumn>();
                foreach (var day in numbered)
                {
                    while (index + 1 < starts.Count && starts[index + 1].Item1 <= day.Column)
                    {
                        index++;
                        if (index > 0 && starts[index].Item2 <= starts[index - 1].Item2) offset++;
                        if (starts[index].Item3.HasValue && !anchor.HasValue) anchor = starts[index].Item3.Value.AddYears(-offset);
                    }
                    if (index < 0) continue;
                    day.Month = starts[index].Item2;
                    day.Offset = offset;
                    result.Add(day);
                }
                if (result.Count >= 15) return result;
            }
            return null;
        }

        // El Excel escribe «junio, 5» sin año. Se elige el que cae dentro de la obra y se avisa si contradice al título.
        private static void ChooseYear(CatalogSheet sheet, int row, List<DayColumn> days, List<Tuple<DayColumn, DetectedMovement>> entries, DateTime? anchor, DetectedCash cash, DateTime? workStart, DateTime? workEnd, int? year)
        {
            var written = 0;
            for (int r = 0; r < row && written == 0; r++)
                foreach (var cell in sheet.Rows[r])
                {
                    if (string.IsNullOrWhiteSpace(cell) || cell.Length > 60) continue;
                    var match = Regex.Match(cell.Trim(), @"^(?:.*\bA[ÑN]O\b\D{0,3})?((?:19|20)\d{2})$", RegexOptions.IgnoreCase);
                    if (match.Success) { written = int.Parse(match.Groups[1].Value); break; }
                }
            var options = new List<int>();
            if (anchor.HasValue) options.Add(anchor.Value.Year);
            if (written > 0) options.Add(written);
            if (workStart.HasValue) { options.Add(workStart.Value.Year); options.Add(workStart.Value.Year - 1); }
            if (workEnd.HasValue) options.Add(workEnd.Value.Year);
            if (options.Count == 0) options.Add(DateTime.Today.Year);
            Func<int, int> inside = y => !workStart.HasValue || !workEnd.HasValue ? 0 : entries.Count(e =>
            {
                if (e.Item1.Date.HasValue) return true;
                var date = new DateTime(Math.Min(2100, y + e.Item1.Offset), e.Item1.Month, 1);
                return date >= workStart.Value.AddDays(-62) && date <= workEnd.Value.AddDays(62);
            });
            var best = options.Distinct().OrderByDescending(inside).First();
            cash.Years = options.Concat(new[] { best - 1, best + 1 }).Distinct().OrderBy(y => y).ToArray();
            cash.Year = year ?? best;
            if (written > 0 && written != cash.Year && !year.HasValue)
                cash.Notes.Add("El título del Excel dice " + written + ", pero " + (anchor?.Year == cash.Year ? "sus propias columnas" : "las fechas de la obra") + " corresponden a " + cash.Year + ". Se usó " + cash.Year + ".");
        }

        private static List<Tuple<DayColumn, DetectedMovement>> ReadRows(CatalogSheet sheet, int header, List<DayColumn> days, DetectedCash cash)
        {
            var result = new List<Tuple<DayColumn, DetectedMovement>>();
            var place = new Section();
            var titles = new HashSet<int>();
            var negative = 0;
            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                if (r == header) continue;
                var label = "";
                for (int c = 0; c < days[0].Column && label == ""; c++)
                {
                    decimal ignored; DateTime when;
                    var text = ExcelReading.Clean(sheet.Cell(r, c));
                    if (text != "" && !ExcelReading.TryNumber(text, out ignored) && !ExcelReading.TryDate(text, out when)) label = text;
                }
                // Los renglones sin nombre y las sumas repiten importes que ya están arriba.
                if (label == "" || IsSum(label)) continue;
                var isTitle = place.Enter(label);
                if (r < header) continue;
                var values = new List<Tuple<DayColumn, decimal>>();
                foreach (var day in days)
                {
                    decimal value;
                    if (!ExcelReading.TryNumber(sheet.Cell(r, day.Column), out value) || value == 0) continue;
                    if (value < 0) { negative++; continue; }
                    value = Budget.Round(value);
                    if (value > 0) values.Add(Tuple.Create(day, value));
                }
                if (isTitle) titles.Add(r + 1);
                foreach (var value in values)
                    result.Add(Tuple.Create(value.Item1, new DetectedMovement
                    {
                        Row = r + 1, IsIncome = place.Income, Amount = value.Item2,
                        Description = ExcelConcepts.Cut(label, 500), Category = place.Category(label)
                    }));
            }
            // Un título con importes suele ser el subtotal de los renglones que le siguen; si no lo es, es un movimiento.
            foreach (var title in titles.ToList())
            {
                var own = result.Where(m => m.Item2.Row == title).Sum(m => m.Item2.Amount);
                decimal below = 0m;
                foreach (var item in result.Where(m => m.Item2.Row > title && !titles.Contains(m.Item2.Row)))
                {
                    below += item.Item2.Amount;
                    if (Math.Abs(below - own) > 1m) continue;
                    result.RemoveAll(m => m.Item2.Row == title);
                    break;
                }
            }
            if (negative > 0) cash.Notes.Add(negative + (negative == 1 ? " importe negativo no se importó." : " importes negativos no se importaron.") + " Regístralo a mano si corresponde.");
            return result;
        }

        private static bool IsSum(string label)
        {
            var name = ExcelCatalog.Normalize(label);
            return new[] { "SUMA", "TOTAL", "SUBTOTAL", "ACUMULADO", "SALDO", "DIFERENCIA", "UTILIDAD", "FLUJONETO", "FLUJODEEFECTIVO" }.Any(p => name.StartsWith(p, StringComparison.Ordinal));
        }

        // ---- Lista con fecha, descripción e importe ----
        private static DetectedCash FindList(CatalogSheet sheet)
        {
            for (int row = 0; row < Math.Min(sheet.Rows.Count, 60); row++)
            {
                var names = Enumerable.Range(0, sheet.Width).Select(c => sheet.Cell(row, c).Length > 60 ? "" : ExcelCatalog.Normalize(sheet.Cell(row, c))).ToArray();
                Func<string, int> find = list => Array.FindIndex(names, n => n != "" && list.Split('|').Any(p => n.StartsWith(p, StringComparison.Ordinal)));
                var date = find("FECHA");
                var text = find("DESCRIPCION|CONCEPTO|DETALLE|REFERENCIA");
                var income = find("INGRESO|ABONO|COBRO|ENTRADA|DEPOSITO");
                var expense = find("EGRESO|CARGO|GASTO|SALIDA|PAGO|RETIRO");
                var amount = find("IMPORTE|MONTO|SUBTOTAL|TOTAL");
                if (date < 0 || text < 0 || (income < 0 && expense < 0 && amount < 0)) continue;
                var kind = find("CATEGORIA|RUBRO|TIPO|CLASIFICACION");
                int group = find("CLASIFICACION"), rubric = find("RUBRO");
                var vat = Array.FindIndex(names, n => n == "IVA");
                if (vat >= 0 && !sheet.Cell(row, vat).Contains("%")) vat = -1;
                var sheetName = ExcelCatalog.Normalize(sheet.Name);
                var allIncome = sheetName.Contains("INGRESO") || sheetName.Contains("COBRO");
                var cash = new DetectedCash { Sheet = sheet };
                for (int r = row + 1; r < sheet.Rows.Count; r++)
                {
                    DateTime when;
                    var label = ExcelReading.Clean(sheet.Cell(r, text));
                    if (label == "" || !ExcelReading.TryDate(sheet.Cell(r, date), out when)) continue;
                    var category = kind < 0 ? "" : ExcelReading.Clean(sheet.Cell(r, kind));
                    if (group >= 0 && rubric >= 0) category = Expense.FindCategory(category, ExcelReading.Clean(sheet.Cell(r, rubric))) ?? category;
                    var rate = vat < 0 ? 0m : ExcelReading.NumberOrNull(sheet.Cell(r, vat)) ?? 0m;
                    Action<int, bool> add = (column, isIncome) =>
                    {
                        var value = column < 0 ? null : ExcelReading.NumberOrNull(sheet.Cell(r, column));
                        if (!(value > 0) || Budget.Round(value.Value) == 0) return;
                        cash.Movements.Add(new DetectedMovement
                        {
                            Row = r + 1, Date = when, IsIncome = isIncome, Amount = Budget.Round(value.Value), Vat = rate >= 0 && rate <= 100 ? Budget.Round(rate) : 0m, HasVat = vat >= 0,
                            Description = ExcelConcepts.Cut(label, 500), Category = ListCategory(category, label, isIncome)
                        });
                    };
                    if (income >= 0 || expense >= 0) { add(income, true); add(expense, false); }
                    else add(amount, allIncome || Income.Categories.Contains(category));
                }
                if (cash.Movements.Count > 0) return cash;
            }
            return null;
        }

        private static string ListCategory(string category, string label, bool income)
        {
            if (income && Income.Categories.Contains(category)) return category;
            if (income) return new Section { Income = true }.Category(category + " " + label);
            if (Expense.Categories.Contains(category)) return category;
            var place = new Section();
            place.Enter(category);
            return place.Category(label);
        }

        // ---- Clasificación ----
        /// <summary>Sección del flujo en la que va la lectura: cobros, costo directo, oficina central u oficina de campo.</summary>
        private sealed class Section
        {
            public bool Income;
            private string group = Expense.Unclassified, rubric = "";

            private static readonly Dictionary<string, string> Direct = new Dictionary<string, string>
            {
                { "COSTODEMATERIAL", "Materiales" }, { "COSTOMATERIAL", "Materiales" }, { "MATERIALES", "Materiales" },
                { "COSTODEMANODEOBRA", "Mano de obra" }, { "MANODEOBRA", "Mano de obra" },
                { "COSTODEMAQUINARIA", "Maquinaria" }, { "MAQUINARIA", "Maquinaria" },
                { "EQUIPOYHERRAMIENTA", "Equipo y herramienta menor" }, { "HERRAMIENTAMENOR", "Equipo y herramienta menor" },
                { "COSTODESUBCONTRATO", "Subcontratos" }, { "SUBCONTRATOS", "Subcontratos" }
            };
            private static readonly Dictionary<string, string> Indirect = new Dictionary<string, string>
            {
                { "HONORARIOS", "Honorarios, sueldos y prestaciones" }, { "SUELDOSY", "Honorarios, sueldos y prestaciones" },
                { "DEPRECIACION", "Depreciación, mantenimiento y rentas" }, { "GASTOSDEOFICINA", "Gastos de oficina" },
                { "SEGUROSYFIANZAS", Expense.BondsRubric }, { "FIANZASYSEGUROS", Expense.BondsRubric },
                { "TRABAJOSPREVIOS", "Trabajos previos y auxiliares" }
            };

            /// <summary>Verdadero si el texto es el título de una sección o rubro, no un movimiento.</summary>
            public bool Enter(string label)
            {
                var name = ExcelCatalog.Normalize(label);
                if (name == "") return false;
                if (name == "VENTAS" || name == "INGRESOS" || name == "COBROS") { Income = true; return true; }
                if (name == "COSTODEVENTA" || name == "COSTODIRECTO") return Open(Expense.DirectCost);
                if (name == "GASTOSDEOPERACION" || name == "EGRESOS" || name == "GASTOS") return Open(Expense.Unclassified);
                if (name.StartsWith("GASTOS", StringComparison.Ordinal) || name.StartsWith("INDIRECTO", StringComparison.Ordinal) || name.StartsWith("OFICINA", StringComparison.Ordinal))
                {
                    if (name.EndsWith("OFICINACENTRAL", StringComparison.Ordinal) || name == "GASTOSDEADMINISTRACION") return Open(Expense.CentralCost);
                    if (name.EndsWith("OFICINADECAMPO", StringComparison.Ordinal) || name.EndsWith("GASTOSDECAMPO", StringComparison.Ordinal)) return Open(Expense.FieldCost);
                }
                foreach (var item in Direct)
                    if (name.StartsWith(item.Key, StringComparison.Ordinal) && name.Length <= item.Key.Length + 5) { Open(Expense.DirectCost); rubric = item.Value; return true; }
                if (name == "SERVICIOS") { rubric = "Servicios"; return true; }
                foreach (var item in Indirect)
                    if (name.StartsWith(item.Key, StringComparison.Ordinal) && (item.Key != "GASTOSDEOFICINA" || name == item.Key)) { rubric = item.Value; return true; }
                return false;
            }
            private bool Open(string next) { Income = false; group = next; rubric = ""; return true; }

            public string Category(string label)
            {
                var name = ExcelCatalog.Normalize(label);
                if (Income) return name.Contains("ANTICIPO") ? Core.Income.Categories[0] : Core.Income.Categories[1];
                if (group == Expense.DirectCost) return Expense.RubricsFor(group).Contains(rubric) ? rubric : "Otros gastos";
                if (rubric == "Trabajos previos y auxiliares") return Expense.ComposeCategory(Expense.FieldCost, rubric);
                if (group == Expense.Unclassified || rubric == "") return "Otros gastos";
                return Expense.ComposeCategory(group, rubric, rubric != Expense.BondsRubric ? null
                    : name.Contains("PENALIZ") ? Expense.BondNonCompliance
                    : name.Contains("ENDOSO") || name.Contains("VICIOS") ? "Endoso y vicios ocultos"
                    : name.Contains("ANTICIPO") ? "Fianza de anticipo"
                    : name.Contains("CUMPLIMIENTO") ? "Fianza de cumplimiento" : "Seguros generales");
            }
        }
    }
}
