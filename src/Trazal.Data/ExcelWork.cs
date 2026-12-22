using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Trazal.Core;

namespace Trazal.Data
{
    public enum ExcelUse { Ignore, Concepts, Program, Progress, Cash, Curve }

    /// <summary>Total acumulado que el usuario ya tenía calculado en su propio Excel; solo se usa para comparar.</summary>
    public sealed class CurveCheck
    {
        public DateTime Date { get; internal set; }
        public decimal Planned { get; internal set; }
        public decimal Spent { get; internal set; }
        public decimal Earned { get; internal set; }
    }

    /// <summary>Algo aprovechable dentro de un archivo. Un libro puede traer varias partes, una por hoja.</summary>
    public sealed class ExcelPart
    {
        public string File { get; internal set; }
        public CatalogSheet Sheet { get; internal set; }
        public DetectedCatalog Catalog { get; internal set; }
        public DetectedCash Cash { get; internal set; }
        public List<CurveCheck> Curve { get; internal set; }
        public ExcelUse Use { get; set; }
        public string Name => File + (Sheet == null ? "" : " · " + Sheet.Name);
        public ExcelUse[] Uses => Catalog == null
            ? new[] { Cash != null ? ExcelUse.Cash : Curve != null ? ExcelUse.Curve : ExcelUse.Ignore, ExcelUse.Ignore }.Distinct().ToArray()
            : Catalog.HasDays ? new[] { ExcelUse.Program, ExcelUse.Progress, ExcelUse.Concepts, ExcelUse.Ignore } : new[] { ExcelUse.Concepts, ExcelUse.Ignore };
        public string Found
        {
            get
            {
                if (Catalog != null)
                {
                    var items = Catalog.Valid.ToList();
                    var text = Count(items.Count, "concepto", "conceptos") + " · " + ExcelConcepts.Money(items.Sum(c => c.Amount));
                    var dates = items.SelectMany(c => c.Daily.Keys).ToList();
                    return dates.Count == 0 ? text : text + " · importes del " + Day(dates.Min()) + " al " + Day(dates.Max());
                }
                if (Cash != null)
                {
                    var incomes = Cash.Movements.Count(m => m.IsIncome);
                    return Count(incomes, "cobro", "cobros") + " · " + Count(Cash.Movements.Count - incomes, "gasto", "gastos");
                }
                return Curve != null ? "Curva S con " + Count(Curve.Count, "corte", "cortes") + " · se usa para comparar" : "No se encontró información para importar";
            }
        }
        internal static string Count(int n, string one, string many) => n + " " + (n == 1 ? one : many);
        internal static string Day(DateTime date) => date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Datos generales de la obra escritos en la portada de los archivos.</summary>
    public sealed class WorkHints
    {
        public string Title { get; internal set; } = "";
        public string Type { get; internal set; } = "";
        public string Scope { get; internal set; } = "";
        public decimal? Vat { get; internal set; }
        public DateTime? Start { get; internal set; }
        public DateTime? End { get; internal set; }
        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>Todo lo que se guardará de una obra importada.</summary>
    public sealed class WorkImport
    {
        public Work Work { get; internal set; }
        public List<Concept> Concepts { get; } = new List<Concept>();
        public List<PlannedDay> Plan { get; } = new List<PlannedDay>();
        public List<PlannedAmount> Amounts { get; } = new List<PlannedAmount>();
        public List<ProgressEntry> Progress { get; } = new List<ProgressEntry>();
        public List<Movement> Movements { get; } = new List<Movement>();
        /// <summary>El avance real solo puede compararse contra un programa fijado.</summary>
        public bool Freeze { get; internal set; }
    }

    /// <summary>Archivos elegidos por el usuario y las reglas para convertirlos en una obra.</summary>
    public sealed class ExcelWork
    {
        private sealed class Cover { public string File, Title = "", Place = "", Type = ""; public decimal? Vat; public DateTime? Start, End; public int Days; }
        private readonly List<Cover> covers = new List<Cover>();
        public List<ExcelPart> Parts { get; } = new List<ExcelPart>();

