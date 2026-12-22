using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private static void EnsureWpfApplicationResources()
        {
            if (Application.Current == null)
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Trazal;component/Styles.xaml", UriKind.Relative) });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Trazal;component/DateControls.xaml", UriKind.Relative) });
            }
            ScrollChaining.Register();
            CalendarLimits.Register();
        }

        private static void SimulateMouseWheel(UIElement target, int delta)
        {
            var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
            {
                RoutedEvent = UIElement.PreviewMouseWheelEvent,
                Source = target
            };
            target.RaiseEvent(preview);
            if (!preview.Handled)
            {
                var bubble = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = target
                };
                target.RaiseEvent(bubble);
            }
        }

        private static T FindDescendant<T>(DependencyObject root, Func<T, bool> predicate = null) where T : DependencyObject
        {
            if (root == null) return null;
            if (root is T match && (predicate == null || predicate(match)))
                return match;

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var found = FindDescendant(VisualTreeHelper.GetChild(root, i), predicate);
                if (found != null) return found;
            }
            return null;
        }

        private static UIElement FindDeepestUiElement(DependencyObject root)
        {
            if (root == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = count - 1; i >= 0; i--)
            {
                var leaf = FindDeepestUiElement(VisualTreeHelper.GetChild(root, i));
                if (leaf != null) return leaf;
            }
            return root as UIElement;
        }

        private static void LayoutRoot(UIElement element, double width, double height)
        {
            element.Measure(new Size(width, height));
            element.Arrange(new Rect(0, 0, width, height));
            element.UpdateLayout();
        }

        private static void AssertFullWorkTitle(DependencyObject root, string title)
        {
            var label = FindDescendant<TextBlock>(root, t => t.Text == title);
            if (label == null || label.TextWrapping != TextWrapping.Wrap || label.TextTrimming != TextTrimming.None)
                throw new Exception("El título largo debe poder ocupar varias líneas sin puntos suspensivos.");
            var end = label.ContentEnd.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward);
            if (end.IsEmpty || end.Bottom > label.ActualHeight + 1 || end.Right > label.ActualWidth + 1)
                throw new Exception($"El final del título ({end}) queda fuera del área visible ({label.RenderSize}).");
        }

        private static void ScrollChainingTests(string folder)
        {
            EnsureWpfApplicationResources();

            Check("El botón del calendario cubre texto e icono y el periodo excluye fechas externas", () =>
            {
                var date = new DateTime(2026, 5, 10);
                var picker = new DatePicker { SelectedDate = date };
                LayoutRoot(new Border { Child = picker }, 200, 46);
                var button = (Button)picker.Template.FindName("PART_Button", picker);
                foreach (var x in new[] { 10, 95, 180 })
                {
                    var hit = VisualTreeHelper.HitTest(picker, new Point(x, 23))?.VisualHit;
                    if (hit == null || (hit != button && !button.IsAncestorOf(hit)))
                        throw new Exception("El calendario no recibe clic en x=" + x);
                }
                var start = new DateTime(2026, 5, 19);
                picker.DisplayDateStart = start.AddDays(-10);
                picker.DisplayDateEnd = start.AddDays(10);
                picker.SelectedDate = start;
                picker.DisplayDate = start;
                FormInput.SetPeriodStart(picker, start);
                FormInput.SetPeriodEnd(picker, start.AddDays(5));
                var popup = (System.Windows.Controls.Primitives.Popup)picker.Template.FindName("PART_Popup", picker);
                var calendar = (Calendar)popup.Child;
                LayoutRoot(calendar, 400, 450);
                for (int i = -1; i <= 6; i++)
                {
                    var day = FindDescendant<System.Windows.Controls.Primitives.CalendarDayButton>(calendar,
                        buttonDay => Equals(buttonDay.DataContext, start.AddDays(i)));
                    Equal(i == 0 || i == 5 ? PeriodDay.Endpoint :
                        i > 0 && i < 5 ? PeriodDay.Interior : PeriodDay.Outside, (PeriodDay)day.Tag);
                }
                FormInput.SetPeriodEnd(picker, null);
                calendar.UpdateLayout();
                Equal(PeriodDay.Outside, (PeriodDay)FindDescendant<System.Windows.Controls.Primitives.CalendarDayButton>(
                    calendar, d => Equals(d.DataContext, start.AddDays(1))).Tag);
            });

            Check("Gestos pequeños desplazan ambos ejes de la tabla de forma independiente", () =>
            {
                var grid = new DataGrid { ItemsSource = Enumerable.Range(1, 80).ToList() };
                grid.Columns.Add(new DataGridTextColumn { Header = "Concepto", Width = 850 });
                LayoutRoot(new Border { Child = grid }, 400, 220);
                var viewer = FindDescendant<ScrollViewer>(grid);
                var cell = FindDescendant<DataGridCell>(grid);
                SimulateMouseWheel(cell, -20);
                grid.UpdateLayout();
                if (viewer.VerticalOffset <= 0 || viewer.VerticalOffset > 10)
                    throw new Exception("El gesto vertical debe desplazar pocos píxeles.");
                var before = viewer.VerticalOffset;
                ScrollChaining.ScrollHorizontal(cell, 60);
                grid.UpdateLayout();
                Equal(before, viewer.VerticalOffset);
                if (viewer.HorizontalOffset <= 0 || viewer.HorizontalOffset > 24)
                    throw new Exception("El gesto horizontal no avanzó proporcionalmente.");
                ScrollChaining.ScrollHorizontal(cell, -60);
                grid.UpdateLayout();
                Equal(0d, viewer.HorizontalOffset);
            });

            Check("Tabla sin scroll propio cede la rueda inmediatamente al scroll general", () =>
            {
                var outer = new ScrollViewer
                {
                    CanContentScroll = false,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                var stack = new StackPanel();
                stack.Children.Add(new Border { Height = 180 });
                var grid = new DataGrid
                {
                    AutoGenerateColumns = true,
                    ItemsSource = new[]
                    {
                        new { Clave = "C-01", Concepto = "Trazo y nivelación" },
                        new { Clave = "C-02", Concepto = "Excavación manual" }
                    }
                };
                stack.Children.Add(grid);
                stack.Children.Add(new Border { Height = 600 });
                outer.Content = stack;

                LayoutRoot(outer, 600, 320);

                var innerViewer = FindDescendant<ScrollViewer>(grid);
                Equal(0d, innerViewer.ScrollableHeight);
                var cellLeaf = FindDeepestUiElement(grid);

                SimulateMouseWheel(cellLeaf, -120);
                outer.UpdateLayout();
                if (outer.VerticalOffset <= 0)
                    throw new Exception("El scroll general no avanzó cuando el cursor estaba sobre una tabla sin scroll propio.");

                var afterDown = outer.VerticalOffset;
                SimulateMouseWheel(cellLeaf, 120);
                outer.UpdateLayout();
                if (outer.VerticalOffset >= afterDown)
                    throw new Exception("El scroll general no retrocedió al girar hacia arriba sobre una tabla sin scroll propio.");
            });

            Check("Tabla con scroll propio desplaza sus filas y encadena al llegar al tope o final", () =>
            {
                var outer = new ScrollViewer
                {
                    CanContentScroll = false,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                var stack = new StackPanel();
                stack.Children.Add(new Border { Height = 120 });
                var rows = Enumerable.Range(1, 18)
                    .Select(i => new { Clave = "C-" + i.ToString("00"), Concepto = "Partida de prueba " + i })
                    .ToList();
                var grid = new DataGrid
                {
                    MaxHeight = 220,
                    MinRowHeight = 48,
                    ColumnHeaderHeight = 44,
                    AutoGenerateColumns = true,
                    ItemsSource = rows
                };
                stack.Children.Add(grid);
                stack.Children.Add(new Border { Height = 700 });
                outer.Content = stack;

                LayoutRoot(outer, 600, 340);

                var innerViewer = FindDescendant<ScrollViewer>(grid);
                if (innerViewer.ScrollableHeight <= 0)
                    throw new Exception("La tabla de prueba debía tener scroll interno.");

                var leaf = FindDeepestUiElement(grid);

                // Primer giro hacia abajo: desplaza la tabla, no el contenedor exterior.
                SimulateMouseWheel(leaf, -120);
                outer.UpdateLayout();
                Equal(0d, outer.VerticalOffset);
                if (innerViewer.VerticalOffset <= 0)
                    throw new Exception("La tabla con filas excedentes no desplazó su propio contenido.");

                // Avanza hasta llegar al final de la tabla.
                for (int step = 0; step < 25 && innerViewer.VerticalOffset < innerViewer.ScrollableHeight - 0.001; step++)
                {
                    SimulateMouseWheel(leaf, -120);
                    outer.UpdateLayout();
                }
                Equal(innerViewer.ScrollableHeight, innerViewer.VerticalOffset);

                // Un giro adicional hacia abajo debe encadenar al scroll general.
                var outerBeforeChainDown = outer.VerticalOffset;
                SimulateMouseWheel(leaf, -120);
                outer.UpdateLayout();
                if (outer.VerticalOffset <= outerBeforeChainDown)
                    throw new Exception("Al llegar al final de la tabla, el scroll no continuó en la página.");

                // Giro hacia arriba: primero regresa la tabla hacia su inicio sin mover la página.
                var outerHeld = outer.VerticalOffset;
                SimulateMouseWheel(leaf, 120);
                outer.UpdateLayout();
                Equal(outerHeld, outer.VerticalOffset);
                if (innerViewer.VerticalOffset >= innerViewer.ScrollableHeight)
                    throw new Exception("La tabla no desplazó hacia arriba su propio contenido antes de encadenar.");

                for (int step = 0; step < 25 && innerViewer.VerticalOffset > 0.001; step++)
                {
                    SimulateMouseWheel(leaf, 120);
                    outer.UpdateLayout();
                }
                Equal(0d, innerViewer.VerticalOffset);

                // Ya en el tope de la tabla, el siguiente giro hacia arriba desplaza la página.
                var outerBeforeChainUp = outer.VerticalOffset;
                SimulateMouseWheel(leaf, 120);
                outer.UpdateLayout();
                if (outer.VerticalOffset >= outerBeforeChainUp)
                    throw new Exception("Al llegar al inicio de la tabla, el scroll hacia arriba no continuó en la página.");
            });

            Check("ScrollViewer anidado, PasswordBox y TextBox multilínea encadenan scroll sin bloquear", () =>
            {
                var outer = new ScrollViewer
                {
                    CanContentScroll = false,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                var stack = new StackPanel();

                var nestedViewer = new ScrollViewer
                {
                    MaxHeight = 140,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = new Border { Height = 60 }
                };
                var passwordBox = new PasswordBox { Password = "secreto123" };
                var multiTextBox = new TextBox
                {
                    MinHeight = 82,
                    MaxHeight = 120,
                    TextWrapping = TextWrapping.Wrap,
                    AcceptsReturn = true,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Text = string.Join("\n", Enumerable.Range(1, 14).Select(i => "Línea de alcance detallada número " + i))
                };

                stack.Children.Add(nestedViewer);
                stack.Children.Add(passwordBox);
                stack.Children.Add(multiTextBox);
                stack.Children.Add(new Border { Height = 800 });
                outer.Content = stack;

                LayoutRoot(outer, 500, 300);

                // 1. ScrollViewer anidado sin contenido suficiente -> cede al padre.
                var nestedLeaf = FindDeepestUiElement(nestedViewer);
                SimulateMouseWheel(nestedLeaf, -120);
                outer.UpdateLayout();
                if (outer.VerticalOffset <= 0)
                    throw new Exception("Un ScrollViewer anidado sin overflow bloqueó el scroll general.");

                // 2. PasswordBox -> nunca bloquea el scroll general.
                var beforePassword = outer.VerticalOffset;
                var passwordLeaf = FindDeepestUiElement(passwordBox);
                SimulateMouseWheel(passwordLeaf, -120);
                outer.UpdateLayout();
                if (outer.VerticalOffset <= beforePassword)
                    throw new Exception("PasswordBox bloqueó el scroll general.");

                // 3. TextBox multilínea con overflow -> desplaza primero su texto y al llegar al fondo encadena al padre.
                var textBoxHost = FindDescendant<ScrollViewer>(multiTextBox);
                if (textBoxHost == null || textBoxHost.ScrollableHeight <= 0)
                    throw new Exception("El TextBox multilínea de prueba debía tener scroll vertical activo.");

                var textLeaf = FindDeepestUiElement(multiTextBox);
                var outerBeforeText = outer.VerticalOffset;
                SimulateMouseWheel(textLeaf, -120);
                outer.UpdateLayout();
                Equal(outerBeforeText, outer.VerticalOffset);
                if (textBoxHost.VerticalOffset <= 0)
                    throw new Exception("El TextBox multilínea no desplazó su propio texto.");

                for (int step = 0; step < 30 && textBoxHost.VerticalOffset < textBoxHost.ScrollableHeight - 0.001; step++)
                {
                    SimulateMouseWheel(textLeaf, -120);
                    outer.UpdateLayout();
                }

                var outerAtTextBottom = outer.VerticalOffset;
                SimulateMouseWheel(textLeaf, -120);
                outer.UpdateLayout();
                if (outer.VerticalOffset <= outerAtTextBottom)
                    throw new Exception("El TextBox multilínea bloqueó el scroll padre tras alcanzar su límite inferior.");
            });

            Check("Un aviso se conserva al terminar la acción y se quita al cambiar después de sección", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "status.db"));
                var work = new Work { Title = "Obra avisos", Type = Work.Types[0] };
                store.SaveWork(work);
                var shell = new ShellViewModel(store);
                Action settle = () => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ContextIdle);
                shell.SetStatus("Obra creada");
                shell.OpenWork(work);
                Equal("Obra creada", shell.Status);
                settle();
                shell.OpenWork(work);
                Equal("Obra creada", shell.Status);
                settle();
                shell.OpenHome();
                Equal("", shell.Status);
                shell.Dispose();
            });

            Check("Vistas reales con tablas y bitácoras permiten scroll continuo en PageViewport", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "scroll-views.db"));
                var start = DateTime.Today.AddDays(-6);
                var end = DateTime.Today;
                var work = new Work { Title = "Obra scroll", Type = Work.Types[0], StartDate = start, EndDate = end, Vat = 16 };
                store.SaveWork(work);
                var concept = new Concept
                {
                    WorkId = work.Id,
                    Code = "PRE-01",
                    Description = "Preliminares",
                    Unit = "m²",
                    Quantity = 10,
                    UnitPrice = 150,
                    PlannedStartDate = start,
                    PlannedEndDate = end
                };
                store.SaveConcept(concept);
                store.SavePlan(work.Id, concept.Id, Scheduling.Distribute(concept, start, end));
                store.FreezeProgram(work.Id);
                store.AddProgress(work.Id, new ProgressEntry { ConceptId = concept.Id, Date = start.AddDays(1), Quantity = 3 });
                store.SaveExpense(new Expense { WorkId = work.Id, Date = start.AddDays(1), Category = "Materiales", Description = "Cemento", Amount = 500, Vat = 16 });
                store.SaveIncome(new Income { WorkId = work.Id, Date = start, Category = Income.Categories[0], Description = "Anticipo", Amount = 1000, Vat = 16 });

                var shell = new ShellViewModel(store);
                var window = new MainWindow { DataContext = shell };
                var root = (UIElement)window.Content;
                var viewport = (ScrollViewer)window.FindName("PageViewport");

                try
                {
                    // 1. Gastos de la obra con pocas filas
                    shell.OpenExpenses(work);
                    LayoutRoot(root, 980, 460);
                    viewport.ScrollToVerticalOffset(0);
                    LayoutRoot(root, 980, 460);
                    var expensesGrid = FindDescendant<DataGrid>(viewport, g => g.Visibility == Visibility.Visible);
                    SimulateMouseWheel(FindDeepestUiElement(expensesGrid), -120);
                    root.UpdateLayout();
                    if (viewport.VerticalOffset <= 0)
                        throw new Exception("La tabla de Gastos de la obra bloqueó PageViewport.");

                    // 2. Flujo de efectivo (tablas de cobros y egresos)
                    shell.OpenFlujo(work);
                    LayoutRoot(root, 980, 460);
                    viewport.ScrollToVerticalOffset(0);
                    LayoutRoot(root, 980, 460);
                    var flujoGrid = FindDescendant<DataGrid>(viewport, g => g.Visibility == Visibility.Visible);
                    SimulateMouseWheel(FindDeepestUiElement(flujoGrid), -120);
                    root.UpdateLayout();
                    if (viewport.VerticalOffset <= 0)
                        throw new Exception("La tabla de Flujo de efectivo bloqueó PageViewport.");

                    // 3. Avance real — Pestaña de conceptos y pestaña de historial (ScrollViewer anidado)
                    shell.OpenAvanceReal(work);
                    LayoutRoot(root, 980, 460);
                    viewport.ScrollToVerticalOffset(0);
                    LayoutRoot(root, 980, 460);
                    var avanceGrid = FindDescendant<DataGrid>(viewport, g => g.Visibility == Visibility.Visible);
                    SimulateMouseWheel(FindDeepestUiElement(avanceGrid), -120);
                    root.UpdateLayout();
                    if (viewport.VerticalOffset <= 0)
                        throw new Exception("La tabla de Avance real bloqueó PageViewport.");

                    var avanceVm = (AvanceRealViewModel)shell.Page;
                    avanceVm.ShowHistoryTab.Execute(null);
                    viewport.ScrollToVerticalOffset(0);
                    LayoutRoot(root, 980, 460);
                    var historyViewer = FindDescendant<ScrollViewer>(viewport, sv => !ReferenceEquals(sv, viewport) && sv.Visibility == Visibility.Visible);
                    SimulateMouseWheel(FindDeepestUiElement(historyViewer), -120);
                    root.UpdateLayout();
                    if (viewport.VerticalOffset <= 0)
                        throw new Exception("La bitácora de Avance real (ScrollViewer anidado) bloqueó PageViewport.");

                    // 4. Importar catálogo (página con altura mínima > viewport)
                    var draftWork = new Work { Title = "Obra borrador", Type = Work.Types[0], StartDate = start, EndDate = end };
                    store.SaveWork(draftWork);
                    shell.OpenImport(draftWork);
                    LayoutRoot(root, 980, 520);
                    var importPage = (ImportViewModel)shell.Page;
                    Equal(true, importPage.NoFile);
                    Equal(false, importPage.ShowSettings);
                    Equal(null, FindDescendant<DataGrid>(viewport, g => g.Visibility == Visibility.Visible));
                    var importSheet = new CatalogSheet { Name = "Catálogo", Width = 5 };
                    importSheet.Rows.Add(new[] { "Clave", "Descripción", "Unidad", "Cantidad", "P. Unitario" });
                    importSheet.Rows.Add(new[] { "EX-00", "Terracería", "m³", "5", "25" });
                    importPage.LoadSheets(new List<CatalogSheet> { importSheet });
                    Equal(true, importPage.ShowSettings);
                    LayoutRoot(root, 980, 520);
                    viewport.ScrollToVerticalOffset(0);
                    LayoutRoot(root, 980, 520);
                    var importGrid = FindDescendant<DataGrid>(viewport, g => g.Visibility == Visibility.Visible);
                    SimulateMouseWheel(FindDeepestUiElement(importGrid), -120);
                    root.UpdateLayout();
                    if (viewport.VerticalOffset <= 0)
                        throw new Exception("La tabla de Importar catálogo bloqueó PageViewport.");
                }
                finally
                {
                    shell.Dispose();
                }
            });

            Check("AdaptiveBar mantiene fila única en ancho amplio y apila sin aplastar textos en ancho reducido", () =>
            {
                var bar = new AdaptiveBar { MinimumPrimaryWidth = 260, Gap = 16, RowGap = 10 };
                var title = new TextBlock { Text = "Flujo de efectivo y resultados operativos de la obra", FontSize = 28 };
                var actions = new Border { Width = 320, Height = 40 };
                bar.Children.Add(title);
                bar.Children.Add(actions);

                // Ancho amplio: caben lado a lado en la misma fila.
                LayoutRoot(bar, 720, 200);
                var actionsTopWide = actions.TranslatePoint(new Point(0, 0), bar);
                if (actionsTopWide.X < 380 || actionsTopWide.Y > 40)
                    throw new Exception("AdaptiveBar no colocó las acciones a la derecha en ancho amplio.");
                if (title.ActualWidth < 260)
                    throw new Exception("AdaptiveBar redujo el bloque principal por debajo de MinimumPrimaryWidth.");

                // Ancho reducido: se apila a ancho completo sin aplastar el título.
                LayoutRoot(bar, 460, 300);
                var actionsTopNarrow = actions.TranslatePoint(new Point(0, 0), bar);
                Equal(0d, actionsTopNarrow.X);
                if (actionsTopNarrow.Y < title.ActualHeight)
                    throw new Exception("AdaptiveBar no apiló el bloque secundario debajo del título en ancho estrecho.");
                Equal(460d, title.ActualWidth);
            });

            Check("Responsividad en ventanas mínimas e intermedias evita recortes verticales, textos aplastados y modales colapsados", () =>
            {
                var store = new LocalStore(Path.Combine(folder, "responsive-views.db"));
                var start = DateTime.Today.AddDays(-8);
                var end = DateTime.Today;
                var work = new Work
                {
                    Title = "Rehabilitación integral de pavimentación hidráulica norte",
                    Type = Work.Types[0],
                    StartDate = start,
                    EndDate = end,
                    Scope = "450 m² de concreto hidráulico y guarniciones",
                    Vat = 16
                };
                var draftWork = new Work
                {
                    Title = string.Concat(Enumerable.Repeat("REHABILITACIÓN DEL CAMINO Y OBRAS DE DRENAJE EN EL SUBTRAMO SUR ", 3)).Substring(0, 179) + "X",
                    Scope = "Rehabilitación del pavimento, señalización y obras complementarias en todos los tramos del camino, incluyendo accesos y cruces.",
                    Type = Work.Types[1],
                    StartDate = start,
                    EndDate = end
                };
                store.SaveWork(work);
                store.SaveWork(draftWork);
                var concept = new Concept
                {
                    WorkId = work.Id,
                    Code = "PRE-01",
                    Description = "Trazo y nivelación topográfica",
                    Unit = "m²",
                    Quantity = 50,
                    UnitPrice = 180,
                    PlannedStartDate = start,
                    PlannedEndDate = end
                };
                store.SaveConcept(concept);
                store.SavePlan(work.Id, concept.Id, Scheduling.Distribute(concept, start, end));
                store.FreezeProgram(work.Id);
                store.SaveExpense(new Expense { WorkId = work.Id, Date = start.AddDays(1), Category = "Materiales", Description = "Cemento", Amount = 1200, Vat = 16 });

                var shell = new ShellViewModel(store);
                var window = new MainWindow { DataContext = shell };
                var root = (UIElement)window.Content;
                var viewport = (ScrollViewer)window.FindName("PageViewport");
                var host = (PageViewportHost)viewport.Content;
                var modalBounds = (FrameworkElement)window.FindName("ModalBounds");

                try
                {
                    foreach (var width in new[] { 664, 1520 })
                    {
                        shell.OpenHome();
                        LayoutRoot(root, width, 600);
                        var cardTitle = FindDescendant<TextBlock>(viewport, t => t.Text == draftWork.Title);
                        if (cardTitle == null || cardTitle.TextTrimming != TextTrimming.CharacterEllipsis ||
                            cardTitle.ActualHeight > 3 * cardTitle.LineHeight || !Equals(cardTitle.ToolTip, draftWork.Title))
                            throw new Exception("La tarjeta debe limitar el título a tres líneas y ofrecer el texto completo.");
                        shell.OpenWork(draftWork);
                        LayoutRoot(root, width, 600);
                        AssertFullWorkTitle(viewport, draftWork.Title);
                    }

                    // 1. Importar catálogo y obra en borrador en ventana compacta (664x401 ~ 680x440): sin recorte vertical.
                    shell.OpenImport(draftWork);
                    var importVm = (ImportViewModel)shell.Page;
                    var sheet = new CatalogSheet { Name = "Catálogo", Width = 5 };
                    sheet.Rows.Add(new[] { "Clave", "Descripción", "Unidad", "Cantidad", "P. Unitario" });
                    sheet.Rows.Add(new[] { "EX-00", "Terracería", "m³", "5", "25" });
                    sheet.Rows.Add(new[] { "EX-01", "Excavación", "m³", "10", "" });
                    importVm.LoadSheets(new List<CatalogSheet> { sheet });
                    importVm.BuildPreview();
                    LayoutRoot(root, 664, 401);
                    var grid = FindDescendant<DataGrid>(host);
                    var topRow = (ImportRow)grid.Items[0];
                    Equal(3, topRow.Row);
                    var include = FindDescendant<CheckBox>(grid, box => ReferenceEquals(box.DataContext, topRow));
                    include.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, false);
                    root.UpdateLayout();
                    Equal(false, topRow.Include);
                    Equal(2, ((ImportRow)grid.Items[0]).Row);
                    Equal(false, importVm.Import.CanExecute(null));
                    importVm.Reviewed = true;
                    Equal(true, importVm.Import.CanExecute(null));
                    Equal(false, importVm.SettingsOpen);
                    importVm.ToggleSettings.Execute(null);
                    LayoutRoot(root, 664, 401);
                    Equal(true, importVm.SettingsOpen);
                    importVm.ToggleSettings.Execute(null);
                    LayoutRoot(root, 664, 401);
                    Equal(false, topRow.Include);
                    Equal(true, importVm.Import.CanExecute(null));
                    var importChild = (FrameworkElement)VisualTreeHelper.GetChild(host, 0);
                    importChild.Measure(new Size(host.ActualWidth, double.PositiveInfinity));
                    if (importChild.DesiredSize.Height > host.ActualHeight + 2)
                        throw new Exception("PageViewportHost recortó verticalmente la vista Importar catálogo.");

                    // Keep the confirmation and at least eight single-line rows in the desktop viewport.
                    for (int i = 0; i < 30; i++)
                        sheet.Rows.Add(new[] { "R" + i, "Obra complementaria", "m", "1", "100" });
                    importVm.Last = sheet.Rows.Count.ToString();
                    Equal(true, importVm.SettingsOpen);
                    importVm.BuildPreview();
                    LayoutRoot(root, 1535, 786);
                    if (grid.ActualHeight < grid.ColumnHeaderHeight + 8 * grid.MinRowHeight || viewport.ScrollableHeight > 1)
                        throw new Exception("La vista previa debe aprovechar la altura de la ventana y mantener visible la confirmación.");

                    shell.OpenWork(draftWork);
                    LayoutRoot(root, 664, 401);
                    var draftChild = (FrameworkElement)VisualTreeHelper.GetChild(host, 0);
                    draftChild.Measure(new Size(host.ActualWidth, double.PositiveInfinity));
                    if (draftChild.DesiredSize.Height > host.ActualHeight + 2)
                        throw new Exception("PageViewportHost recortó el estado vacío del presupuesto de obra.");

                    // 2. Flujo de efectivo en ancho compacto: encabezados nunca aplastados y marca de agua de fecha en una línea.
                    shell.OpenFlujo(work);
                    LayoutRoot(root, 664, 401);
                    var pnlHeading = FindDescendant<TextBlock>(host, tb => tb.Text != null && tb.Text.StartsWith("Estado de pérdidas y ganancias"));
                    if (pnlHeading == null || pnlHeading.ActualWidth < 240)
                        throw new Exception("El encabezado de pérdidas y ganancias quedó aplastado en ancho compacto.");
                    var dateWatermark = FindDescendant<TextBlock>(host, tb => tb.Text != null && tb.Text.IndexOf("fecha", StringComparison.OrdinalIgnoreCase) >= 0 && tb.FontSize <= 14);
                    if (dateWatermark != null && dateWatermark.ActualHeight > 26)
                        throw new Exception("La marca de agua del DatePicker se partió en varias líneas.");

                    // Desde la obra (alto fijo), las demás secciones deben recuperar su alto completo y poder desplazarse.
                    foreach (var open in new Action[] { () => shell.OpenProgram(work), () => shell.OpenAvanceReal(work), () => shell.OpenFlujo(work), () => shell.OpenPerformance(work) })
                    {
                        shell.OpenWork(work);
                        LayoutRoot(root, 1280, 720);
                        open();
                        LayoutRoot(root, 1280, 720);
                        if (viewport.ScrollableHeight < 40)
                            throw new Exception("Al venir de la obra, " + shell.Page.GetType().Name + " quedó sin desplazamiento.");
                    }

                    // 3. Modales en altura mínima (680x440): área de campos siempre visible y utilizable.
                    shell.DeleteWork(draftWork);
                    LayoutRoot(root, 664, 401);
                    var deleteFieldsViewer = FindDescendant<ScrollViewer>(modalBounds);
                    if (deleteFieldsViewer == null || deleteFieldsViewer.ActualHeight < 85)
                        throw new Exception("El formulario modal de eliminación colapsó en altura mínima.");

                    shell.EditWork(work);
                    LayoutRoot(root, 664, 401);
                    var editFieldsViewer = FindDescendant<ScrollViewer>(modalBounds);
                    if (editFieldsViewer == null || editFieldsViewer.ActualHeight < 150)
                        throw new Exception("El formulario modal de edición colapsó sus campos en altura mínima.");
                }
                finally
                {
                    shell.Dispose();
                }
            });
        }
    }
}
