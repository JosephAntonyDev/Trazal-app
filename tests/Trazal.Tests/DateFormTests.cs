using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private static void DateFormTests(string folder)
        {
            EnsureWpfApplicationResources();
            var data = Path.Combine(folder, "date-forms"); Directory.CreateDirectory(data);
            var db = new LocalStore(Path.Combine(data, "trazal.db"));
            var day = new DateTime(2026, 11, 13);
            var oneDay = new Work { Title = "Obra de un día", Type = Work.Types[0], StartDate = day, EndDate = day };
            var longWork = new Work { Title = "Obra larga", Type = Work.Types[0], StartDate = new DateTime(2026, 11, 2), EndDate = new DateTime(2026, 12, 31) };
            db.SaveWork(oneDay); db.SaveWork(longWork);
            var shell = new ShellViewModel(db);
            Func<string, Field> field = key => shell.Dialog.Fields.Single(f => f.Key == key);

            Check("El término de la obra nunca queda antes del inicio", () =>
            {
                shell.EditWork(null);
                field("title").Value = "Prueba"; field("type").Value = Work.Types[0];
                field("start").DateValue = new DateTime(2026, 12, 1); field("end").DateValue = new DateTime(2026, 12, 11);
                Equal((DateTime?)new DateTime(2026, 12, 1), field("end").FirstDate);
                field("start").DateValue = new DateTime(2027, 1, 15);
                Equal((DateTime?)new DateTime(2027, 1, 25), field("end").DateValue);
                Equal((DateTime?)new DateTime(2027, 1, 15), field("end").FirstDate);
                Equal(true, shell.Dialog.Save.CanExecute(null));
                field("start").DateValue = new DateTime(2027, 1, 20);
                Equal((DateTime?)new DateTime(2027, 1, 25), field("end").DateValue);
                Equal("El término no puede ser antes del inicio (20/01/2027).", field("end").ExplainDate(new DateTime(2027, 1, 19)));
                field("end").DateValue = new DateTime(2027, 1, 10);
                Equal(false, shell.Dialog.Save.CanExecute(null));
                shell.Dialog.Cancel.Execute(null);
            });
            Check("El concepto respeta el periodo de la obra y explica los días no disponibles", () =>
            {
                shell.EditConcept(longWork, null);
                field("end").DateValue = new DateTime(2026, 11, 20);
                field("start").DateValue = new DateTime(2026, 12, 28);
                Equal((DateTime?)longWork.EndDate, field("end").DateValue);
                Equal(true, field("end").ExplainDate(new DateTime(2027, 1, 1)).Contains("fuera del periodo de la obra (02/11/2026 – 31/12/2026)"));
                Equal(true, field("start").ExplainDate(new DateTime(2026, 11, 1)).Contains("«Editar obra»"));
                shell.Dialog.Cancel.Execute(null);
                shell.EditConcept(oneDay, null);
                Equal(true, field("end").Help.StartsWith("La obra dura un solo día (13/11/2026)."));
                shell.Dialog.Cancel.Execute(null);
            });
            Check("Cambiar ambas fechas a la vez conserva el periodo indicado", () =>
            {
                shell.EditConcept(oneDay, null);
                shell.Dialog.SetPeriod(longWork.EndDate, longWork.EndDate.AddDays(5));
                Equal((DateTime?)longWork.EndDate, field("start").DateValue);
                Equal((DateTime?)longWork.EndDate.AddDays(5), field("end").DateValue);
                shell.Dialog.SetPeriod(longWork.StartDate, longWork.EndDate);
                Equal((DateTime?)longWork.StartDate, field("start").DateValue);
                Equal((DateTime?)longWork.EndDate, field("end").DateValue);
                shell.Dialog.Cancel.Execute(null);
            });
            Check("Los días fuera de rango se ven deshabilitados en lugar de ocultarse", () =>
            {
                var calendar = new System.Windows.Controls.Calendar { DisplayDate = day, DisplayDateStart = day, DisplayDateEnd = day, Style = (Style)Application.Current.FindResource("TrazalCalendar") };
                LayoutRoot(calendar, 344, 420);
                var allowed = FindDescendant<CalendarDayButton>(calendar, b => Equals(b.DataContext, day));
                var blocked = FindDescendant<CalendarDayButton>(calendar, b => Equals(b.DataContext, day.AddDays(1)));
                Equal(true, allowed.IsEnabled);
                Equal(false, blocked.IsEnabled);
                Equal(Visibility.Visible, blocked.Visibility);
                Equal("14", blocked.Content.ToString());
                if (blocked.Opacity >= 0.5) throw new Exception("El día no disponible debe verse atenuado.");
                if (FindDescendant<TextBlock>(calendar, t => t.Text == "Solo disponible: 13/11/2026") == null) throw new Exception("Falta el aviso de fechas disponibles.");
            });
            Check("Los botones de ayuda de los formularios tienen texto antes de abrirse", () =>
            {
                var window = new MainWindow { DataContext = shell };
                var root = (FrameworkElement)window.Content;
                foreach (var open in new Action[] { () => shell.EditWork(null), () => shell.EditConcept(longWork, null) })
                {
                    open();
                    LayoutRoot(root, 1280, 800);
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                    LayoutRoot(root, 1280, 800);
                    var modal = (FrameworkElement)window.FindName("ModalBounds");
                    var buttons = 0;
                    FindDescendant<Button>(modal, b =>
                    {
                        if (b.Content as string != "?" || b.Visibility != Visibility.Visible) return false;
                        buttons++;
                        if (string.IsNullOrWhiteSpace(b.ToolTip as string)) throw new Exception("Ayuda sin texto: " + System.Windows.Automation.AutomationProperties.GetName(b));
                        return false;
                    });
                    Equal(2, buttons);
                    shell.Dialog.Cancel.Execute(null);
                }
            });
            Check("La Curva S sin datos explica qué falta", () =>
            {
                var view = new PerformanceViewModel(shell, db, longWork);
                Equal(true, view.NoSeries); Equal(true, view.EmptyText.Contains("Fija el programa"));
                db.SaveExpense(new Expense { WorkId = longWork.Id, Date = longWork.StartDate, Category = "Materiales", Description = "Cemento", Amount = 100 });
                view.Cut = longWork.StartDate; view.Reload();
                Equal(true, view.HasSeries); Equal(false, view.NoSeries);
            });
        }
    }
}