        public static ExcelWork Read(IEnumerable<string> paths)
        {
            var books = new List<KeyValuePair<string, List<CatalogSheet>>>();
            foreach (var path in paths)
                try { books.Add(new KeyValuePair<string, List<CatalogSheet>>(Path.GetFileName(path), ExcelCatalog.Read(path))); }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                { throw new ArgumentException("No se pudo leer «" + Path.GetFileName(path) + "»: " + ex.Message, ex); }
            return From(books);
        }

        /// <summary>Interpreta libros ya leídos: nombre del archivo y sus hojas.</summary>
        public static ExcelWork From(IEnumerable<KeyValuePair<string, List<CatalogSheet>>> books)
        {
            var work = new ExcelWork();
            foreach (var book in books) work.Add(book.Key, book.Value);
            work.SuggestUses();
            return work;
        }

        private void Add(string file, List<CatalogSheet> sheets)
        {
            var before = Parts.Count;
            foreach (var sheet in sheets)
            {
                ReadCover(file, sheet);
                var catalog = ExcelConcepts.Find(sheet);
                var curve = catalog == null ? ReadCurve(sheet) : null;
                var cash = catalog == null && curve == null ? ExcelMovements.Find(sheet) : null;
                if (catalog != null || curve != null || cash != null)
                    Parts.Add(new ExcelPart { File = file, Sheet = sheet, Catalog = catalog, Curve = curve, Cash = cash });
            }
            if (Parts.Count == before) Parts.Add(new ExcelPart { File = file });
        }

        // ---- Qué es cada hoja ----
        private void SuggestUses()
        {
            foreach (var part in Parts)
                part.Use = part.Cash != null ? ExcelUse.Cash : part.Curve != null ? ExcelUse.Curve : part.Catalog == null ? ExcelUse.Ignore : GuessCatalog(part);
            // De cada tipo se usa la hoja más completa; las demás quedan disponibles por si el usuario prefiere otra.
            foreach (var group in Parts.Where(p => p.Catalog != null).GroupBy(p => p.Use))
                foreach (var extra in group.OrderByDescending(p => p.Catalog.HasPrices).ThenByDescending(p => p.Catalog.Valid.Count()).Skip(1)) extra.Use = ExcelUse.Ignore;
            if (Parts.Any(p => p.Use == ExcelUse.Program))
                foreach (var part in Parts.Where(p => p.Use == ExcelUse.Concepts)) part.Use = ExcelUse.Ignore;
        }

        private static ExcelUse GuessCatalog(ExcelPart part)
        {
            var items = part.Catalog.Valid.Where(c => c.Daily.Count > 0).ToList();
            if (items.Count == 0) return ExcelUse.Concepts;
            // Un libro exportado por Trazal trae las dos hojas; aquí el nombre de la hoja dice más que el del archivo.
            if (part.Sheet.Name == "Programa") return ExcelUse.Program;
            if (part.Sheet.Name == "Avance real") return ExcelUse.Progress;
            // El programa reparte el 100 % de cada concepto; el avance real va parcial y suele anotarse en pocos cortes.
            var complete = part.Catalog.Valid.Count(c => Math.Abs(c.DailyTotal - 1m) < 0.01m) / (decimal)part.Catalog.Valid.Count();
            var outside = items.Count(c => c.Start.HasValue && c.End.HasValue && (c.Daily.Keys.First() < c.Start || c.Daily.Keys.Last() > c.End)) / (decimal)items.Count;
            var name = ExcelCatalog.Normalize(Path.GetFileNameWithoutExtension(part.File) + " " + part.Sheet.Name);
            var file = ExcelCatalog.Normalize(Path.GetFileNameWithoutExtension(part.File));
            var says = Regex.IsMatch(file, "REAL|AVANCE|EJECUTAD") ? 1 : Regex.IsMatch(file, "PROGRAMA") ? -1 : Regex.IsMatch(name, "REAL|AVANCE|EJECUTAD") ? 1 : 0;
            if (says == 1) return ExcelUse.Progress;
            if (says == -1 && complete >= 0.5m) return ExcelUse.Program;
            return complete >= 0.9m && outside < 0.5m ? ExcelUse.Program : ExcelUse.Progress;
        }

