using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    /// <summary>
    /// Los tres libros que entrega Trazal: Curva S, presupuesto y obra completa. El de la obra completa usa títulos que
    /// «Importar desde Excel» reconoce, así que la misma obra se puede armar de nuevo en otro equipo.
    /// </summary>
    public static class ExcelReport
    {
        private const string Yellow = "FFF8DF47", Tint = "FFF2F4E9", Muted = "FF69725D", Line = "FFE4E8DA", White = "FFFFFFFF", Dark = ExcelBook.Ink;
        /// <summary>Los mismos colores de la Curva S en la aplicación.</summary>
        private const string Planned = "FF2A78D6", Earned = "FF19A974", Spent = "FFD2430C";
        private const string MoneyFormat = "\"$\"#,##0.00;[Red]\\-\"$\"#,##0.00", PriceFormat = "\"$\"#,##0.00##", QuantityFormat = "#,##0.####", DateFormat = "dd/mm/yyyy", ShareFormat = "0.0%";

        private static readonly CellStyle Text = new CellStyle { Bottom = Line };
        private static readonly CellStyle Long = Text.With(s => s.Wrap = true);
        private static readonly CellStyle Soft = Text.With(s => s.Color = Muted);
        private static readonly CellStyle SoftLong = Long.With(s => s.Color = Muted);
        private static readonly CellStyle Money = Text.With(s => s.Format = MoneyFormat);
        private static readonly CellStyle Strong = Money.With(s => s.Bold = true);
        private static readonly CellStyle Price = Text.With(s => s.Format = PriceFormat);
        private static readonly CellStyle Quantity = Text.With(s => s.Format = QuantityFormat);
        private static readonly CellStyle Share = Text.With(s => s.Format = ShareFormat);
        private static readonly CellStyle Rate = Text.With(s => s.Format = "0.##\" %\"");
        private static readonly CellStyle Date = Text.With(s => { s.Format = DateFormat; s.Align = "center"; });
        private static readonly CellStyle Center = Text.With(s => s.Align = "center");
        private static readonly CellStyle Head = new CellStyle { Fill = Dark, Color = White, Bold = true, Wrap = true };
        private static readonly CellStyle HeadRight = Head.With(s => s.Align = "right");
        private static readonly CellStyle HeadIndent = Head.With(s => s.Indent = 1);
        private static readonly CellStyle HeadCenter = Head.With(s => s.Align = "center");
        private static readonly CellStyle Band = new CellStyle { Fill = Yellow, Size = 16, Bold = true, Indent = 1 };
        private static readonly CellStyle Meta = new CellStyle { Color = Muted, Indent = 1 };
        private static readonly CellStyle Total = new CellStyle { Fill = Tint, Bold = true, Top = Dark, Format = MoneyFormat };
        private static readonly CellStyle TotalLabel = Total.With(s => { s.Align = "right"; s.Format = "General"; });
        private static readonly CellStyle TotalShare = Total.With(s => s.Format = ShareFormat);
        private static readonly CellStyle CardLabel = new CellStyle { Fill = Tint, Color = Muted, Bold = true, Side = White, Indent = 1 };
        private static readonly CellStyle CardValue = new CellStyle { Fill = Tint, Size = 16, Bold = true, Side = White, Align = "left", Indent = 1, Format = MoneyFormat };
        private static readonly CellStyle CardNote = CardLabel.With(s => { s.Bold = false; s.VAlign = "top"; s.Wrap = true; });
        private static readonly CellStyle Section = new CellStyle { Size = 12, Bold = true, Bottom = Dark, VAlign = "bottom" };
        private static readonly CellStyle Note = new CellStyle { Color = Muted, Wrap = true, VAlign = "top", Indent = 1 };

        /// <summary>Curva S al corte: indicadores, gráfica, valores por día y avance de cada concepto.</summary>
        public static void WriteCurve(WorkReport report, string path) => WorkReport.WriteAtomically(path, file =>
        {
            var book = new ExcelBook { Title = "Curva S · " + report.Work.Title };
            Curve(book, report);
            ByConcept(book, report);
            book.Save(file);
        });

        /// <summary>Presupuesto con sus conceptos. Con varias obras agrega un resumen y una columna para distinguirlas.</summary>
        public static void WriteBudget(IList<WorkData> works, string path) => WorkReport.WriteAtomically(path, file =>
        {
            var items = works.Where(w => w.Work != null).ToList();
            if (items.Count == 0) throw new InvalidOperationException("La obra ya no está disponible.");
            var book = new ExcelBook { Title = items.Count == 1 ? "Presupuesto · " + items[0].Work.Title : "Presupuesto de obras" };
            if (items.Count == 1) BudgetSheet(book, items[0]);
            else { WorksSheet(book, items); AllConcepts(book, items); }
            book.Save(file);
        });

        /// <summary>Todo lo registrado en la obra, en un solo libro.</summary>
        public static void WriteWork(WorkReport report, string path) => WorkReport.WriteAtomically(path, file =>
        {
            var book = new ExcelBook { Title = report.Work.Title };
            var summary = book.Add("Resumen", 30, 30, 30, 30);
            BudgetSheet(book, report.Data);
            Program(book, report);
            Progress(book, report);
            ProgressLog(book, report);
            Curve(book, report);
            ByConcept(book, report);
            Movements(book, report, true);
            Movements(book, report, false);
            Cash(book, report);
            History(book, report);
            Summary(book, summary, report);
            book.Save(file);
        });

        // ---- Piezas compartidas ----
        private static string Day(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        private static string Pesos(decimal value) => (value < 0 ? "-" : "") + "$" + Math.Abs(value).ToString("#,##0.00", CultureInfo.InvariantCulture);
        private static string Percent(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture) + " %";
        private static string Count(int n, string one, string many) => n.ToString("#,##0", CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);
        private static string Period(Work work) => Day(work.StartDate) + " – " + Day(work.EndDate);
        private static string Sum(int column, int first, int last) => "SUM(" + ExcelBook.Range(column, first, column, last) + ")";

        /// <summary>Banda amarilla con el nombre de la hoja y, debajo, de qué obra se trata.</summary>
        private static void Top(ExcelSheet sheet, string title, string meta)
        {
            // En los calendarios la banda no se estira por cientos de columnas.
            var last = Math.Min(sheet.Widths.Length, 14) - 1;
            sheet.Row(1, 32).Add(0, title, Band).Fill(1, last, Band);
            sheet.Row(2, 20).Add(0, meta, Meta);
        }
        private static void Headers(ExcelSheet sheet, int row, params string[] names)
        {
            var line = sheet.Row(row, 32);
            for (int i = 0; i < names.Length; i++)
            {
                // «>» alinea a la derecha los números, «|» centra las fechas y «<» separa un texto del número anterior.
                var style = names[i][0] == '>' ? HeadRight : names[i][0] == '|' ? HeadCenter : names[i][0] == '<' ? HeadIndent : Head;
                line.Add(i, names[i].TrimStart('>', '|', '<'), style);
            }
            sheet.FrozenRows = sheet.TitleRows = row;
        }
        private static double Height(params int[] lines) => 8 + 13.8 * lines.Max();
        private static void Blank(ExcelSheet sheet, int row, string message)
        {
            sheet.Row(row, 26).Add(0, message, Meta);
        }

        // ---- Presupuesto ----
        private static void BudgetSheet(ExcelBook book, WorkData data)
        {
            var work = data.Work; var concepts = data.Concepts;
            var sheet = book.Add("Presupuesto", 16, 56, 10, 14, 16, 19, 12, 13, 13, 9);
            sheet.Tab = Yellow;
            Top(sheet, "Presupuesto", work.Title + " · " + Count(concepts.Count, "concepto", "conceptos") + " · MXN");
            Headers(sheet, 4, "Clave", "Concepto", "|Unidad", ">Cantidad", ">P. unitario sin IVA", ">Importe sin IVA", ">% de la obra", "|Inicio", "|Término", ">Días");
            if (concepts.Count == 0) { Blank(sheet, 5, "Esta obra todavía no tiene conceptos."); return; }
            var totals = Budget.Calculate(concepts, work.Vat);
            int first = 5, last = first + concepts.Count - 1, row = first;
            sheet.FrozenColumns = 2;
            foreach (var c in concepts)
            {
                sheet.Row(row, Height(ExcelBook.Lines(c.Description, 56), ExcelBook.Lines(c.Code, 16)))
                    .Add(0, c.Code, Long).Add(1, c.Description, Long).Add(2, c.Unit, Center).Add(3, c.Quantity, Quantity).Add(4, c.UnitPrice, Price)
                    .Add(5, c.Amount, Strong, "ROUND(D" + row + "*E" + row + ",2)")
                    .Add(6, totals.Subtotal == 0 ? 0m : c.Amount / totals.Subtotal, Share, "IF($F$" + (last + 1) + "=0,0,F" + row + "/$F$" + (last + 1) + ")")
                    .Add(7, c.PlannedStartDate, Date).Add(8, c.PlannedEndDate, Date).Add(9, (c.PlannedEndDate.Date - c.PlannedStartDate.Date).Days + 1, Quantity);
                row++;
            }
            sheet.Row(row, 22).Fill(0, 3, Total).Add(4, "Subtotal", TotalLabel).Add(5, totals.Subtotal, Total, Sum(5, first, last)).Add(6, totals.Subtotal == 0 ? 0m : 1m, TotalShare, Sum(6, first, last)).Fill(7, 9, Total);
            var plain = Total.With(s => s.Top = "");
            var label = TotalLabel.With(s => s.Top = "");
            if (work.Vat.HasValue)
            {
                sheet.Row(row + 1, 20).Fill(0, 3, plain).Add(4, "IVA " + work.Vat.Value.ToString("0.##", CultureInfo.InvariantCulture) + " %", label)
                    .Add(5, totals.Tax.Value, plain, "ROUND(F" + row + "*" + (work.Vat.Value / 100m).ToString("0.############", CultureInfo.InvariantCulture) + ",2)").Fill(6, 9, plain);
                sheet.Row(row + 2, 24).Fill(0, 3, plain).Add(4, "Total con IVA", label.With(s => s.Size = 12)).Add(5, totals.Total.Value, plain.With(s => { s.Size = 12; s.Fill = Yellow; }), "F" + row + "+F" + (row + 1)).Fill(6, 9, plain);
            }
            else sheet.Row(row + 1, 20).Fill(0, 3, plain).Add(4, "IVA", label).Add(5, "Por definir", plain.With(s => s.Align = "right")).Fill(6, 9, plain);
            sheet.Filter = ExcelBook.Range(0, 4, 9, last);
            sheet.TextRange = ExcelBook.Range(0, first, 0, last);
            sheet.Bars.Add(new KeyValuePair<string, string>(ExcelBook.Range(6, first, 6, last), Yellow));
        }

        private static void WorksSheet(ExcelBook book, List<WorkData> works)
        {
            var sheet = book.Add("Obras", 58, 24, 25, 12, 20, 18, 20);
            sheet.Tab = Yellow;
            Top(sheet, "Presupuesto de tus obras", Count(works.Count, "obra", "obras") + " · MXN");
            Headers(sheet, 4, "Obra", "Tipo", "Periodo", ">Conceptos", ">Importe sin IVA", ">IVA", ">Total con IVA");
            int first = 5, last = first + works.Count - 1, row = first;
            foreach (var data in works)
            {
                var totals = Budget.Calculate(data.Concepts, data.Work.Vat);
                sheet.Row(row, Height(ExcelBook.Lines(data.Work.Title, 58), ExcelBook.Lines(data.Work.Type, 24))).Add(0, data.Work.Title, Long).Add(1, data.Work.Type, Long).Add(2, Period(data.Work), Text)
                    .Add(3, data.Concepts.Count, Quantity).Add(4, totals.Subtotal, Strong)
                    .Add(5, (object)totals.Tax ?? "Por definir", Money.With(s => s.Align = "right")).Add(6, (object)totals.Total ?? "Por definir", Strong.With(s => s.Align = "right"));
                row++;
            }
            var all = works.Select(w => Budget.Calculate(w.Concepts, w.Work.Vat)).ToList();
            sheet.Row(row, 24).Fill(0, 2, Total).Add(3, "Total", TotalLabel).Add(4, all.Sum(t => t.Subtotal), Total, Sum(4, first, last))
                .Add(5, all.Sum(t => t.Tax ?? 0m), Total, Sum(5, first, last)).Add(6, all.Sum(t => t.Total ?? 0m), Total, Sum(6, first, last));
            if (all.Any(t => !t.Tax.HasValue)) sheet.Row(row + 1, 20).Add(0, "El total con IVA no incluye las obras que tienen el IVA por definir.", Meta);
            sheet.Filter = ExcelBook.Range(0, 4, 6, last);
        }

        private static void AllConcepts(ExcelBook book, List<WorkData> works)
        {
            var sheet = book.Add("Conceptos", 38, 16, 56, 10, 14, 16, 19, 13, 13);
            Top(sheet, "Conceptos", Count(works.Sum(w => w.Concepts.Count), "concepto", "conceptos") + " · usa el filtro para ver una sola obra · MXN sin IVA");
            Headers(sheet, 4, "Obra", "Clave", "Concepto", "|Unidad", ">Cantidad", ">P. unitario sin IVA", ">Importe sin IVA", "|Inicio", "|Término");
            int first = 5, row = first;
            foreach (var data in works)
                foreach (var c in data.Concepts)
                {
                    sheet.Row(row, Height(ExcelBook.Lines(c.Description, 56), ExcelBook.Lines(data.Work.Title, 38), ExcelBook.Lines(c.Code, 16)))
                        .Add(0, data.Work.Title, SoftLong).Add(1, c.Code, Long).Add(2, c.Description, Long).Add(3, c.Unit, Center).Add(4, c.Quantity, Quantity)
                        .Add(5, c.UnitPrice, Price).Add(6, c.Amount, Strong, "ROUND(E" + row + "*F" + row + ",2)").Add(7, c.PlannedStartDate, Date).Add(8, c.PlannedEndDate, Date);
                    row++;
                }
            if (row == first) { Blank(sheet, first, "Tus obras todavía no tienen conceptos."); return; }
            // SUBTOTAL suma solo lo que deja visible el filtro.
            sheet.Row(row, 24).Fill(0, 4, Total).Add(5, "Total visible", TotalLabel).Add(6, works.Sum(w => w.Concepts.Sum(c => c.Amount)), Total, "SUBTOTAL(109," + ExcelBook.Range(6, first, 6, row - 1) + ")").Fill(7, 8, Total);
            sheet.Filter = ExcelBook.Range(0, 4, 8, row - 1);
            sheet.TextRange = ExcelBook.Range(1, first, 1, row - 1);
        }

        // ---- Calendarios ----
        private struct Slot { public DateTime First, Last; }

        /// <summary>
        /// Un día por columna. Una obra de varios años pasa a columnas por semana para que Excel la abra con fluidez y
        /// «Importar desde Excel» la siga aceptando.
        /// </summary>
        private static List<Slot> Slots(DateTime start, DateTime end, int concepts)
        {
            var days = (end - start).Days + 1;
            var step = days <= 420 && (long)days * concepts <= 200000 ? 1 : 7;
            var result = new List<Slot>();
            for (var date = start; date <= end; date = date.AddDays(step)) result.Add(new Slot { First = date, Last = date.AddDays(step - 1) });
            return result;
        }

        private sealed class Calendar
        {
            private static readonly string[] Months = { "Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio", "Julio", "Agosto", "Septiembre", "Octubre", "Noviembre", "Diciembre" };
            private static readonly CellStyle Month = new CellStyle { Fill = Tint, Bold = true, Indent = 1, Side = White };
            private static readonly CellStyle DayHead = ExcelReport.Head.With(s => { s.Align = "center"; s.Format = "dd/mm"; });
            public readonly ExcelSheet Sheet;
            public readonly List<Slot> Slots;
            private readonly int offset;
            private readonly CellStyle quantity, amount;

            public Calendar(ExcelBook book, string name, double[] widths, List<Slot> slots, string color, string soft)
            {
                Slots = slots; offset = widths.Length;
                Sheet = book.Add(name, widths.Concat(slots.Select(_ => 11.5)).ToArray());
                Sheet.FrozenColumns = 2;
                Sheet.PrintScale = 60;
                quantity = new CellStyle { Fill = soft, Size = 9, Format = QuantityFormat, Align = "right", Side = White };
                amount = quantity.With(s => { s.Format = "#,##0.00"; s.Color = color; s.Bottom = Line; });
            }
            public bool Weekly => Slots.Count > 0 && Slots[0].Last > Slots[0].First;

            public void Header(int row, params string[] names)
            {
                var months = Sheet.Row(row - 1, 20);
                for (int i = 0; i < Slots.Count;)
                {
                    var last = i;
                    while (last + 1 < Slots.Count && Slots[last + 1].First.Year == Slots[i].First.Year && Slots[last + 1].First.Month == Slots[i].First.Month) last++;
                    // Con una sola columna el nombre completo no cabe.
                    var name = Months[Slots[i].First.Month - 1];
                    months.Add(offset + i, last == i ? name.Substring(0, 3) + " " + Slots[i].First.Year : name + " " + Slots[i].First.Year, Month).Fill(offset + i + 1, offset + last, Month);
                    if (last > i) Sheet.Merges.Add(ExcelBook.Range(offset + i, row - 1, offset + last, row - 1));
                    i = last + 1;
                }
                Headers(Sheet, row, names);
                var line = Sheet.Rows[Sheet.Rows.Count - 1];
                for (int i = 0; i < Slots.Count; i++) line.Add(offset + i, Slots[i].First, DayHead);
            }

            public decimal[] Spread(IEnumerable<KeyValuePair<DateTime, decimal>> values)
            {
                var result = new decimal[Slots.Count];
                if (Slots.Count == 0) return result;
                var step = (Slots[0].Last - Slots[0].First).Days + 1;
                foreach (var value in values) result[(value.Key.Date - Slots[0].First).Days / step] += value.Value;
                return result;
            }
            public void Fill(ExcelRow row, decimal[] values, bool isAmount) => Fill(row, values, isAmount ? amount : quantity);
            public void Fill(ExcelRow row, decimal[] values, CellStyle style, bool zeros = false)
            {
                for (int i = 0; i < values.Length; i++) if (zeros || values[i] != 0) row.Add(offset + i, values[i], style);
            }
        }
        /// <summary>
        /// Los datos del concepto ocupan los dos renglones, cantidad e importe. La descripción se ve hasta en cinco líneas:
        /// completa está en la celda y en «Presupuesto».
        /// </summary>
        private static ExcelRow[] Pair(ExcelSheet sheet, int row, Concept c, object seventh, object eighth, CellStyle seventhStyle, CellStyle eighthStyle)
        {
            var height = Math.Max(17, Height(Math.Min(5, ExcelBook.Lines(c.Description, 48)), Math.Min(5, ExcelBook.Lines(c.Code, 16))) / 2);
            var values = new[] { c.Code, c.Description, c.Unit, c.Quantity, c.UnitPrice, c.Amount, seventh, eighth };
            var formats = new[] { Long, Long, Center, Quantity, Price, Strong, seventhStyle, eighthStyle };
            ExcelRow top = sheet.Row(row, height), bottom = sheet.Row(row + 1, height);
            for (int i = 0; i < values.Length; i++)
            {
                top.Add(i, values[i], formats[i]); bottom.Add(i, null, formats[i]);
                sheet.Merges.Add(ExcelBook.Range(i, row, i, row + 1));
            }
            return new[] { top, bottom };
        }

        private static void Program(ExcelBook book, WorkReport report)
        {
            var work = report.Work; var concepts = report.Data.Concepts;
            var dates = report.DailyAmounts.Select(a => a.Date.Date).Concat(report.Data.Plan.Select(p => p.Date.Date)).ToList();
            var slots = dates.Count == 0 ? new List<Slot>() : Slots(dates.Min() < work.StartDate.Date ? dates.Min() : work.StartDate.Date, dates.Max() > work.EndDate.Date ? dates.Max() : work.EndDate.Date, concepts.Count);
            var calendar = new Calendar(book, "Programa", new double[] { 16, 48, 10, 13, 15, 18, 13, 13 }, slots, Planned, "FFE3EEFB");
            var sheet = calendar.Sheet;
            sheet.Tab = Planned;
            Top(sheet, "Programa de obra", work.Title + " · " + (report.Frozen ? "Programa fijado" : "Borrador, sin fijar") + " · " + Period(work) + " · MXN sin IVA");
            sheet.Row(3, 20).Add(0, slots.Count == 0 ? "" : "En cada concepto: arriba la cantidad y abajo el importe programado" + (calendar.Weekly ? " por semana. Cada columna muestra el día en que empieza la semana." : " por día."), Meta);
            calendar.Header(5, "Clave", "Concepto", "|Unidad", ">Cantidad", ">P. unitario", ">Importe", "|Inicio", "|Término");
            if (concepts.Count == 0) { Blank(sheet, 6, "Esta obra todavía no tiene conceptos."); return; }
            var plan = report.Data.Plan.ToLookup(p => p.ConceptId, p => new KeyValuePair<DateTime, decimal>(p.Date, p.Quantity));
            var money = report.DailyAmounts.ToLookup(p => p.ConceptId, p => new KeyValuePair<DateTime, decimal>(p.Date, p.Amount));
            var row = 6;
            foreach (var c in concepts)
            {
                var pair = Pair(sheet, row, c, c.PlannedStartDate, c.PlannedEndDate, Date, Date);
                calendar.Fill(pair[0], calendar.Spread(plan[c.Id]), false);
                calendar.Fill(pair[1], calendar.Spread(money[c.Id]), true);
                row += 2;
            }
            sheet.TextRange = ExcelBook.Range(0, 6, 0, row - 1);
            Totals(calendar, row, report.DailyAmounts.Select(a => new KeyValuePair<DateTime, decimal>(a.Date, a.Amount)), concepts.Sum(c => c.Amount), "programado");
        }

        private static void Totals(Calendar calendar, int row, IEnumerable<KeyValuePair<DateTime, decimal>> amounts, decimal budget, string word)
        {
            if (calendar.Slots.Count == 0) return;
            var values = calendar.Spread(amounts);
            var style = Total.With(s => { s.Size = 9; s.Format = "#,##0.00"; });
            var plain = style.With(s => s.Top = "");
            var line = calendar.Sheet.Row(row, 20).Fill(0, 6, Total).Add(7, calendar.Weekly ? "Por semana" : "Por día", TotalLabel);
            calendar.Fill(line, values, style, true);
            decimal sum = 0m;
            var running = values.Select(v => sum += v).ToArray();
            line = calendar.Sheet.Row(row + 1, 20).Fill(0, 6, plain).Add(7, "Acumulado", TotalLabel.With(s => s.Top = ""));
            calendar.Fill(line, running, plain, true);
            line = calendar.Sheet.Row(row + 2, 20).Fill(0, 6, plain).Add(7, "% " + word, TotalLabel.With(s => s.Top = ""));
            calendar.Fill(line, running.Select(v => budget == 0 ? 0m : v / budget).ToArray(), plain.With(s => s.Format = ShareFormat), true);
        }

        private static void Progress(ExcelBook book, WorkReport report)
        {
            var work = report.Work; var concepts = report.Data.Concepts;
            var slots = new List<Slot>();
            if (report.Data.Progress.Count > 0)
            {
                DateTime first = report.Data.Progress.Min(p => p.Date.Date), last = report.Data.Progress.Max(p => p.Date.Date);
                // El importador reconoce un calendario a partir de tres fechas.
                while ((last - first).Days < 2) if (first > work.StartDate.Date) first = first.AddDays(-1); else last = last.AddDays(1);
                slots = Slots(first, last, concepts.Count);
            }
            var calendar = new Calendar(book, "Avance real", new double[] { 16, 48, 10, 13, 15, 18, 13, 13 }, slots, Earned, "FFDFF4EA");
            var sheet = calendar.Sheet;
            sheet.Tab = Earned;
            Top(sheet, "Avance real", work.Title + " · todo lo ejecutado hasta hoy · MXN sin IVA");
            sheet.Row(3, 20).Add(0, slots.Count == 0 ? "" : "En cada concepto: arriba la cantidad y abajo el importe ejecutado desde el registro anterior.", Meta);
            calendar.Header(5, "Clave", "Concepto", "|Unidad", ">Cantidad", ">P. unitario", ">Importe", ">Ejecutado", ">Avance");
            if (slots.Count == 0) { Blank(sheet, 6, "Todavía no hay avances registrados."); return; }
            var entries = report.Data.Progress.ToLookup(p => p.ConceptId);
            var all = new List<KeyValuePair<DateTime, decimal>>();
            var row = 6;
            foreach (var c in concepts)
            {
                decimal reached = 0m;
                var quantities = new List<KeyValuePair<DateTime, decimal>>();
                var amounts = new List<KeyValuePair<DateTime, decimal>>();
                foreach (var entry in entries[c.Id].OrderBy(p => p.Date))
                {
                    quantities.Add(new KeyValuePair<DateTime, decimal>(entry.Date, entry.Quantity - reached));
                    amounts.Add(new KeyValuePair<DateTime, decimal>(entry.Date, Scheduling.ValueAt(c, entry.Quantity) - Scheduling.ValueAt(c, reached)));
                    reached = entry.Quantity;
                }
                all.AddRange(amounts);
                var pair = Pair(sheet, row, c, reached, reached / c.Quantity, Quantity, Share);
                calendar.Fill(pair[0], calendar.Spread(quantities), false);
                calendar.Fill(pair[1], calendar.Spread(amounts), true);
                row += 2;
            }
            sheet.TextRange = ExcelBook.Range(0, 6, 0, row - 1);
            sheet.Bars.Add(new KeyValuePair<string, string>(ExcelBook.Range(7, 6, 7, row - 1), "FF9FDFC2"));
            Totals(calendar, row, all, concepts.Sum(c => c.Amount), "ejecutado");
        }

        private static void ProgressLog(ExcelBook book, WorkReport report)
        {
            var entries = report.Data.Progress.OrderBy(p => p.Date).ToList();
            var map = report.Data.Concepts.ToDictionary(c => c.Id);
            var sheet = book.Add("Registros de avance", 13, 16, 52, 14, 10, 12, 19, 46);
            sheet.Tab = Earned;
            Top(sheet, "Registros de avance", report.Work.Title + " · " + Count(entries.Count, "registro", "registros") + " · cada uno muestra el acumulado a su fecha");
            Headers(sheet, 4, "|Fecha", "Clave", "Concepto", ">Acumulado", "|Unidad", ">Avance", ">Ejecutado sin IVA", "<Observación");
            if (entries.Count == 0) { Blank(sheet, 5, "Todavía no hay avances registrados."); return; }
            var row = 5;
            var note = SoftLong.With(s => s.Indent = 1);
            foreach (var entry in entries)
            {
                var c = map[entry.ConceptId];
                sheet.Row(row++, Height(ExcelBook.Lines(c.Description, 52), ExcelBook.Lines(entry.Note, 46), ExcelBook.Lines(c.Code, 16))).Add(0, entry.Date, Date).Add(1, c.Code, Long).Add(2, c.Description, Long).Add(3, entry.Quantity, Quantity)
                    .Add(4, c.Unit, Center).Add(5, entry.Quantity / c.Quantity, Share).Add(6, Scheduling.ValueAt(c, entry.Quantity), Strong).Add(7, entry.Note ?? "", note);
            }
            sheet.Filter = ExcelBook.Range(0, 4, 7, row - 1);
            sheet.TextRange = ExcelBook.Range(1, 5, 1, row - 1);
            sheet.Bars.Add(new KeyValuePair<string, string>(ExcelBook.Range(5, 5, 5, row - 1), "FF9FDFC2"));
        }

        // ---- Curva S ----
        private static void Curve(ExcelBook book, WorkReport report)
        {
            var p = report.Performance;
            var sheet = book.Add("Curva S", 14, 19, 19, 19, 13, 13, 3, 25, 25, 25, 25, 25);
            sheet.Tab = Planned;
            Top(sheet, "Curva S", report.Work.Title + " · Corte al " + Day(p.Cut) + " · " + (report.Frozen ? "Programa fijado" : "Programa en borrador") + " · MXN sin IVA");
            var cards = Cards(report);
            // Tarjetas a la derecha, sobre la gráfica; a la izquierda queda la tabla.
            const int left = 7;
            var labels = sheet.Row(4, 32);
            var names = new[] { "Fecha", report.Frozen ? "Programado (PV)" : "Programado en borrador (PV)", "Ejecutado (EV)", "Gastado (AC)", "% programado", "% ejecutado" };
            for (int i = 0; i < names.Length; i++) labels.Add(i, names[i], i == 0 ? HeadCenter : HeadRight);
            sheet.FrozenRows = sheet.TitleRows = 4;
            var points = p.RelevantPoints(report.Work.EndDate);
            var chart = new ExcelChart { Title = "Avance acumulado al " + Day(p.Cut), FromColumn = left, FromRow = 8, ToColumn = left + 5, ToRow = 32, FirstRow = 5, DateColumn = 0 };
            var series = new[]
            {
                new ExcelSeries { Name = names[1], Color = Planned, Column = 1, Dashed = !report.Frozen },
                new ExcelSeries { Name = names[2], Color = Earned, Column = 2 }, new ExcelSeries { Name = names[3], Color = Spent, Column = 3 }
            };
            var atCut = new Func<CellStyle, CellStyle>(s => s.With(x => { x.Fill = "FFFBEDAA"; x.Bold = true; }));
            CellStyle date = Date, money = Money, share = Share, cutDate = atCut(Date), cutMoney = atCut(Money), cutShare = atCut(Share);
            for (int i = 0; i < points.Count || i < 3; i++)
            {
                var row = sheet.Row(5 + i, 20);
                if (i < points.Count)
                {
                    var point = points[i];
                    var cut = point.Date == p.Cut;
                    row.Add(0, point.Date, cut ? cutDate : date).Add(1, point.Planned, cut ? cutMoney : money).Add(2, point.Earned, cut ? cutMoney : money).Add(3, point.Spent, cut ? cutMoney : money)
                        .Add(4, p.Budget == 0 ? 0m : point.Planned / p.Budget, cut ? cutShare : share).Add(5, p.Budget == 0 ? null : (object)(point.Earned / p.Budget), cut ? cutShare : share);
                    chart.Dates.Add(point.Date);
                    series[0].Values.Add(point.Planned); series[1].Values.Add(point.Earned); series[2].Values.Add(point.Spent);
                }
                if (i < 3)
                    for (int k = 0; k < cards.Count; k++)
                        if (i == 0) row.Add(left + k, cards[k].Label, CardLabel);
                        else if (i == 1) row.Add(left + k, cards[k].Value, cards[k].Style.With(s => s.Size = 14));
                        else row.Add(left + k, cards[k].Note, CardNote);
            }
            chart.Series.AddRange(series.Where((s, i) => i == 0 ? p.HasProgram : i == 1 ? p.HasProgress : p.HasExpenses));
            if (chart.Series.Count > 0 && points.Count > 1) sheet.Chart = chart;
        }

        private sealed class Card { public string Label, Note; public object Value; public CellStyle Style = CardValue; }

        private static List<Card> Cards(WorkReport report)
        {
            var p = report.Performance;
            var ratio = CardValue.With(s => s.Format = "0.00");
            Func<decimal, string> part = v => p.Budget == 0 ? "" : Percent(v / p.Budget * 100m) + " del presupuesto";
            return new List<Card>
            {
                new Card { Label = "Programado (PV)", Value = p.HasProgram ? (object)p.Planned : "Sin programa", Note = p.HasProgram ? part(p.Planned) : "" },
                new Card { Label = "Ejecutado (EV)", Value = p.HasProgress ? (object)p.Earned : "Sin avances", Note = p.HasProgress ? part(p.Earned) : "" },
                new Card { Label = "Gastado (AC)", Value = p.Spent, Note = part(p.Spent) },
                new Card { Label = "Tiempo · SPI", Value = report.Frozen && p.Spi.HasValue ? (object)p.Spi.Value : "—", Style = ratio, Note = !report.Frozen ? "Fija el programa" : p.Spi.HasValue ? p.ScheduleLabel : "Falta registrar avance" },
                new Card { Label = "Costo · CPI", Value = report.Frozen && p.Cpi.HasValue ? (object)p.Cpi.Value : "—", Style = ratio, Note = !report.Frozen ? "Fija el programa" : p.Cpi.HasValue ? p.CostLabel : "Faltan avances o gastos" }
            };
        }

        private static void ByConcept(ExcelBook book, WorkReport report)
        {
            var p = report.Performance; var concepts = report.Data.Concepts;
            var sheet = book.Add("Avance por concepto", 16, 52, 19, 19, 19, 19, 13, 13);
            sheet.Tab = Planned;
            Top(sheet, "Avance por concepto", report.Work.Title + " · Corte al " + Day(p.Cut) + " · MXN sin IVA");
            Headers(sheet, 4, "Clave", "Concepto", ">Presupuesto", ">Programado al corte", ">Ejecutado al corte", ">Diferencia", ">Programado", ">Ejecutado");
            if (concepts.Count == 0) { Blank(sheet, 5, "Esta obra todavía no tiene conceptos."); return; }
            var planned = report.DailyAmounts.Where(a => a.Date.Date <= p.Cut).ToLookup(a => a.ConceptId, a => a.Amount);
            var progress = report.Data.Progress.ToLookup(e => e.ConceptId);
            int first = 5, row = first, last = first + concepts.Count - 1;
            sheet.FrozenColumns = 2;
            decimal pv = 0m, ev = 0m;
            foreach (var c in concepts)
            {
                decimal plan = planned[c.Id].Sum(), done = Scheduling.ValueAt(c, Scheduling.ActualAt(progress[c.Id], p.Cut));
                pv += plan; ev += done;
                sheet.Row(row, Height(ExcelBook.Lines(c.Description, 52), ExcelBook.Lines(c.Code, 16))).Add(0, c.Code, Long).Add(1, c.Description, Long).Add(2, c.Amount, Strong).Add(3, plan, Money).Add(4, done, Money)
                    .Add(5, done - plan, Money, "E" + row + "-D" + row).Add(6, c.Amount == 0 ? 0m : plan / c.Amount, Share).Add(7, Scheduling.ActualAt(progress[c.Id], p.Cut) / c.Quantity, Share);
                row++;
            }
            sheet.Row(row, 24).Add(0, null, Total).Add(1, "Total", TotalLabel).Add(2, p.Budget, Total, Sum(2, first, last)).Add(3, pv, Total, Sum(3, first, last)).Add(4, ev, Total, Sum(4, first, last)).Add(5, ev - pv, Total, Sum(5, first, last))
                .Add(6, p.Budget == 0 ? 0m : pv / p.Budget, TotalShare).Add(7, p.Budget == 0 ? 0m : ev / p.Budget, TotalShare);
            sheet.Filter = ExcelBook.Range(0, 4, 7, last);
            sheet.TextRange = ExcelBook.Range(0, first, 0, last);
            sheet.Bars.Add(new KeyValuePair<string, string>(ExcelBook.Range(6, first, 6, last), "FFA9CBF3"));
            sheet.Bars.Add(new KeyValuePair<string, string>(ExcelBook.Range(7, first, 7, last), "FF9FDFC2"));
        }

        // ---- Dinero ----
        private static void Movements(ExcelBook book, WorkReport report, bool income)
        {
            var items = (income ? report.Data.Incomes.Cast<Movement>() : report.Data.Expenses).OrderBy(m => m.Date).ToList();
            var name = income ? "Cobros" : "Gastos";
            var widths = income ? new double[] { 13, 24, 60, 19, 9, 17, 19 } : new double[] { 13, 27, 40, 54, 19, 9, 17, 19 };
            var sheet = book.Add(name, widths);
            sheet.Tab = income ? Earned : Spent;
            Top(sheet, name, report.Work.Title + " · " + (income ? Count(items.Count, "cobro", "cobros") : Count(items.Count, "gasto", "gastos")) + " · MXN");
            Headers(sheet, 4, income ? new[] { "|Fecha", "Categoría", "Descripción", ">Importe sin IVA", ">IVA %", ">IVA", ">Total" }
                : new[] { "|Fecha", "Clasificación", "Rubro", "Descripción", ">Importe sin IVA", ">IVA %", ">IVA", ">Total" });
            if (items.Count == 0) { Blank(sheet, 5, income ? "Todavía no hay cobros registrados." : "Todavía no hay gastos registrados."); return; }
            int first = 5, last = first + items.Count - 1, row = first, at = income ? 3 : 4;
            foreach (var m in items)
            {
                var expense = m as Expense;
                var line = sheet.Row(row, Height(ExcelBook.Lines(m.Description, widths[at - 1]), ExcelBook.Lines(expense == null ? m.Category : expense.Rubric, widths[at - 2]), expense == null ? 1 : ExcelBook.Lines(expense.Group, widths[1]))).Add(0, m.Date, Date);
                if (expense == null) line.Add(1, m.Category, Long); else line.Add(1, expense.Group, Long).Add(2, expense.Rubric, Long);
                line.Add(at - 1, m.Description, Long).Add(at, m.Amount, Strong).Add(at + 1, m.Vat, Rate).Add(at + 2, m.Tax, Money).Add(at + 3, m.Total, Strong);
                row++;
            }
            // Con el filtro puesto, el total cambia a lo que está a la vista.
            Func<int, string> visible = column => "SUBTOTAL(109," + ExcelBook.Range(column, first, column, last) + ")";
            sheet.Row(row, 24).Fill(0, at - 2, Total).Add(at - 1, "Total", TotalLabel).Add(at, items.Sum(m => m.Amount), Total, visible(at)).Add(at + 1, null, Total).Add(at + 2, items.Sum(m => m.Tax), Total, visible(at + 2)).Add(at + 3, items.Sum(m => m.Total), Total, visible(at + 3));
            sheet.Filter = ExcelBook.Range(0, 4, at + 3, last);
        }

        private static void Cash(ExcelBook book, WorkReport report)
        {
            var sheet = book.Add("Flujo por mes", 34, 21, 21, 21, 21);
            sheet.Tab = Spent;
            Top(sheet, "Flujo de efectivo por mes", report.Work.Title + " · con IVA · MXN");
            Headers(sheet, 4, "Mes", ">Cobrado", ">Gastado", ">Neto del mes", ">Saldo acumulado");
            var months = report.Data.Incomes.Cast<Movement>().Concat(report.Data.Expenses).GroupBy(m => new DateTime(m.Date.Year, m.Date.Month, 1)).OrderBy(g => g.Key).ToList();
            if (months.Count == 0) { Blank(sheet, 5, "Todavía no hay cobros ni gastos registrados."); return; }
            int first = 5, row = first;
            decimal balance = 0m;
            var month = Text.With(s => { s.Format = "mmmm yyyy"; s.Align = "left"; s.Indent = 1; });
            foreach (var group in months)
            {
                decimal collected = group.OfType<Income>().Sum(m => m.Total), paid = group.OfType<Expense>().Sum(m => m.Total);
                balance += collected - paid;
                sheet.Row(row, 20).Add(0, group.Key, month).Add(1, collected, Money).Add(2, paid, Money).Add(3, collected - paid, Money, "B" + row + "-C" + row).Add(4, balance, Strong, row == first ? "D" + row : "E" + (row - 1) + "+D" + row);
                row++;
            }
            sheet.Row(row, 24).Add(0, "Total", TotalLabel).Add(1, report.Data.Incomes.Sum(m => m.Total), Total, Sum(1, first, row - 1)).Add(2, report.Data.Expenses.Sum(m => m.Total), Total, Sum(2, first, row - 1)).Add(3, balance, Total, Sum(3, first, row - 1)).Add(4, null, Total);

            var groups = report.Data.Expenses.GroupBy(e => e.Group).OrderBy(g => Array.IndexOf(Expense.Classifications, g.Key)).ToList();
            if (groups.Count == 0) return;
            row += 3;
            sheet.Row(row, 24).Add(0, "En qué se ha gastado (sin IVA)", Section).Fill(1, 4, Section);
            row++;
            var total = report.Data.Expenses.Sum(e => e.Amount);
            var start = row;
            foreach (var group in groups)
            {
                sheet.Row(row++, 20).Add(0, group.Key, Text.With(s => s.Bold = true)).Add(1, group.Sum(e => e.Amount), Strong).Add(2, total == 0 ? 0m : group.Sum(e => e.Amount) / total, Share.With(s => s.Bold = true)).Fill(3, 4, Text);
                foreach (var rubric in group.GroupBy(e => e.BaseRubric).OrderByDescending(g => g.Sum(e => e.Amount)))
                    sheet.Row(row++, 18).Add(0, rubric.Key, Soft.With(s => s.Indent = 2)).Add(1, rubric.Sum(e => e.Amount), Money).Add(2, total == 0 ? 0m : rubric.Sum(e => e.Amount) / total, Share).Fill(3, 4, Text);
            }
            sheet.Bars.Add(new KeyValuePair<string, string>(ExcelBook.Range(2, start, 2, row - 1), "FFF0B49E"));
        }

        private static void History(ExcelBook book, WorkReport report)
        {
            var changes = report.Data.Changes.OrderByDescending(c => c.At).ToList();
            if (changes.Count == 0) return;
            var sheet = book.Add("Historial", 18, 32, 30, 70, 44);
            Top(sheet, "Cambios al programa fijado", report.Work.Title + " · " + Count(changes.Count, "cambio", "cambios"));
            Headers(sheet, 4, "|Fecha y hora", "Usuario", "Cambio", "Detalle", "Motivo");
            var row = 5;
            var when = Date.With(s => s.Format = "dd/mm/yyyy hh:mm");
            foreach (var change in changes)
                sheet.Row(row++, Height(ExcelBook.Lines(change.Detail, 70), ExcelBook.Lines(change.Reason, 44), ExcelBook.Lines(change.Author, 32), ExcelBook.Lines(change.Action, 30))).Add(0, change.LocalTime, when).Add(1, change.Author, Long).Add(2, change.Action, Long)
                    .Add(3, change.Detail ?? "", Long).Add(4, change.Reason ?? "", SoftLong);
            sheet.Filter = ExcelBook.Range(0, 4, 4, row - 1);
        }

        // ---- Portada ----
        private static void Summary(ExcelBook book, ExcelSheet sheet, WorkReport report)
        {
            var work = report.Work; var p = report.Performance; var flow = report.Flow;
            var budget = Budget.Calculate(report.Data.Concepts, work.Vat);
            sheet.Tab = Dark; sheet.Portrait = true;
            var title = Band.With(s => s.Wrap = true);
            sheet.Row(1, 14 + 21 * ExcelBook.Lines(work.Title, 84)).Add(0, work.Title, title).Fill(1, 3, title);
            sheet.Merges.Add("A1:D1");
            sheet.Row(2, 22).Add(0, "Obra completa · Corte al " + Day(p.Cut) + " · MXN", Meta);
            var cards = new[]
            {
                new Card { Label = "Presupuesto sin IVA", Value = budget.Subtotal, Note = Count(report.Data.Concepts.Count, "concepto", "conceptos") },
                new Card { Label = "Avance real", Value = (p.Percent ?? 0m) / 100m, Style = CardValue.With(s => s.Format = "0.0#%"), Note = p.HasProgress ? Pesos(p.Earned) + " ejecutados" : "Sin avances registrados" },
                new Card { Label = "Gastado sin IVA", Value = p.Spent, Note = p.Budget == 0 ? "" : Percent(p.Spent / p.Budget * 100m) + " del presupuesto" },
                new Card { Label = "Cobrado sin IVA", Value = flow.CollectedBase, Note = "Saldo con IVA: " + Pesos(flow.Net) }
            };
            ExcelRow labels = sheet.Row(4, 24), values = sheet.Row(5, 28), notes = sheet.Row(6, 22);
            for (int i = 0; i < cards.Length; i++) { labels.Add(i, cards[i].Label, CardLabel); values.Add(i, cards[i].Value, cards[i].Style); notes.Add(i, cards[i].Note, CardNote); }

            var row = 8;
            var label = Soft; var left = Long.With(s => s.Align = "left");
            Action<string> section = name => { sheet.Row(row, 26).Add(0, name, Section).Fill(1, 3, Section); row++; };
            // Los dos puntos no son adorno: así «Importar desde Excel» encuentra el nombre y las fechas de la obra.
            Action<string, object, CellStyle, string> add = (name, value, style, note) =>
            {
                var wide = note == null;
                var line = sheet.Row(row, Height(wide ? ExcelBook.Lines(value as string, 88) : 1, note == null ? 1 : ExcelBook.Lines(note, 58))).Add(0, name, label).Add(1, value, style);
                if (wide) { line.Fill(2, 3, style); sheet.Merges.Add(ExcelBook.Range(1, row, 3, row)); }
                else { line.Add(2, note, SoftLong).Add(3, null, Text); sheet.Merges.Add(ExcelBook.Range(2, row, 3, row)); }
                row++;
            };
            var leftDate = left.With(s => s.Format = DateFormat); var leftMoney = left.With(s => { s.Format = MoneyFormat; s.Bold = true; }); var leftRatio = left.With(s => { s.Format = "0.00"; s.Bold = true; });
            section("Datos de la obra");
            add("Obra:", work.Title, left, null);
            add("Tipo de obra:", work.Type, left, null);
            if (!string.IsNullOrWhiteSpace(work.Scope)) add("Alcance:", work.Scope, left, null);
            add("Inicio:", work.StartDate, leftDate, "");
            add("Término:", work.EndDate, leftDate, "");
            add("Plazo:", Count((work.EndDate.Date - work.StartDate.Date).Days + 1, "día", "días"), left, "");
            add("Programa", report.Frozen ? "Fijado" : "Borrador", left, report.Frozen ? "Es la referencia para medir el avance." : "Fíjalo para comparar lo planeado con lo real.");
            row++;
            section("Presupuesto");
            add("Importe sin IVA", budget.Subtotal, leftMoney, "");
            add("IVA de la obra:", budget.Tax.HasValue ? work.Vat.Value.ToString("0.##########", CultureInfo.InvariantCulture) + " %" : "Por definir", left, budget.Tax.HasValue ? Pesos(budget.Tax.Value) : "");
            if (budget.Total.HasValue) add("Total con IVA", budget.Total.Value, leftMoney, "");
            row++;
            section("Desempeño al " + Day(p.Cut));
            add("Programado (PV)", p.HasProgram ? (object)p.Planned : "Sin programa", leftMoney, "Lo que debía estar ejecutado a esta fecha.");
            add("Ejecutado (EV)", p.HasProgress ? (object)p.Earned : "Sin avances", leftMoney, "Lo que realmente se ejecutó, a precio de presupuesto.");
            add("Gastado (AC)", p.Spent, leftMoney, "Gastos registrados, sin IVA.");
            add("Tiempo · SPI", report.Frozen && p.Spi.HasValue ? (object)p.Spi.Value : "No disponible", leftRatio, !report.Frozen ? "Requiere fijar el programa." : p.Spi.HasValue ? TimeNote(p) : "Requiere registrar avance.");
            add("Costo · CPI", report.Frozen && p.Cpi.HasValue ? (object)p.Cpi.Value : "No disponible", leftRatio, !report.Frozen ? "Requiere fijar el programa." : p.Cpi.HasValue ? CostNote(p) : "Requiere avance y gastos.");
            if (report.Frozen && p.EstimateAtCompletion.HasValue) add("Costo final estimado", Budget.Round(p.EstimateAtCompletion.Value), leftMoney, "Si el resto de la obra se gasta al mismo ritmo.");
            var finish = report.Frozen ? Performance.EstimateFinish(work, report.Data.Concepts, report.Data.Progress, p) : null;
            if (finish.HasValue) add("Término estimado", finish.Value, leftDate, "Si la obra sigue al mismo ritmo. Planeado: " + Day(work.EndDate) + ".");
            row++;
            section("Cobros y gastos al " + Day(p.Cut));
            add("Cobrado con IVA", flow.Collected, leftMoney, "Sin IVA: " + Pesos(flow.CollectedBase));
            add("Gastado con IVA", flow.Paid, leftMoney, "Sin IVA: " + Pesos(flow.PaidBase));
            add("Saldo", flow.Net, leftMoney, flow.Net < 0 ? "Se ha gastado más de lo que se ha cobrado." : "Lo cobrado menos lo gastado.");
            var later = report.Data.Incomes.Count(m => m.Date.Date > p.Cut) + report.Data.Expenses.Count(m => m.Date.Date > p.Cut);
            if (later > 0) add("Posteriores al corte", Count(later, "movimiento", "movimientos"), left, "Están en sus hojas, pero no en estos totales.");
            row++;
            section("Qué hay en este libro");
            var link = Text.With(s => { s.Color = Planned; s.Underline = true; });
            foreach (var other in book.Sheets.Where(s => s != sheet))
            {
                sheet.Row(row, 20).Add(0, other.Name, link).Add(1, Describe(other.Name), Text).Fill(2, 3, Text);
                sheet.Merges.Add(ExcelBook.Range(1, row, 3, row));
                sheet.Links.Add(new KeyValuePair<string, string>(ExcelBook.At(0, row), other.Reference + "!A1"));
                row++;
            }
            row++;
            var footer = "Generado con Trazal el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + ". Editar este archivo no cambia la obra en Trazal. " + WorkReport.Method;
            sheet.Row(row, 8 + 13.5 * ExcelBook.Lines(footer, 116)).Add(0, footer, Note).Fill(1, 3, Note);
            sheet.Merges.Add(ExcelBook.Range(0, row, 3, row));
        }

        private static string TimeNote(PerformanceSnapshot p)
        {
            var difference = p.Earned - p.Planned;
            return PerformanceSnapshot.IsLow(p.Spi) ? "Atrasada: faltan " + Pesos(-difference) + " por ejecutar." : difference > 0 && p.Spi > 1.005m ? "Adelantada por " + Pesos(difference) + "." : "En tiempo.";
        }
        private static string CostNote(PerformanceSnapshot p)
        {
            var difference = p.Earned - p.Spent;
            return difference == 0 ? "Se ha gastado lo mismo que se ha ejecutado." : "Se han gastado " + Pesos(Math.Abs(difference)) + (difference < 0 ? " más" : " menos") + " de lo ejecutado.";
        }

        private static string Describe(string sheet)
        {
            switch (sheet)
            {
                case "Presupuesto": return "Conceptos, cantidades, precios unitarios e IVA";
                case "Programa": return "Cantidad e importe planeados en el calendario";
                case "Avance real": return "Cantidad e importe ejecutados en el calendario";
                case "Registros de avance": return "Cada captura de avance con su observación";
                case "Curva S": return "Gráfica e indicadores al corte";
                case "Avance por concepto": return "Programado contra ejecutado de cada concepto";
                case "Cobros": return "Anticipos y estimaciones cobradas";
                case "Gastos": return "Gastos por clasificación y rubro";
                case "Flujo por mes": return "Cobrado, gastado y saldo de cada mes";
                default: return "Quién cambió el programa fijado, cuándo y por qué";
            }
        }
    }
}
