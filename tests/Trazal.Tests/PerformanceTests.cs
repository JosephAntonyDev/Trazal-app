using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;
using Trazal.Desktop.Modules.AvanceReal.Presentation;
using Trazal.Desktop.Modules.Presupuesto.Presentation;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private static int CountVisuals<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return 0;
            var total = root is T ? 1 : 0;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) total += CountVisuals<T>(VisualTreeHelper.GetChild(root, i));
            return total;
        }

        private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) yield return match;
                foreach (var inner in Visuals<T>(child)) yield return inner;
            }
        }

        /// <summary>Atiende la interfaz hasta que se cumpla la condición, como lo haría la ventana abierta.</summary>
        private static void PumpUntil(Func<bool> done)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(20)) throw new Exception("La operación no terminó a tiempo.");
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                Thread.Sleep(2);
            }
        }

        private static Work YearLongWork(LocalStore store, int concepts)
        {
            var start = new DateTime(2025, 1, 1);
            var work = new Work { Title = "Obra de un año", Type = Work.Types[0], StartDate = start, EndDate = start.AddDays(364), Vat = 16 };
            store.SaveWork(work);
            store.ImportConcepts(work.Id, Enumerable.Range(0, concepts).Select(i => new Concept
            {
                WorkId = work.Id, Code = "C-" + i.ToString("000"), Description = "Concepto " + i, Unit = "m²", Quantity = 30, UnitPrice = 10 + i,
                PlannedStartDate = start.AddDays(i), PlannedEndDate = start.AddDays(i + 29)
            }).ToList());
            return work;
        }

        private static void PerformanceTests(string folder)
        {
            EnsureWpfApplicationResources();

            Check("Un programa de un año solo crea las celdas visibles", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "performance-year.db"));
                var work = YearLongWork(store, 200);
                var shell = new ShellViewModel(store);
                var window = new MainWindow { DataContext = shell };
                var root = (UIElement)window.Content;
                try
                {
                    Action<string> few = name =>
                    {
                        LayoutRoot(root, 1100, 720);
                        var cells = CountVisuals<DataGridCell>(root);
                        // 200 conceptos por 365 días son 73,000 celdas; en pantalla caben unas cuantas centenas.
                        if (cells == 0 || cells > 1200) throw new Exception(name + " creó " + cells + " celdas.");
                    };
                    shell.OpenProgram(work); few("Programa de obra");
                    Equal(365, ((ProgramViewModel)shell.Page).TimelineDays.Count);
                    shell.ShowBudget.Execute(null);
                    var budget = (BudgetViewModel)shell.Page;
                    budget.SelectedWorkOption = budget.WorkOptions.First(o => o.WorkId == work.Id);
                    budget.ShowTimeline = true; few("Presupuesto con calendario");
                    budget.Search = "C-1"; few("Presupuesto filtrado");
                }
                finally { window.DataContext = null; window.Close(); }
            });

            Check("Deslizar los calendarios no cambia el alto de las filas ni oculta el concepto", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "performance-scroll.db"));
                var work = YearLongWork(store, 6);
                var concepts = store.GetConcepts(work.Id);
                concepts[0].Description = string.Join(" ", Enumerable.Repeat("Concreto hidráulico sin incluir cimbra, colado en seco", 4));
                store.SaveConcept(concepts[0]);
                var shell = new ShellViewModel(store);
                var window = new MainWindow { DataContext = shell };
                var root = (UIElement)window.Content;
                try
                {
                    Action<string, double> steady = (name, width) =>
                    {
                        LayoutRoot(root, width, 720);
                        var grid = Visuals<DataGrid>(root).First(g => g.Columns.Count > 300 && g.ActualHeight > 0);
                        var viewer = Visuals<ScrollViewer>(grid).First();
                        Func<string> heights = () => string.Join(",", Visuals<DataGridRow>(grid).Where(r => r.ActualHeight > 0).Select(r => r.ActualHeight).Distinct());
                        var before = heights();
                        Equal(false, before.Contains(","));
                        foreach (var offset in new[] { 400d, 3000d, 0d })
                        {
                            viewer.ScrollToHorizontalOffset(offset);
                            LayoutRoot(root, width, 720);
                            Equal(offset, viewer.HorizontalOffset);
                            Equal(before, heights());
                        }
                        Equal(width > 1000, grid.FrozenColumnCount > 0);
                    };
                    shell.OpenProgram(work); steady("Programa", 1280);
                    shell.ShowBudget.Execute(null);
                    ((BudgetViewModel)shell.Page).ShowTimeline = true; steady("Presupuesto", 1280); steady("Presupuesto angosto", 700);
                }
                finally { window.DataContext = null; window.Close(); }
            });

            Check("Las tarjetas de obras miden lo mismo y alinean sus renglones con cualquier texto", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "cards.db"));
                var longText = string.Join(" ", Enumerable.Repeat("Rehabilitación del camino, tramo km 0+000 al km 7+100", 5)).Substring(0, 180);
                foreach (var texts in new[] { new[] { "Aula", "" }, new[] { longText, longText }, new[] { "Banqueta", longText }, new[] { longText, "Centro" } })
                    store.SaveWork(new Work { Title = texts[0], Scope = texts[1], Type = Work.Types[0], StartDate = DateTime.Today, EndDate = DateTime.Today.AddDays(9) });
                var shell = new ShellViewModel(store);
                var window = new MainWindow { DataContext = shell };
                var root = (UIElement)window.Content;
                try
                {
                    foreach (var width in new[] { 664d, 1100d, 1520d })
                    {
                        shell.OpenHome();
                        LayoutRoot(root, width, 800);
                        var cards = Visuals<Button>(root).Where(b => b.DataContext is WorkCard && b.ActualHeight > 0).ToList();
                        Equal(4, cards.Count);
                        Equal(1, cards.Select(card => Math.Round(card.ActualHeight, 1) + ": " + string.Join(" ", Visuals<TextBlock>(card)
                            .Select(text => Math.Round(text.TranslatePoint(new Point(0, 0), card).Y, 1)))).Distinct().Count());
                    }
                }
                finally { window.DataContext = null; window.Close(); }
            });

            Check("Flujo y Presupuesto resumen proporciones, IVA y presupuesto gastado", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "summaries.db"));
                var start = DateTime.Today.AddDays(-20);
                var work = new Work { Title = "Con IVA", Type = Work.Types[0], StartDate = start, EndDate = DateTime.Today, Vat = 16 };
                var other = new Work { Title = "Sin IVA definido", Type = Work.Types[0], StartDate = start, EndDate = DateTime.Today };
                store.SaveWork(work); store.SaveWork(other);
                Func<Work, string, decimal, Concept> concept = (owner, code, price) => new Concept { WorkId = owner.Id, Code = code, Description = code, Unit = "m", Quantity = 1, UnitPrice = price, PlannedStartDate = start, PlannedEndDate = start.AddDays(4) };
                store.SaveConcept(concept(work, "A", 750)); store.SaveConcept(concept(work, "B", 250)); store.SaveConcept(concept(other, "C", 500));
                var shell = new ShellViewModel(store);

                shell.OpenFlujo(work);
                var flow = (Trazal.Desktop.Modules.FlujoEfectivo.Presentation.FlujoViewModel)shell.Page;
                Equal("0 %", flow.CostShares[0].Percent);
                Equal(true, flow.ShowEmptyExpenses);
                store.SaveExpense(new Expense { WorkId = work.Id, Date = start, Category = "Materiales", Description = "Cemento", Amount = 900, Vat = 0 });
                store.SaveExpense(new Expense { WorkId = work.Id, Date = start.AddDays(10), Category = "Central · Servicios", Description = "Luz", Amount = 300, Vat = 16 });
                store.SaveIncome(new Income { WorkId = work.Id, Date = start, Category = Income.Categories[0], Description = "Anticipo", Amount = 1000, Vat = 0 });
                flow.Reload();
                Equal("75 %|25 %|0 %", string.Join("|", flow.CostShares.Select(s => s.Percent)));
                Equal("100 %|0 %", string.Join("|", flow.IncomeShares.Select(s => s.Percent)));
                Equal("Gastos (2)", flow.ExpensesTabLabel); Equal("Cobros (1)", flow.IncomeTabLabel);
                Equal("120 %", flow.BudgetPercentDisplay); Equal(100d, flow.BudgetPercentValue); Equal(true, flow.IsOverBudget);
                Equal(true, flow.IsNetNegative);
                Equal("Sin IVA registrado", flow.PeriodCollectedSubdetail);
                // Consultar solo una parte del periodo no cambia cuánto presupuesto lleva gastado la obra.
                flow.From = start.AddDays(5);
                Equal("0 %|100 %|0 %", string.Join("|", flow.CostShares.Select(s => s.Percent)));
                Equal(true, flow.CostShares[0].Accumulated.EndsWith(ShellViewModel.Money(900)));
                Equal("120 %", flow.BudgetPercentDisplay);
                flow.ShowIncomeTab.Execute(null);
                Equal(true, flow.IsIncomeTab && !flow.IsExpensesTab && flow.ShowEmptyIncome && !flow.ShowEmptyExpenses);

                shell.ShowBudget.Execute(null);
                var budget = (BudgetViewModel)shell.Page;
                budget.SelectedWorkOption = budget.WorkOptions[0];
                Equal("IVA por definir en 1 obra", budget.TaxSummary);
                budget.SelectedWorkOption = budget.WorkOptions.First(o => o.WorkId == work.Id);
                Equal("IVA " + ShellViewModel.Money(160) + " · Total " + ShellViewModel.Money(1160), budget.TaxSummary);
                Equal("75 % de la obra", budget.Items.First(i => i.Code == "A").Share);
                Equal("5 días", budget.Items[0].Duration);
                budget.Search = "zzz";
                Equal(true, budget.Empty && !budget.CanAddFirst);
                Equal("No encontramos ese concepto.", budget.EmptyTitle);
            });

            Check("Guardar el programa actualiza la misma pantalla y conserva el concepto elegido", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "performance-reload.db"));
                var work = YearLongWork(store, 3);
                var shell = new ShellViewModel(store);
                shell.OpenProgram(work);
                var view = (ProgramViewModel)shell.Page;
                view.Selected = view.Rows[1];
                var conceptId = view.Selected.Concept.Id;
                shell.DistributePlan(view);
                Equal(true, shell.Dialog.Save.CanExecute(null));
                shell.Dialog.Save.Execute(null);
                Equal(false, shell.DialogOpen);
                Equal(true, ReferenceEquals(view, shell.Page));
                Equal(conceptId, view.Selected.Concept.Id);
                Equal(30m, view.Selected.Scheduled);
                Equal(30m, store.GetPlan(work.Id).Where(d => d.ConceptId == conceptId).Sum(d => d.Quantity));
            });

            Check("Un formulario valida una vez por cambio y no cada vez que se consulta el botón", () =>
            {
                var calls = 0;
                var editor = new Editor();
                var name = editor.Add("name", "Nombre");
                editor.Configure(() => { calls++; if (name.Value == "") throw new ArgumentException("Escribe un nombre."); }, () => { }, () => { }, false);
                var before = calls;
                for (int i = 0; i < 50; i++) Equal(false, editor.Save.CanExecute(null));
                Equal(before, calls);
                name.Value = "Obra";
                Equal(before + 1, calls);
                Equal(true, editor.Save.CanExecute(null));
                editor.SetServerError("No hay espacio en el disco.");
                Equal("No hay espacio en el disco.", editor.Error);
                Equal(true, editor.Save.CanExecute(null));
                name.Value = "";
                Equal("Escribe un nombre.", editor.Error);
                Equal(false, editor.Save.CanExecute(null));
            });

            Check("La vista previa de un catálogo grande avisa a la tabla una sola vez", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "performance-import.db"));
                var work = new Work { Title = "Importación grande", Type = Work.Types[0] };
                store.SaveWork(work);
                var sheet = new CatalogSheet { Name = "Hoja", Width = 5 };
                sheet.Rows.Add(new[] { "CLAVE", "DESCRIPCIÓN", "UNIDAD", "CANTIDAD", "P. UNITARIO" });
                for (int i = 0; i < 1500; i++) sheet.Rows.Add(new[] { "K" + i, "Concepto " + i, "m2", "2", "10" });
                sheet.Rows.Add(new[] { "k0", "Clave repetida", "m2", "1", "1" });
                var view = new ImportViewModel(new ShellViewModel(store), store, work);
                view.LoadSheets(new List<CatalogSheet> { sheet });
                var notices = 0;
                ((INotifyCollectionChanged)view.Rows).CollectionChanged += (_, __) => notices++;
                view.BuildPreview();
                Equal(true, notices <= 2);
                Equal(1501, view.Rows.Count);
                Equal(true, view.HasSelectedErrors);
                view.DeselectErrors.Execute(null);
                Equal(false, view.HasSelectedErrors);
                var included = view.Rows.Count(r => r.Include);
                Equal(Mx.Money(view.Rows.Where(r => r.Include).Sum(r => r.Concept.Amount)), view.ValidSubtotal);
                Equal(true, view.Summary.StartsWith(included + " seleccionadas"));
                Equal(false, view.Import.CanExecute(null));
                view.Reviewed = true;
                view.Import.Execute(null);
                Equal(included, store.GetConcepts(work.Id).Count);
            });

            Check("Leer mientras otro hilo guarda siempre devuelve un programa completo", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "performance-concurrency.db"));
                var work = YearLongWork(store, 1);
                var concept = store.GetConcepts(work.Id).Single();
                store.SavePlan(work.Id, concept.Id, Scheduling.Distribute(concept, concept.PlannedStartDate, concept.PlannedEndDate));
                var writer = Task.Run(() =>
                {
                    for (int i = 1; i <= 25; i++)
                        store.SavePlan(work.Id, concept.Id, Scheduling.Distribute(concept, concept.PlannedStartDate, concept.PlannedStartDate.AddDays(i)));
                });
                var reads = 0;
                do
                {
                    var data = store.ReadWorkData(work.Id);
                    Equal(30m, data.Plan.Sum(d => d.Quantity));
                    reads++;
                } while (!writer.IsCompleted);
                writer.GetAwaiter().GetResult();
                Equal(26, store.GetPlan(work.Id).Count);
                Equal(true, reads > 0);
            });

            Check("Restaurar no congela la ventana y termina con los datos del respaldo", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "performance-restore.db"));
                store.SaveProfile(new Profile { FirstName = "Prueba" });
                store.SaveWork(new Work { Title = "Obra respaldada", Type = Work.Types[0] });
                var backup = Path.Combine(folder, "performance.trazal");
                store.Backup(backup);
                store.SaveWork(new Work { Title = "Obra posterior", Type = Work.Types[0] });
                var damaged = Path.Combine(folder, "performance-damaged.trazal");
                File.WriteAllText(damaged, "no es un respaldo");
                var previous = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                try
                {
                    var shell = new ShellViewModel(store);
                    var failed = shell.ReviewRestore(damaged);
                    PumpUntil(() => failed.IsCompleted);
                    Equal(false, shell.IsBusy); Equal(false, shell.DialogOpen);
                    Equal(true, shell.Status.StartsWith("No se pudo preparar el respaldo"));
                    var review = shell.ReviewRestore(backup);
                    Equal(true, shell.IsBusy);
                    PumpUntil(() => review.IsCompleted);
                    shell.Dialog.Fields.Single().Value = shell.Dialog.Fields.Single().Choices.Single();
                    shell.Dialog.Save.Execute(null);
                    Equal(true, shell.IsBusy);
                    Equal(false, shell.DialogOpen);
                    PumpUntil(() => !shell.IsBusy);
                    Equal(true, shell.Status.StartsWith("Restauración completa"));
                    Equal("Obra respaldada", ((HomeViewModel)shell.Page).Items.Single().Work.Title);
                }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
            });

            Check("El modo ligero se activa solo en equipos limitados y respeta la elección", () =>
            {
                const ulong gigabyte = 1024UL * 1024 * 1024;
                Equal(false, DisplayMode.NeedsLight(2, 16 * gigabyte, false));
                Equal(true, DisplayMode.NeedsLight(1, 16 * gigabyte, false));
                Equal(true, DisplayMode.NeedsLight(2, 4 * gigabyte, false));
                Equal(true, DisplayMode.NeedsLight(2, 16 * gigabyte, true));
                Equal(false, DisplayMode.NeedsLight(2, 0, false));
                var settings = Path.Combine(folder, "display"); Directory.CreateDirectory(settings);
                File.WriteAllText(Path.Combine(settings, DisplayMode.FileName), "valor desconocido");
                try
                {
                    DisplayMode.Load(settings);
                    Equal(DisplayMode.Automatic, DisplayMode.Current);
                    var shell = new ShellViewModel(new LocalStore(Path.Combine(folder, "display.db")));
                    shell.DisplayModeName = DisplayMode.Light;
                    Equal(true, DisplayMode.IsLight);
                    Equal(null, Application.Current.Resources["PopupShadow"]);
                    DisplayMode.Load(settings);
                    Equal(DisplayMode.Light, shell.DisplayModeName);
                    shell.DisplayModeName = DisplayMode.Full;
                    Equal(false, DisplayMode.IsLight);
                    Equal(true, Application.Current.Resources["PopupShadow"] != null);
                }
                finally { DisplayMode.Change(DisplayMode.Automatic); }
            });

            Check("Un error aislado no cierra Trazal, pero una cadena de errores sí se detiene", () =>
            {
                var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
                for (int i = 0; i < 8; i++) Equal(true, AppErrors.CanContinue(new InvalidOperationException(), now.AddSeconds(i)));
                Equal(false, AppErrors.CanContinue(new InvalidOperationException(), now.AddSeconds(8)));
                Equal(true, AppErrors.CanContinue(new InvalidOperationException(), now.AddMinutes(5)));
                Equal(false, AppErrors.CanContinue(new OutOfMemoryException(), now.AddMinutes(10)));
            });

            Check("Un error dentro de la ventana se avisa y se registra sin cerrarla", () =>
            {
                var data = Path.Combine(folder, "errors"); Directory.CreateDirectory(data);
                AppErrors.Attach(Application.Current, data);
                var shell = new ShellViewModel(new LocalStore(Path.Combine(data, "trazal.db")));
                var window = new MainWindow { DataContext = shell };
                Application.Current.MainWindow = window;
                try
                {
                    var after = false;
                    Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => { throw new InvalidOperationException("Fallo de prueba"); }));
                    Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => after = true));
                    PumpUntil(() => after);
                    Equal(true, shell.Status.Contains("Fallo de prueba"));
                    Equal(true, File.ReadAllText(Path.Combine(data, AppErrors.FileName)).Contains("InvalidOperationException"));
                    shell.CreateWork.Execute(null);
                    Equal(true, shell.DialogOpen);
                }
                finally { window.DataContext = null; window.Close(); }
            });
        }
    }
}