        /// <summary>Cambia para qué se usa una hoja. Solo una puede ser el catálogo y solo una el avance real.</summary>
        public void Assign(ExcelPart part, ExcelUse use)
        {
            Func<ExcelUse, bool> isBase = u => u == ExcelUse.Program || u == ExcelUse.Concepts;
            foreach (var other in Parts.Where(p => p != part && p.Catalog != null))
                if ((isBase(use) && isBase(other.Use)) || (use == ExcelUse.Progress && other.Use == ExcelUse.Progress)) other.Use = ExcelUse.Ignore;
            part.Use = use;
        }

        public ExcelPart Base => Parts.FirstOrDefault(p => p.Use == ExcelUse.Program) ?? Parts.FirstOrDefault(p => p.Use == ExcelUse.Concepts) ?? Parts.FirstOrDefault(p => p.Use == ExcelUse.Progress);
        public ExcelPart Actual => Parts.FirstOrDefault(p => p.Use == ExcelUse.Progress);
        public IEnumerable<ExcelPart> CashParts => Parts.Where(p => p.Use == ExcelUse.Cash);

        /// <summary>Vuelve a leer los movimientos con las fechas de la obra, que ayudan a elegir el año.</summary>
        public void ReadCash(DateTime? start, DateTime? end, int? year = null)
        {
            foreach (var part in Parts.Where(p => p.Cash != null))
                part.Cash = ExcelMovements.Find(part.Sheet, start, end, year) ?? part.Cash;
        }

        // ---- Portada ----
        private void ReadCover(string file, CatalogSheet sheet)
        {
            var cover = new Cover { File = file };
            for (int r = 0; r < Math.Min(sheet.Rows.Count, 25); r++)
                for (int c = 0; c < Math.Min(sheet.Width, 30); c++)
                {
                    var cell = ExcelReading.Clean(sheet.Cell(r, c));
                    var colon = cell.IndexOf(':');
                    if (colon < 3 || colon > 30) continue;
                    var name = ExcelCatalog.Normalize(cell.Substring(0, colon));
                    var value = cell.Substring(colon + 1).Trim();
                    for (int next = c + 1; next < Math.Min(sheet.Width, c + 8) && value == ""; next++) value = ExcelReading.Clean(sheet.Cell(r, next));
                    if (value == "") continue;
                    DateTime date;
                    switch (name)
                    {
                        case "OBRA": case "NOMBREDELAOBRA": case "PROYECTO": if (value.Length > cover.Title.Length) cover.Title = value; break;
                        case "MUNICIPIO": case "UBICACION": cover.Place = value; break;
                        case "ALCANCE": cover.Place = value; break;
                        case "TIPODEOBRA": cover.Type = value; break;
                        case "IVADELAOBRA": decimal vat; if (ExcelReading.TryNumber(value.TrimEnd('%', ' '), out vat) && vat >= 0 && vat <= 100) cover.Vat = vat; break;
                        case "LOCALIDAD": if (cover.Place == "") cover.Place = value; break;
                        case "INICIO": case "FECHADEINICIO": if (ExcelReading.TryDate(value, out date)) cover.Start = date; break;
                        case "TERMINO": case "FECHADETERMINO": case "FIN": if (ExcelReading.TryDate(value, out date)) cover.End = date; break;
                        case "PLAZO": var plazo = Regex.Match(value, @"^(\d{1,4})\s*D[IÍ]AS", RegexOptions.IgnoreCase); if (plazo.Success) cover.Days = int.Parse(plazo.Groups[1].Value); break;
                    }
                }
            if (cover.Title != "" || cover.Start.HasValue || cover.End.HasValue) covers.Add(cover);
        }

