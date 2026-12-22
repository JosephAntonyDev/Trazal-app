using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Tests
{
    // Lo que se entrega fuera de Trazal: los libros de Excel, sus nombres y las divisiones de la gráfica.
    internal static partial class Program
    {
        private static LocalStore ExportFixture(string file)
        {
            var db = new LocalStore(file);
            DateTime start = DateTime.Today.AddDays(-20), end = DateTime.Today.AddDays(9);
            var work = new Work { Title = "Camino rural de prueba, tramo norte", Scope = "Km 0+000 al 2+500", Type = Work.Types.Last(), Vat = 16, StartDate = start, EndDate = end };
            db.SaveWork(work);
            var items = new[]
            {
                new Concept { WorkId = work.Id, Code = "0007", Description = "Trazo y nivelación <con> \"equipo\" & estadal", Unit = "m²", Quantity = 1200.5m, UnitPrice = 12.3456m, PlannedStartDate = start, PlannedEndDate = start.AddDays(6) },
                new Concept { WorkId = work.Id, Code = "T-02", Description = "=Excavación a cielo abierto\nincluye afine", Unit = "m³", Quantity = 340, UnitPrice = 187.5m, PlannedStartDate = start.AddDays(3), PlannedEndDate = start.AddDays(16) },
                new Concept { WorkId = work.Id, Code = "T-03", Description = "Base hidráulica", Unit = "m³", Quantity = 0.3333m, UnitPrice = 90000, PlannedStartDate = start.AddDays(12), PlannedEndDate = end }
            };
            foreach (var c in items) { db.SaveConcept(c); db.SavePlan(work.Id, c.Id, Scheduling.Distribute(c, c.PlannedStartDate, c.PlannedEndDate)); }
            // Un concepto con el dinero repartido aparte de las cantidades.
            db.SaveAmounts(work.Id, items[1].Id, Scheduling.DistributeMoney(items[1], start.AddDays(5), start.AddDays(8)));
            db.FreezeProgram(work.Id);
            db.AddProgress(work.Id, new ProgressEntry { ConceptId = items[0].Id, Date = start.AddDays(2), Quantity = 400.25m, Note = "Primer tramo" });
            db.AddProgress(work.Id, new ProgressEntry { ConceptId = items[0].Id, Date = start.AddDays(7), Quantity = 1200.5m });
            db.AddProgress(work.Id, new ProgressEntry { ConceptId = items[1].Id, Date = start.AddDays(9), Quantity = 90 });
            db.SaveIncome(new Income { WorkId = work.Id, Date = start, Category = Income.Categories.First(), Description = "Anticipo del contrato", Amount = 30000, Vat = 16 });
            db.SaveIncome(new Income { WorkId = work.Id, Date = start.AddDays(10), Category = Income.Categories.Last(), Description = "Primer corte", Amount = 12000.55m });
            db.SaveExpense(new Expense { WorkId = work.Id, Date = start.AddDays(1), Category = "Materiales", Description = "Cemento y varilla", Amount = 8000.10m, Vat = 16 });
            db.SaveExpense(new Expense { WorkId = work.Id, Date = start.AddDays(4), Category = "Central · Servicios", Description = "Luz de la oficina", Amount = 450, Vat = 8 });
            db.SaveExpense(new Expense { WorkId = work.Id, Date = start.AddDays(4), Category = "Servicios", Description = "=1+1 no es fórmula", Amount = 999.99m });
            return db;
        }

        private static string SheetXml(string file, string name)
        {
            var index = ExcelCatalog.Read(file).FindIndex(s => s.Name == name) + 1;
            using (var zip = ZipFile.OpenRead(file))
            using (var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet" + index + ".xml").Open())) return reader.ReadToEnd();
        }

        private static void ExportTests(string folder)
        {
            Directory.CreateDirectory(folder);
            var db = ExportFixture(Path.Combine(folder, "export.db"));
            var work = db.GetWorks().Single();
            var file = Path.Combine(folder, "obra.xlsx");
            var report = WorkReport.Read(db, work.Id, DateTime.Today);

            Check("La obra completa exportada se vuelve a importar con los mismos números", () =>
            {
                ExcelReport.WriteWork(report, file);
                Equal("Resumen|Presupuesto|Programa|Avance real|Registros de avance|Curva S|Avance por concepto|Cobros|Gastos|Flujo por mes", string.Join("|", ExcelCatalog.Read(file).Select(s => s.Name)));
                var excel = ExcelWork.Read(new[] { file });
                var hints = excel.Hints();
                Equal(work.Title, hints.Title); Equal(work.Scope, hints.Scope); Equal(work.Type, hints.Type);
                Equal((decimal?)16m, hints.Vat); Equal((DateTime?)work.StartDate, hints.Start); Equal((DateTime?)work.EndDate, hints.End);
                Equal(0, hints.Notes.Count);
                var progress = excel.Parts.Single(p => p.Use == ExcelUse.Progress).Catalog.Valid.ToList();
                Equal(ExcelUse.Program, excel.Base.Use);
                var import = excel.Build(new Work { Title = hints.Title, Type = hints.Type, Scope = hints.Scope, Vat = hints.Vat, StartDate = hints.Start.Value, EndDate = hints.End.Value },
                    excel.Base.Catalog.Valid.ToList(), progress, excel.CashParts.SelectMany(p => p.Cash.Movements), true, true, DateTime.Today);
                var copy = new LocalStore(Path.Combine(folder, "copia.db"));
                copy.ImportWork(import);
                WorkData before = db.ReadWorkData(work.Id), after = copy.ReadWorkData(copy.GetWorks().Single().Id);
                Func<WorkData, string> concepts = d => string.Join("|", d.Concepts.Select(c => c.Code + ";" + c.Unit + ";" + c.Quantity.ToString("0.####") + ";" + c.UnitPrice.ToString("0.####") + ";" + c.PlannedStartDate.ToString("s") + ";" + c.PlannedEndDate.ToString("s")));
                Equal(concepts(before), concepts(after));
                Func<WorkData, string> money = d => string.Join("|", d.Incomes.Cast<Movement>().Concat(d.Expenses).OrderBy(m => m.Date).ThenBy(m => m.Amount).Select(m => m.Date.ToString("s") + ";" + m.Category + ";" + m.Description + ";" + m.Amount.ToString("0.00") + ";" + m.Vat.ToString("0.##")));
                Equal(money(before), money(after));
                foreach (var cut in new[] { work.StartDate.AddDays(2), work.StartDate.AddDays(6), work.StartDate.AddDays(9), DateTime.Today, work.EndDate })
                {
                    PerformanceSnapshot a = WorkReport.Read(db, work.Id, cut).Performance, b = WorkReport.Read(copy, after.Work.Id, cut).Performance;
                    Equal(a.Planned, b.Planned); Equal(a.Earned, b.Earned); Equal(a.Spent, b.Spent);
                }
            });
            Check("El presupuesto exportado trae fórmulas, IVA y claves con ceros", () =>
            {
                var path = Path.Combine(folder, "presupuesto.xlsx");
                ExcelReport.WriteBudget(new[] { db.ReadWorkData(work.Id, WorkParts.Concepts) }, path);
                var sheet = ExcelCatalog.Read(path).Single();
                Equal("0007", sheet.Cell(4, 0));
                var totals = Budget.Calculate(db.GetConcepts(work.Id), 16);
                Equal(totals.Subtotal, decimal.Parse(sheet.Cell(7, 5), System.Globalization.CultureInfo.InvariantCulture));
                Equal(totals.Total.Value, decimal.Parse(sheet.Cell(9, 5), System.Globalization.CultureInfo.InvariantCulture));
                Equal(true, SheetXml(path, "Presupuesto").Contains("<f>ROUND(D5*E5,2)</f>"));
                var other = new Work { Title = "Sin IVA definido", Type = Work.Types[0] };
                var second = new LocalStore(Path.Combine(folder, "varias.db")); second.SaveWork(other); second.SaveWork(new Work { Title = "Otra", Type = Work.Types[0], Vat = 8 });
                ExcelReport.WriteBudget(second.ReadAllWorkData(WorkParts.Concepts), path);
                Equal("Obras|Conceptos", string.Join("|", ExcelCatalog.Read(path).Select(s => s.Name)));
            });
            Check("Lo que escribe el usuario nunca se convierte en fórmula", () =>
            {
                foreach (var name in new[] { "Gastos", "Presupuesto", "Programa" })
                {
                    var xml = SheetXml(file, name);
                    Equal(false, xml.Contains("<f>1+1") || xml.Contains("<f>=") || xml.Contains("<f>Excavación"));
                }
                Equal(true, SheetXml(file, "Gastos").Contains("=1+1 no es fórmula"));
            });
            Check("Exporta obras vacías, sin avances y de varios años", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "extremos.db"));
                var empty = new Work { Title = "Vacía \u0001 _x0041_ 🏗", Type = Work.Types[0] }; store.SaveWork(empty);
                var path = Path.Combine(folder, "extremos.xlsx");
                ExcelReport.WriteWork(WorkReport.Read(store, empty.Id, DateTime.Today), path); ExcelReport.WriteCurve(WorkReport.Read(store, empty.Id, DateTime.Today), path);
                var start = new DateTime(2024, 1, 1);
                var longWork = new Work { Title = "Presa", Type = Work.Types[0], StartDate = start, EndDate = start.AddYears(4) }; store.SaveWork(longWork);
                var c = Item(longWork.Id, 5000, 10); c.PlannedStartDate = start; c.PlannedEndDate = longWork.EndDate; store.SaveConcept(c);
                store.SavePlan(longWork.Id, c.Id, Scheduling.Distribute(c, start, longWork.EndDate)); store.FreezeProgram(longWork.Id);
                ExcelReport.WriteWork(WorkReport.Read(store, longWork.Id, start.AddDays(-30)), path);
                var program = ExcelCatalog.Read(path).Single(s => s.Name == "Programa");
                Equal(true, program.Width < 230);
                var detected = ExcelConcepts.Find(program).Valid.Single();
                Equal(1m, decimal.Round(detected.DailyTotal, 6)); Equal(start, detected.Daily.Keys.First()); Equal(longWork.EndDate, detected.Daily.Keys.Last());
            });
            Check("Con el archivo abierto en otro programa, avisa y conserva el anterior", () =>
            {
                var path = Path.Combine(folder, "abierto.xlsx"); File.WriteAllText(path, "anterior");
                var shell = new ShellViewModel(db);
                Func<bool> export = () =>
                {
                    var result = false;
                    Await(async () => result = await shell.ExportTo(ExportKind.Budget, work, DateTime.Today, path));
                    return result;
                };
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) Equal(false, export());
                Equal(true, shell.Status.Contains("ciérralo")); Equal("anterior", File.ReadAllText(path)); Equal(false, shell.IsBusy);
                Equal(true, export()); Equal(1, ExcelCatalog.Read(path).Count);
            });
            Check("Un archivo dañado se explica en español, sin cambiar nada", () =>
            {
                var broken = Path.Combine(folder, "roto.xlsx"); File.WriteAllText(broken, "esto no es un libro de Excel");
                Func<Action, string> message = action => { try { action(); return ""; } catch (ArgumentException ex) { return ex.Message; } };
                Equal(true, message(() => ExcelWork.Read(new[] { broken })).Contains("dañado o no es de Excel"));
                Equal(true, message(() => db.PrepareRestore(broken)).Contains("no es un respaldo de Trazal"));
                Equal(0, Directory.GetDirectories(folder, "restore-*").Length); Equal(1, db.GetWorks().Count);
                var shell = new ShellViewModel(db);
                Await(async () => Equal(false, await shell.ExportTo(ExportKind.Work, work, DateTime.Today, Path.Combine(folder, "no-existe", "x.xlsx"))));
                Equal(true, shell.Status.Contains("esa carpeta ya no está disponible"));
            });
            Check("Capturar un avance anterior no retrocede la fecha de corte", () =>
            {
                var shell = new ShellViewModel(db); shell.OpenAvanceReal(work, DateTime.Today);
                var page = (AvanceRealViewModel)shell.Page;
                Action<DateTime, string> capture = (day, quantity) =>
                {
                    shell.CaptureAvance(page, db.GetConcepts(work.Id).Single(c => c.Code == "T-02"));
                    var form = shell.Dialog; form.Fields.Single(f => f.Key == "date").Value = day.ToString("yyyy-MM-dd"); form.Fields.Single(f => f.Key == "quantity").Value = quantity;
                    form.Save.Execute(null); Equal(true, shell.Dialog == null);
                };
                capture(DateTime.Today.AddDays(-5), "120"); Equal((DateTime?)DateTime.Today, page.CutDate);
                page.CutDate = DateTime.Today.AddDays(-4); capture(DateTime.Today.AddDays(-1), "150"); Equal((DateTime?)DateTime.Today.AddDays(-1), page.CutDate);
            });
            Check("Avance real dice qué va atrasado, filtra y no ofrece capturar lo terminado", () =>
            {
                var shell = new ShellViewModel(db); shell.OpenAvanceReal(work, DateTime.Today);
                var page = (AvanceRealViewModel)shell.Page;
                Func<string, AvanceConceptRow> row = code => page.ConceptRows.Single(r => r.Code == code);
                Equal(ConceptStatus.Done, row("0007").Status); Equal(ConceptStatus.Late, row("T-02").Status); Equal(ConceptStatus.Late, row("T-03").Status);
                Equal(true, row("T-03").StatusNote.StartsWith("Debía iniciar")); Equal(true, page.Reading.StartsWith("La obra va atrasada"));
                // Los mismos totales que la Curva S.
                var snapshot = WorkReport.Read(db, work.Id, DateTime.Today).Performance;
                Equal(snapshot.Earned, page.ConceptRows.Sum(r => r.ExecutedAmount)); Equal(snapshot.Planned, page.ConceptRows.Sum(r => r.PlannedAmount));
                Equal("Todos (3)|Atrasados (2)|En tiempo (0)|Adelantados (0)|Por iniciar (0)|Terminados (1)", string.Join("|", page.Filters.Select(f => f.Label)));
                page.Filters.Single(f => f.Status == ConceptStatus.Late).Select.Execute(null); Equal(2, page.VisibleRows.Count);
                page.Search = "BASE HIDRAULICA"; Equal("T-03", page.VisibleRows.Single().Code); Equal(0, page.VisibleHistory.Count);
                page.Search = "nada"; Equal(true, page.ShowNoMatches); page.ClearFilters.Execute(null); Equal(3, page.VisibleRows.Count); Equal(false, page.ShowNoMatches);
                // Con un corte anterior el concepto aparece en proceso, pero ya se midió completo.
                page.CutDate = work.StartDate.AddDays(3);
                Equal(true, row("0007").Status != ConceptStatus.Done); Equal(false, row("0007").CanCapture); Equal(false, row("0007").Capture.CanExecute(null));
                Equal(null, row("0007").ActualDates.EndDate); Equal(true, page.HistoryEntries.Any(h => h.AfterCut) && page.HistoryEntries.Any(h => !h.AfterCut));
                page.CutDate = work.StartDate.AddDays(-1); Equal(true, page.ConceptRows.All(r => r.Status == ConceptStatus.Pending)); Equal(true, page.Reading.Contains("aún no debía comenzar"));
            });
            Check("El calendario de avance muestra el porcentaje medido y los días programados", () =>
            {
                var shell = new ShellViewModel(db); shell.OpenAvanceReal(work, DateTime.Today);
                var row = ((AvanceRealViewModel)shell.Page).ConceptRows.Single(r => r.Code == "0007");
                Equal(TimelineCellState.ProgressRecorded, row.TimelineState(work.StartDate.AddDays(2))); Equal("33.3 %", row.TimelineText(work.StartDate.AddDays(2)));
                Equal(TimelineCellState.PlannedDay, row.TimelineState(work.StartDate)); Equal(TimelineCellState.NoProgress, row.TimelineState(work.EndDate));
                Equal(true, row.TimelineDescription(work.StartDate.AddDays(2)).Contains("Primer tramo"));
                Equal(99.9m, AvanceConceptRow.Share(9999.9m, 10000m)); Equal(0.1m, AvanceConceptRow.Share(0.01m, 10000m)); Equal(100m, AvanceConceptRow.Share(5m, 5m)); Equal(0m, AvanceConceptRow.Share(1m, 0m));
            });
            Check("La captura anticipa en cuánto quedará el concepto", () =>
            {
                var shell = new ShellViewModel(db); shell.OpenAvanceReal(work, DateTime.Today);
                shell.CaptureAvance((AvanceRealViewModel)shell.Page, db.GetConcepts(work.Id).Single(c => c.Code == "T-02"));
                var form = shell.Dialog; Equal(true, form.SummaryText.StartsWith("Al ") && form.SummaryText.Contains(" lleva "));
                form.Fields.Single(f => f.Key == "quantity").Value = "170"; Equal(true, form.SummaryText.StartsWith("Quedará en 50 %"));
                form.Fields.Single(f => f.Key == "quantity").Value = "9999"; Equal(false, form.SummaryText.StartsWith("Quedará"));
                form.Fields.Single(f => f.Key == "mode").Value = "Completar al 100 %"; Equal(true, form.SummaryText.StartsWith("Quedará en 100 %"));
                Equal(true, form.Save.CanExecute(null)); form.Cancel.Execute(null);
            });
            Check("Los nombres de archivo se entienden y siempre son válidos", () =>
            {
                var day = new DateTime(2026, 12, 22);
                Equal("Camino a la presa - Obra completa - 2026-12-22.xlsx", ShellViewModel.ExportName(ExportKind.Work, new Work { Title = "Camino a la: presa?" }, day));
                Equal("Obra - Curva S - 2026-12-22.pdf", ShellViewModel.ExportName(ExportKind.Pdf, new Work { Title = "..." }, day));
                Equal("Trazal - Presupuesto - 2026-12-22.xlsx", ShellViewModel.ExportName(ExportKind.Budget, null, day));
                Equal(true, ShellViewModel.ExportName(ExportKind.Curve, new Work { Title = new string('x', 180) }, day).Length < 100);
            });
            Check("Los ejes de la gráfica usan divisiones redondas", () =>
            {
                Equal("0|2500000|5000000|7500000|10000000|12500000", string.Join("|", ChartScale.Money(10952313.70m).Select(v => v.ToString("0"))));
                Equal("0|0.2|0.4|0.6|0.8", string.Join("|", ChartScale.Money(0.8m).Select(v => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))));
                foreach (var max in new[] { 0m, 0.01m, 1m, 99.99m, 1000m, 123456.78m, 999999999.99m })
                { var ticks = ChartScale.Money(max); Equal(true, ticks.Last() >= max && ticks.Length >= 2 && ticks.Length <= 6); }
                var start = new DateTime(2026, 1, 15);
                foreach (var days in new[] { 0, 1, 9, 45, 110, 700, 4000 }) { var dates = ChartScale.Dates(start, start.AddDays(days), 8); Equal(true, dates.Count >= 1 && dates.Count <= 8 && dates.First() >= start && dates.Last() <= start.AddDays(days)); }
            });
            Check("Sin avance registrado no se reporta atraso y un corte lejano no aplasta la curva", () =>
            {
                var c = Item(work.Id, 10, 100); c.PlannedStartDate = new DateTime(2026, 1, 1); c.PlannedEndDate = new DateTime(2026, 1, 10);
                var plan = Scheduling.Distribute(c, c.PlannedStartDate, c.PlannedEndDate);
                var none = Performance.Calculate(new[] { c }, plan, new ProgressEntry[0], new Expense[0], new DateTime(2027, 1, 1), c.PlannedStartDate, c.PlannedEndDate);
                Equal((decimal?)null, none.Spi); Equal((decimal?)null, none.Cpi);
                var points = none.RelevantPoints(c.PlannedEndDate);
                Equal(true, points.Count <= 12); Equal(new DateTime(2027, 1, 1), points.Last().Date); Equal(1000m, points.Last().Planned);
            });
        }
    }
}
