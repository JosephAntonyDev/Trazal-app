using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;

namespace Trazal.Tests
{
    // Libros inventados con la misma forma que los de una obra real: portada, partidas, totales y un día por columna.
    internal static partial class Program
    {
        private static readonly DateTime ExcelStart = new DateTime(2026, 3, 2);

        private static CatalogSheet Sheet(string name, params object[][] rows)
        {
            var sheet = new CatalogSheet { Name = name, Width = rows.Max(r => r.Length) };
            foreach (var row in rows)
                sheet.Rows.Add(row.Select(v => v == null ? "" : v is DateTime ? ((DateTime)v).ToString("MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)).ToArray());
            return sheet;
        }

        private static object[] Line(object[] head, params object[] days) => head.Concat(days).ToArray();

        // Cinco días; el importe completo va debajo del término y el reparto diario, en el mismo renglón.
        private static CatalogSheet ProgramSheet(bool actual = false)
        {
            var days = Enumerable.Range(0, 5).Select(i => (object)ExcelStart.AddDays(i)).ToArray();
            DateTime a = ExcelStart, b = ExcelStart.AddDays(4);
            Func<double, double[], object[]> money = (total, parts) => Line(new object[] { null, null, null, null, null, null, total }, parts.Select(p => p == 0 ? null : (object)(total * p)).ToArray());
            double[] full = { .2, .2, .2, .2, .2 }, half = { 0, .25, 0, .25, 0 }, late = { 0, 0, 0, .5, .5 }, none = { 0, 0, 0, 0, 0 };
            return Sheet("Programa x Concepto",
                new object[] { "PROGRAMA DE MONTOS" },
                new object[] { "OBRA:", null, "REHABILITACIÓN DEL CAMINO DE PRUEBA" },
                new object[] { "MUNICIPIO:", null, "Villa Ejemplo", null, null, "INICIO:", ExcelStart.AddMonths(-1) },
                new object[] { "PLAZO:", null, "5 DIAS NATURALES", null, null, "TERMINO:", b },
                Line(new object[] { "No. ORDEN", "CODIGO", "CONCEPTO (DESCRIPCION)", "CANTIDAD", "UNIDAD", "INICIO", "TERMINO" }, days),
                new object[] { null, null, "TERRACERIAS" },
                new object[] { 1, "T-1", "Excavación en caja", 10, "m3", a, b }, money(1000, actual ? half : full),
                new object[] { 2, "T-2", "Acarreo del primer tramo", 3, "m3", a, b }, money(100, actual ? none : full),
                new object[] { null, "CODIGO", "CONCEPTO (DESCRIPCION)", "CANTIDAD", "UNIDAD" },
                new object[] { null, null, "PAVIMENTOS" },
                new object[] { 3, "T-2", "Acarreo de la carpeta", 8, "m3", a.AddDays(3), b }, money(400, actual ? none : late),
                new object[] { null, null, "TOTAL", null, null, null, 1500 },
                new object[] { null, null, "ACUMULADO", null, null, null, 1500 });
        }

        private static CatalogSheet CashSheet()
        {
            // Marzo y abril con un día por columna; el título conserva un año viejo y la última columna trae el correcto.
            var months = new object[64]; months[1] = "MARZO"; months[32] = "ABRIL"; months[62] = new DateTime(2026, 5, 1);
            var numbers = new object[64]; for (int i = 0; i < 31; i++) numbers[i + 1] = i + 1; for (int i = 0; i < 30; i++) numbers[i + 32] = i + 1; numbers[62] = 1;
            Func<string, Dictionary<int, double>, object[]> row = (label, values) => { var r = new object[64]; r[0] = label; foreach (var v in values) r[v.Key] = v.Value; return r; };
            Func<int, double, Dictionary<int, double>> on = (column, value) => new Dictionary<int, double> { { column, value } };
            return Sheet("FLUJO DE EFECTIVO", new object[] { "FLUJO DE EFECTIVO AÑO 2023" }, months, numbers,
                new object[] { "VENTAS" }, row("ANTICIPOS", on(2, 500)), row("ESTIMACION UNO", on(33, 700)), row("SUMA INGRESOS", new Dictionary<int, double> { { 2, 500 }, { 33, 700 } }),
                new object[] { "COSTO DIRECTO" }, new object[] { "COSTO DE MATERIAL" }, row("CEMENTO", new Dictionary<int, double> { { 3, 100.505 }, { 34, 50 } }), row("", on(3, 100.505)),
                new object[] { "GASTOS DE OFICINA CENTRAL" }, new object[] { "SEGUROS Y FIANZAS" }, row("FIANZA DE CUMPLIMIENTO", on(5, 20)),
                new object[] { "GASTOS DE OFICINA DE CAMPO" }, new object[] { "GASTOS DE OFICINA" }, row("PAPELERIA", on(6, 7)), row("TOTAL GASTOS", on(6, 7)));
        }

        private static ExcelWork Books(params object[] files)
            => ExcelWork.From(Enumerable.Range(0, files.Length / 2).Select(i => new KeyValuePair<string, List<CatalogSheet>>((string)files[i * 2], new List<CatalogSheet> { (CatalogSheet)files[i * 2 + 1] })));

        /// <summary>Espera como lo hace la ventana: sin bloquear el hilo de la pantalla.</summary>
        private static void Await(Func<Task> action)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                var task = action();
                var frame = new DispatcherFrame();
                task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
                if (!task.IsCompleted) Dispatcher.PushFrame(frame);
                task.GetAwaiter().GetResult();
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        private static void ImportTests(string folder)
        {
            Check("Los conceptos se detectan solos e ignoran portada, partidas, encabezados repetidos y totales", () =>
            {
                var found = ExcelConcepts.Find(ProgramSheet());
                Equal("T-1,T-2,T-2-2", string.Join(",", found.Concepts.Select(c => c.Code)));
                Equal("TERRACERIAS,TERRACERIAS,PAVIMENTOS", string.Join(",", found.Concepts.Select(c => c.Section)));
                Equal("1000.00,100.00,400.00", string.Join(",", found.Concepts.Select(c => c.Amount.ToString("0.00", CultureInfo.InvariantCulture))));
                Equal(33.3333m, found.Concepts[1].UnitPrice);
                Equal(true, found.Concepts.All(c => Math.Abs(c.DailyTotal - 1m) < 0.000001m));
                Equal(true, found.Concepts[2].Notes[0].Contains("T-2-2"));
            });

            Check("Un catálogo con precios, sin clave o con encabezado en dos renglones también se reconoce", () =>
            {
                var found = ExcelConcepts.Find(Sheet("Presupuesto",
                    new object[] { "PRESUPUESTO DE OBRA" },
                    new object[] { "CLAVE", "DESCRIPCIÓN", "UNIDAD", "CANTIDAD", "PRECIO", "IMPORTE" },
                    new object[] { null, null, null, null, "UNITARIO", null },
                    new object[] { "A-1", "Concreto", "m3", 2, 1500.123456, 3000.25 },
                    new object[] { null, "Limpieza", "lote", 1, 800, 800 },
                    new object[] { "A-3", "Sin volumen", "m3", "por definir", 10, null },
                    new object[] { null, "SUBTOTAL", null, null, null, 3800.25 },
                    new object[] { null, "IVA 16 %", null, null, null, 608.04 }));
                Equal(3, found.Concepts.Count);
                Equal(1500.1235m, found.Concepts[0].UnitPrice);
                Equal(true, found.Concepts[0].Notes.Any(n => n.Contains("cuatro decimales")));
                Equal("C-002", found.Concepts[1].Code);
                Equal(false, found.Concepts[2].Error == "");
                Equal(2, found.Valid.Count());
                Equal<object>(null, ExcelConcepts.Find(CashSheet()));
                Equal<object>(null, ExcelConcepts.Find(Sheet("Vacía", new object[] { "Sin tabla" })));
            });

            Check("Cobros y gastos se clasifican, sin sumas y con el año correcto", () =>
            {
                var cash = ExcelMovements.Find(CashSheet(), new DateTime(2026, 3, 1), new DateTime(2026, 4, 30));
                Equal(2026, cash.Year);
                Equal(true, cash.Notes.Any(n => n.Contains("2023")));
                Equal("500.00,700.00", string.Join(",", cash.Movements.Where(m => m.IsIncome).Select(m => m.Amount.ToString("0.00", CultureInfo.InvariantCulture))));
                Equal("Anticipo,Estimación cobrada", string.Join(",", cash.Movements.Where(m => m.IsIncome).Select(m => m.Category)));
                var expenses = cash.Movements.Where(m => !m.IsIncome).ToList();
                Equal(177.51m, expenses.Sum(m => m.Amount));
                Equal(new DateTime(2026, 4, 3), expenses.Single(m => m.Amount == 50m).Date);
                Equal("Materiales", expenses.First(m => m.Description == "CEMENTO").Category);
                Equal(Expense.ComposeCategory(Expense.CentralCost, Expense.BondsRubric, "Fianza de cumplimiento"), expenses.Single(m => m.Amount == 20m).Category);
                Equal(Expense.ComposeCategory(Expense.FieldCost, "Gastos de oficina", null), expenses.Single(m => m.Amount == 7m).Category);
                Equal(2025, ExcelMovements.Find(CashSheet(), null, null, 2025).Movements[0].Date.Year);

                var list = ExcelMovements.Find(Sheet("Pagos", new object[] { "FECHA", "CONCEPTO", "RUBRO", "INGRESO", "EGRESO" },
                    new object[] { new DateTime(2026, 3, 4), "Anticipo del cliente", null, 900, null }, new object[] { "05/03/2026", "Varilla", "Materiales", null, 80.5 }, new object[] { null, "TOTAL", null, 900, 80.5 }));
                Equal(2, list.Movements.Count);
                Equal(new DateTime(2026, 3, 5), list.Movements[1].Date);
                Equal("Materiales", list.Movements[1].Category);
            });

            Check("Cada archivo se reconoce por su contenido y la portada propone los datos de la obra", () =>
            {
                var excel = Books("programa.xlsx", ProgramSheet(), "real.xlsx", ProgramSheet(true), "flujo.xls", CashSheet());
                Equal("Program,Progress,Cash", string.Join(",", excel.Parts.Select(p => p.Use)));
                // Sin pistas en el nombre: el avance parcial no se confunde con el programa.
                Equal("Program,Progress", string.Join(",", Books("a.xlsx", ProgramSheet(), "b.xlsx", ProgramSheet(true)).Parts.Select(p => p.Use)));
                var hints = excel.Hints();
                Equal("REHABILITACIÓN DEL CAMINO DE PRUEBA", hints.Title);
                Equal("Villa Ejemplo", hints.Scope);
                // El inicio escrito no cuadra con el plazo: se corrige y se avisa.
                Equal((DateTime?)ExcelStart, hints.Start);
                Equal((DateTime?)ExcelStart.AddDays(4), hints.End);
                Equal(1, hints.Notes.Count);
                excel.Assign(excel.Parts[1], ExcelUse.Program);
                Equal(ExcelUse.Ignore, excel.Parts[0].Use);
            });

            Check("Una obra completa se crea desde varios Excel con totales exactos y puede sincronizarse", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "import-work.db"));
                var shell = new ShellViewModel(store);
                shell.ImportWork.Execute(null);
                var view = (WorkImportViewModel)shell.Page;
                Equal(true, shell.IsWorksSection);
                Equal(false, view.Save.CanExecute(null));
                view.Load(Books("programa.xlsx", ProgramSheet(), "real.xlsx", ProgramSheet(true), "flujo.xls", CashSheet()));
                Equal("", view.Error + view.Blocking);
                Equal(3, view.Concepts.Rows.Count);
                Equal(1, view.Progress.Rows.Count);
                // El avance obliga a fijar el programa; sin conceptos no puede importarse.
                Equal(false, view.Freeze.Enabled);
                view.Concepts.Include = false;
                Equal(false, view.Progress.Active);
                view.Concepts.Include = true;
                view.Form.PeriodStart.DateValue = ExcelStart.AddDays(1);
                Equal(true, view.HasBlocking);
                view.Form.PeriodStart.DateValue = ExcelStart;
                view.Expenses.SelectNone.Execute(null);
                view.Expenses.Rows[0].Include = true;
                Await(view.SaveAll);
                Equal("", view.Error);
                Equal(true, shell.IsPerformanceSection);

                var work = store.GetWorks().Single();
                var data = store.ReadWorkData(work.Id, WorkParts.All);
                Equal(true, data.Frozen);
                Equal(1500m, data.Concepts.Sum(c => c.Amount));
                foreach (var c in data.Concepts)
                {
                    Equal(c.Quantity, data.Plan.Where(d => d.ConceptId == c.Id).Sum(d => d.Quantity));
                    Equal(c.Amount, data.Amounts.Where(d => d.ConceptId == c.Id).Sum(d => d.Amount));
                }
                Equal("2.5,5", string.Join(",", data.Progress.OrderBy(p => p.Date).Select(p => p.Quantity.ToString("0.##", CultureInfo.InvariantCulture))));
                Equal(1, data.Expenses.Count);
                Equal(1200m, data.Incomes.Sum(m => m.Amount));
                store.CaptureSyncDocument(work.Id).Validate();

                // Importar otra vez el mismo flujo solo ofrece lo que falta.
                shell.OpenDataImport(work, ImportTarget.Cash);
                view = (WorkImportViewModel)shell.Page;
                Equal(true, shell.IsFlujoRealSection);
                view.Load(Books("flujo.xls", CashSheet()));
                Equal(3, view.Expenses.Selected.Count);
                Equal(0, view.Incomes.Selected.Count);
                Await(view.SaveAll);
                Equal(4, store.ReadWorkData(work.Id, WorkParts.Expenses).Expenses.Count);
                shell.OpenDataImport(work, ImportTarget.Progress);
                view = (WorkImportViewModel)shell.Page;
                view.Load(Books("real.xlsx", ProgramSheet(true)));
                Equal("No hay nada nuevo que importar.", view.Blocking);
                shell.OpenDataImport(work, ImportTarget.Program);
                view = (WorkImportViewModel)shell.Page;
                view.Load(Books("programa.xlsx", ProgramSheet()));
                Equal(false, view.Save.CanExecute(null));
            });

            Check("Una importación con un dato inválido no guarda nada", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "import-atomic.db"));
                var excel = Books("programa.xlsx", ProgramSheet());
                var work = new Work { Title = "Atómica", Type = Work.Types[0], StartDate = ExcelStart, EndDate = ExcelStart.AddDays(4) };
                var import = excel.Build(work, excel.Base.Catalog.Valid.ToList(), null, new DetectedMovement[0], true, true, DateTime.Today);
                import.Concepts[2].Code = import.Concepts[0].Code;
                Reject(() => store.ImportWork(import));
                Equal(0, store.GetWorks().Count);
                import.Concepts[2].Code = "T-3";
                import.Plan.RemoveAt(0);
                Reject(() => store.ImportWork(import));
                Equal(0, store.GetWorks().Count);
            });

            Check("Los avances con fecha futura no se importan", () =>
            {
                var source = ExcelConcepts.Find(ProgramSheet(true)).Concepts[0];
                var concept = source.ToConcept("w", ExcelStart, ExcelStart.AddDays(4));
                Equal(1, ExcelWork.Cuts(concept, source, ExcelStart.AddDays(2)).Count);
                Equal(0, ExcelWork.Cuts(concept, source, ExcelStart).Count);
            });

            Check("Importar catálogo ofrece todo o elegir, sin duplicar lo que ya está en la obra", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "import-catalog.db"));
                var shell = new ShellViewModel(store);
                var work = new Work { Title = "Banqueta", Type = Work.Types[0], StartDate = new DateTime(2026, 6, 1), EndDate = new DateTime(2026, 6, 1) };
                store.SaveWork(work);
                Func<ImportViewModel> open = () => { var v = new ImportViewModel(shell, store, work); v.LoadAutomatic(new List<CatalogSheet> { CashSheet(), ProgramSheet() }); return v; };
                var view = open();
                Equal(true, view.Automatic && view.ImportAll && !view.ShowsCheckboxes);
                Equal("Importar los 3 conceptos", view.ImportLabel);
                Equal(true, view.HasDateNotice);
                Equal(false, view.CanBringProgram);
                Equal(true, view.Import.CanExecute(null));
                view.UseSome.Execute(null);
                view.SelectNone.Execute(null);
                Equal(false, view.Import.CanExecute(null));
                view.Rows[2].Include = true;
                Equal("Importar 1 seleccionado", view.ImportLabel);
                view.Import.Execute(null);
                Equal("T-2-2", store.GetConcepts(work.Id).Single().Code);

                view = open();
                Equal(2, view.Rows.Count(r => r.Include));
                Equal("Ya está en esta obra.", view.Rows[2].Note);
                view.UseSome.Execute(null);
                view.SelectAll.Execute(null);
                Equal(false, view.Rows[2].Include);
                view.Import.Execute(null);
                Equal(1500m, store.GetConcepts(work.Id).Sum(c => c.Amount));
                view = open();
                Equal(false, view.Import.CanExecute(null));

                // Cambiar un ajuste regresa al modo manual, que sigue pidiendo revisión.
                view.First = "8";
                Equal(false, view.Automatic);
                Equal(true, view.NeedsReview);
                view.LoadAutomatic(new List<CatalogSheet> { CashSheet() });
                Equal(true, view.Error.Contains("Flujo de efectivo"));
            });

            Check("El programa del Excel puede llegar con los conceptos o agregarse después", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "import-program.db"));
                var shell = new ShellViewModel(store);
                Func<string, Work> create = title => { var w = new Work { Title = title, Type = Work.Types[0], StartDate = ExcelStart, EndDate = ExcelStart.AddDays(10) }; store.SaveWork(w); return w; };
                Action<Work, bool> import = (w, program) => { var v = new ImportViewModel(shell, store, w); v.LoadAutomatic(new List<CatalogSheet> { ProgramSheet() }); Equal(true, v.CanBringProgram); v.WithProgram = program; v.Import.Execute(null); Equal("", v.Error); };
                var first = create("Con programa");
                import(first, true);
                var second = create("Programa después");
                import(second, false);
                Equal(0, store.ReadWorkData(second.Id, WorkParts.Plan).Plan.Count);
                shell.OpenDataImport(second, ImportTarget.Program);
                var view = (WorkImportViewModel)shell.Page;
                view.Load(Books("programa.xlsx", ProgramSheet()));
                Equal(3, view.Program.Selected.Count);
                Await(view.SaveAll);
                Equal("", view.Error);
                foreach (var work in new[] { first, second })
                {
                    var data = store.ReadWorkData(work.Id, WorkParts.All);
                    Equal(false, data.Frozen);
                    Equal(12, data.Plan.Count);
                    Equal(1500m, data.Amounts.Sum(a => a.Amount));
                    store.FreezeProgram(work.Id);
                }
            });
        }
    }
}