        public WorkHints Hints()
        {
            var hints = new WorkHints();
            var ordered = covers.OrderBy(c => c.File == Base?.File ? 0 : 1).ToList();
            var title = ordered.Select(c => c.Title).OrderByDescending(t => t.Length).FirstOrDefault() ?? "";
            hints.Title = ExcelConcepts.Cut(title, 180);
            if (title.Length > 180) hints.Notes.Add("El nombre de la obra se recortó a 180 caracteres.");
            hints.Scope = ExcelConcepts.Cut(ordered.Select(c => c.Place).FirstOrDefault(p => p != "") ?? "", 240);
            var name = ExcelCatalog.Normalize(title);
            var types = new[] { "CAMINO|CARRETERA|PAVIMENT|BANQUETA|CALLE", "AGUAPOTABLE|DRENAJE|ALCANTARILLAD", "ESCUELA|AULA|ESCOLAR", "ELECTRIFICA|ALUMBRADO", "EDIFICI|VIVIENDA|CASAHABITACION" };
            var type = Array.FindIndex(types, t => Regex.IsMatch(name, t));
            if (type >= 0) hints.Type = Work.Types[type];
            hints.Type = ordered.Select(c => c.Type).FirstOrDefault(t => Work.Types.Contains(t)) ?? hints.Type;
            hints.Vat = ordered.Select(c => c.Vat).FirstOrDefault(v => v.HasValue);

            var dated = ordered.FirstOrDefault(c => c.Start.HasValue && c.End.HasValue && c.End >= c.Start);
            if (dated != null)
            {
                hints.Start = dated.Start; hints.End = dated.End;
                // Si el plazo escrito no cuadra, se confía en el término y en el plazo: así lo confirma el calendario del programa.
                var days = (dated.End.Value - dated.Start.Value).Days + 1;
                if (dated.Days > 0 && days != dated.Days)
                {
                    var start = dated.End.Value.AddDays(1 - dated.Days);
                    var first = Base?.Catalog.Valid.Where(c => c.Start.HasValue).Min(c => c.Start);
                    if (first >= start)
                    {
                        hints.Start = start;
                        hints.Notes.Add("El Excel dice que la obra inicia el " + ExcelPart.Day(dated.Start.Value) + ", pero su plazo de " + dated.Days + " días y sus conceptos corresponden al " + ExcelPart.Day(start) + ". Se usó esa fecha; puedes cambiarla.");
                    }
                    else hints.Notes.Add("El plazo del Excel (" + dated.Days + " días) no coincide con sus fechas (" + days + " días). Revisa el inicio y el término.");
                }
            }
            // La obra debe abarcar las fechas de todos sus conceptos.
            var dates = Base == null ? new List<DateTime>() : Base.Catalog.Valid.SelectMany(Period).ToList();
            if (dates.Count > 0)
            {
                if (!hints.Start.HasValue || dates.Min() < hints.Start) { if (hints.Start.HasValue) hints.Notes.Add("El inicio se adelantó al " + ExcelPart.Day(dates.Min()) + " para incluir todos los conceptos."); hints.Start = dates.Min(); }
                if (!hints.End.HasValue || dates.Max() > hints.End) { if (hints.End.HasValue) hints.Notes.Add("El término se extendió al " + ExcelPart.Day(dates.Max()) + " para incluir todos los conceptos."); hints.End = dates.Max(); }
            }
            return hints;
        }

        /// <summary>Fechas que la obra debe abarcar para incluir este concepto. Vacío si el Excel no las trae.</summary>
        public IEnumerable<DateTime> Period(DetectedConcept c)
        {
            if (c.Start.HasValue) yield return c.Start.Value;
            if (c.End.HasValue) yield return c.End.Value;
            // Solo el calendario de un programa define cuándo se planeó; el avance real puede quedar fuera.
            if (Base?.Use == ExcelUse.Program && c.Daily.Count > 0) { yield return c.Daily.Keys.First(); yield return c.Daily.Keys.Last(); }
        }

        // ---- Curva S del usuario ----
        private static List<CurveCheck> ReadCurve(CatalogSheet sheet)
        {
            List<CurveCheck> best = null;
            for (int row = 0; row < Math.Min(sheet.Rows.Count, 200); row++)
            {
                var names = sheet.Rows[row].Select(c => c.Length > 40 ? "" : ExcelCatalog.Normalize(c)).ToArray();
                Func<string, int> find = pattern => Array.FindIndex(names, n => Regex.IsMatch(n, "^(" + pattern + ")"));
                int planned = find("PROGRAMA|PLANEADO|VALORPLANEADO"), spent = find("CONTADOR|COSTOREAL|COSTOACTUAL|GASTO"), earned = find("VALORGANADO|EJECUTADO|AVANCE");
                if (planned < 0 || spent < 0 || earned < 0) continue;
                var found = new List<CurveCheck>();
                for (int r = row + 1; r < sheet.Rows.Count; r++)
                {
                    DateTime date = default(DateTime);
                    var dated = false;
                    for (int c = 0; c < planned && !dated; c++) dated = ExcelReading.TryLastDate(sheet.Cell(r, c), out date) || ExcelReading.TryDate(sheet.Cell(r, c), out date);
                    decimal? p = ExcelReading.NumberOrNull(sheet.Cell(r, planned)), s = ExcelReading.NumberOrNull(sheet.Cell(r, spent)), e = ExcelReading.NumberOrNull(sheet.Cell(r, earned));
                    if (dated && p.HasValue && s.HasValue && e.HasValue) found.Add(new CurveCheck { Date = date, Planned = p.Value, Spent = s.Value, Earned = e.Value });
                    else if (found.Count > 0) break;
                }
                // Solo sirve la tabla acumulada: el valor ganado nunca baja de un corte al siguiente.
                if (found.Count < 2 || found.Zip(found.Skip(1), (a, b) => a.Earned <= b.Earned && a.Date < b.Date).Any(ok => !ok)) continue;
                if (best == null || found.Count > best.Count) best = found;
            }
            return best;
        }

        // ---- Construcción ----
        /// <summary>Reparto por día de un concepto. Con calendario conserva el del Excel; sin él reparte parejo entre sus fechas.</summary>
        public static void Schedule(Concept concept, DetectedConcept source, bool useDays, List<PlannedDay> plan, List<PlannedAmount> amounts)
        {
            var total = useDays ? source.DailyTotal : 0m;
            if (total <= 0) { plan.AddRange(Scheduling.Distribute(concept, concept.PlannedStartDate, concept.PlannedEndDate)); return; }
            // Se respetan los pesos del Excel si el concepto vale lo mismo; si cambió, el reparto se ajusta a su importe actual.
            var same = Math.Abs(total - 1m) < 0.01m && Math.Abs(concept.Amount - source.SourceAmount) <= Math.Max(1m, source.SourceAmount * 0.001m);
            decimal part = 0m, quantity = 0m;
            var money = new List<PlannedAmount>();
            var last = source.Daily.Keys.Last();
            foreach (var day in source.Daily)
            {
                part += day.Value;
                // Se redondea el acumulado, no cada día: así el total siempre es exacto.
                var reached = day.Key == last ? concept.Quantity : Math.Min(concept.Quantity, decimal.Round(concept.Quantity * part / total, 4, MidpointRounding.AwayFromZero));
                if (reached > quantity) plan.Add(new PlannedDay { ConceptId = concept.Id, Date = day.Key, Quantity = reached - quantity });
                quantity = reached;
                money.Add(new PlannedAmount { ConceptId = concept.Id, Date = day.Key, Amount = Budget.Round(same ? day.Value * source.SourceAmount : day.Value / total * concept.Amount) });
            }
            // El Excel recorta centavos en cada día; la diferencia se ajusta en el último.
            money[money.Count - 1].Amount += concept.Amount - money.Sum(m => m.Amount);
            if (concept.Amount > 0 && money.All(m => m.Amount > 0)) amounts.AddRange(money);
        }

        /// <summary>Cortes acumulados de avance a partir de lo ejecutado cada día.</summary>
        public static List<ProgressEntry> Cuts(Concept concept, DetectedConcept source, DateTime today)
        {
            var result = new List<ProgressEntry>();
            decimal part = 0m, previous = 0m;
            foreach (var day in source.Daily.Where(d => d.Key <= today.Date))
            {
                part += day.Value;
                var quantity = part >= 0.99995m ? concept.Quantity : decimal.Round(concept.Quantity * part, 10, MidpointRounding.AwayFromZero);
                if (quantity <= previous) continue;
                result.Add(new ProgressEntry { ConceptId = concept.Id, Date = day.Key, Quantity = quantity, Note = "Importado de Excel" });
                previous = quantity;
            }
            return result;
        }

        /// <summary>Arma la obra con lo que el usuario dejó seleccionado. No guarda nada.</summary>
        public WorkImport Build(Work work, ICollection<DetectedConcept> concepts, ICollection<DetectedConcept> progress, IEnumerable<DetectedMovement> movements, bool program, bool freeze, DateTime today)
        {
            work.Validate();
            var hasProgress = progress != null && progress.Count > 0;
            var result = new WorkImport { Work = work, Freeze = concepts.Count > 0 && (hasProgress || (program && freeze)) };
            var schedule = program || hasProgress;
            var useDays = program && Base?.Use == ExcelUse.Program;
            var saved = new Dictionary<DetectedConcept, Concept>();
            foreach (var item in concepts)
            {
                var dates = Period(item).ToList();
                var concept = item.ToConcept(work.Id, dates.Count == 0 ? work.StartDate : dates.Min(), dates.Count == 0 ? work.EndDate : dates.Max());
                Rules.ValidateConceptRange(work, concept);
                saved.Add(item, concept);
                result.Concepts.Add(concept);
                if (schedule) Schedule(concept, item, useDays, result.Plan, result.Amounts);
            }
            // Las cantidades por día ya reproducen el importe con diferencias de centavos. Si la obra es muy grande se
            // guarda solo el reparto que no se puede deducir de ellas, para que siga cabiendo en la sincronización.
            if (result.Plan.Count + result.Amounts.Count > MaxScheduleRows)
            {
                var exact = result.Concepts.Where(c => c.UnitPrice * 0.00005m > 1m).Select(c => c.Id).ToList();
                var keep = new HashSet<string>(exact);
                result.Amounts.RemoveAll(a => !keep.Contains(a.ConceptId));
            }
            if (hasProgress)
                foreach (var pair in ExcelConcepts.Match(progress, concepts, c => c.SourceCode, c => c.Description, c => c.Quantity))
                    result.Progress.AddRange(Cuts(saved[pair.Value], pair.Key, today));
            result.Movements.AddRange(movements.Select(m => m.ToMovement(work.Id)));
            return result;
        }
        private const int MaxScheduleRows = 4000;

        /// <summary>Compara la obra armada con la Curva S que el usuario ya tenía. Devuelve textos listos para mostrar.</summary>
        public List<string> Compare(WorkImport import)
        {
            var notes = new List<string>();
            var checks = Parts.Where(p => p.Use == ExcelUse.Curve).SelectMany(p => p.Curve).OrderBy(c => c.Date).ToList();
            if (checks.Count == 0 || import.Concepts.Count == 0) return notes;
            var points = Performance.Calculate(import.Concepts, import.Plan, import.Progress, import.Movements.OfType<Expense>().ToList(),
                checks[checks.Count - 1].Date, import.Work.StartDate, import.Work.EndDate, import.Amounts).Points;
            Action<string, bool, Func<CurveCheck, decimal>, Func<CurvePoint, decimal>> compare = (name, available, theirs, ours) =>
            {
                if (!available) return;
                var different = checks.Select(c => new { Check = c, Value = points.Where(p => p.Date <= c.Date).Select(ours).LastOrDefault() })
                    .Where(x => Math.Abs(x.Value - theirs(x.Check)) > Math.Max(1m, Math.Abs(theirs(x.Check)) * 0.0001m)).ToList();
                var text = name + ": " + (checks.Count - different.Count) + " de " + checks.Count + " cortes coinciden con tu Curva S.";
                if (different.Count > 0)
                {
                    var first = different[0];
                    text += " Primera diferencia, " + ExcelPart.Day(first.Check.Date) + ": tu Excel " + ExcelConcepts.Money(theirs(first.Check)) + ", Trazal " + ExcelConcepts.Money(first.Value) + ".";
                    // Casi siempre es un renglón que no se sumó en el Excel: decir cuál ahorra buscarlo.
                    var gap = first.Value - theirs(first.Check);
                    var cause = import.Movements.OfType<Expense>().FirstOrDefault(m => name == "Gastado" && m.Amount == Budget.Round(gap) && m.Date <= first.Check.Date);
                    if (cause != null) text += " Parece que a tu Curva S le falta «" + cause.Description + "» (" + ExcelConcepts.Money(cause.Amount) + ").";
                }
                notes.Add(text);
            };
            compare("Programado", import.Plan.Count > 0, c => c.Planned, p => p.Planned);
            compare("Ejecutado", import.Progress.Count > 0, c => c.Earned, p => p.Earned ?? 0m);
            compare("Gastado", import.Movements.OfType<Expense>().Any(), c => c.Spent, p => p.Spent ?? 0m);
            return notes;
        }
    }
}
