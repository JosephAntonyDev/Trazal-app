using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private static void PreviewQa(string folder)
        {
            SeedQa(folder);
            System.Threading.Thread.CurrentThread.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("es-MX");
            System.Windows.FrameworkElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.FrameworkElement),new System.Windows.FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("es-MX")));
            var app=new System.Windows.Application();
            app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary{Source=new Uri("/Trazal;component/Styles.xaml",UriKind.Relative)});
            app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary{Source=new Uri("/Trazal;component/DateControls.xaml",UriKind.Relative)});
            var db=new LocalStore(Path.Combine(folder,"trazal.db"));var shell=new ShellViewModel(db);
            Theme.Apply("Oscuro");shell.OpenWork(db.GetWorks().First());shell.EditExpense(db.GetWorks().First(),null);
            app.Run(new MainWindow{DataContext=shell,Title="Trazal · Revisión visual",Width=1280,Height=900});
        }
        private static void SeedQa(string folder)
        {
            Directory.CreateDirectory(folder);
            var db=new LocalStore(Path.Combine(folder,"trazal.db"));
            var w=new Work{Title="Prueba · Banqueta",Type=Work.Types[0],Vat=16,StartDate=DateTime.Today.AddDays(-9),EndDate=DateTime.Today};db.SaveWork(w);
            var c=Item(w.Id,100,250);c.Description="Construcción de banqueta de concreto";c.PlannedStartDate=w.StartDate;c.PlannedEndDate=w.EndDate;db.SaveConcept(c);
            db.SavePlan(w.Id,c.Id,Scheduling.Distribute(c,DateTime.Today.AddDays(-9),DateTime.Today));
            var file=Path.Combine(folder,"catalogo-prueba.xlsx");if(!File.Exists(file))CreateXlsx(file);
        }
        private static void Workflows(string folder)
        {
            var db=new LocalStore(Path.Combine(folder,"workflow.db"));
            var start=DateTime.Today.AddDays(-9);var end=DateTime.Today;
            var w=new Work{Title="Prueba de programa",Type=Work.Types[0],StartDate=start,EndDate=end};db.SaveWork(w);
            var a=Item(w.Id,100,100);a.PlannedStartDate=start;a.PlannedEndDate=end;var b=Item(w.Id,3,10);b.Code="B";b.PlannedStartDate=start;b.PlannedEndDate=end;
            Check("Importación atómica rechaza duplicados sin guardar filas",()=>{Reject(()=>db.ImportConcepts(w.Id,new[]{a,Item(w.Id)}));Equal(0,db.GetConcepts(w.Id).Count);db.ImportConcepts(w.Id,new[]{a,b});var fresh=Item(w.Id);fresh.Code="NUEVO";Reject(()=>db.ImportConcepts(w.Id,new[]{fresh,Item(w.Id)}));Equal(2,db.GetConcepts(w.Id).Count);});
            Check("Números de Excel y separadores ambiguos",()=>{Equal(1234.50m,ExcelCatalog.Number("$1,234.50"));Equal(0m,ExcelCatalog.Number("0"));Reject(()=>ExcelCatalog.Number("12,50"));Reject(()=>ExcelCatalog.Number(""));});
            var sheet=new CatalogSheet{Name="Catálogo",Width=5};
            sheet.Rows.Add(new[]{"Clave","Descripción","Unidad","Cantidad","P. Unitario"});
            sheet.Rows.Add(new[]{"EX-001","Excavación de prueba","m³","10.5","20"});
            sheet.Rows.Add(new[]{"EX-002","Banqueta de prueba","m²","8",""});
            Check("Vista previa bloquea filas inválidas y exige revisar selección",()=>{
                var shell=new ShellViewModel(db);var view=new ImportViewModel(shell,db,w);view.LoadSheets(new List<CatalogSheet>{sheet});view.BuildPreview();Equal(2,view.Rows.Count);Equal(false,view.Import.CanExecute(null));view.Reviewed=true;Equal(false,view.Import.CanExecute(null));view.Rows[1].Include=false;Equal(false,view.Reviewed);view.Reviewed=true;Equal(true,view.Import.CanExecute(null));view.First="3";Equal(0,view.Rows.Count);Equal(false,view.Import.CanExecute(null));
            });
            Check("La vista previa prioriza errores seleccionados y conserva el orden de Excel al guardar", () =>
            {
                var data = new CatalogSheet { Name = "Selección", Width = 5 };
                data.Rows.Add(sheet.Rows[0]);
                data.Rows.Add(new[] { "", "Sección", "", "", "" });
                data.Rows.Add(new[] { "X1", "Trabajo", "m", "1", "10" });
                data.Rows.Add(new[] { "X2", "Trabajo", "m", "2", "20" });
                data.Rows.Add(new[] { "x2", "Trabajo", "m", "3", "30" });
                data.Rows.Add(new[] { "X3", "Trabajo", "m", "4", "" });
                var view = new ImportViewModel(null, db, w);
                view.LoadSheets(new List<CatalogSheet> { data });
                view.BuildPreview();
                Func<string> order = () => string.Join(",", view.PreviewRows.Cast<ImportRow>().Select(r => r.Row));
                Equal("4,5,6,3,2", order());
                Equal(true, view.Rows[2].Review.Contains("4, 5"));
                view.Rows[3].Include = false;
                Equal("6,3,4,2,5", order());
                Equal(false, view.Rows[2].BlocksImport);
                view.Rows[4].Include = false;
                Equal("3,4,2,5,6", order());
                view.Reviewed = true;
                Equal(true, view.Import.CanExecute(null));
                view.Rows[3].Include = true;
                Equal("4,5,3,2,6", order());
                Equal(false, view.Import.CanExecute(null));
                Equal("2,3,4,5,6", string.Join(",", view.Rows.Select(r => r.Row)));
            });
            Check("Desmarcar errores excluye todos los duplicados y conserva advertencias, filas válidas y omitidas", () =>
            {
                var data = new CatalogSheet { Name = "Lote", Width = 5 };
                data.Rows.Add(sheet.Rows[0]);
                data.Rows.Add(new[] { "R1", "Válida", "m", "2", "50" });
                data.Rows.Add(new[] { "R2", "Redondeo", "m", "517.44", "1840197.06" });
                data.Rows.Add(new[] { "R3", "Omitida", "m", "2", "60" });
                data.Rows.Add(new[] { "REP", "Primera", "m", "1", "20" });
                data.Rows.Add(new[] { "rep", "Segunda", "m", "2", "30" });
                for (int i = 0; i < 300; i++)
                    data.Rows.Add(new[] { "ERR-" + i, "Sin importe", "m", "1", "" });
                var view = new ImportViewModel(null, db, w);
                view.LoadSheets(new List<CatalogSheet> { data });
                view.PriceIsTotal = true;
                view.BuildPreview();
                view.Rows[2].Include = false;
                view.Reviewed = true;
                Equal(true, view.DeselectErrors.CanExecute(null));
                view.DeselectErrors.Execute(null);
                Equal("R1,R2", string.Join(",", view.Rows.Where(r => r.Include).Select(r => r.Code)));
                Equal(true, view.HasRoundingNotice);
                Equal(false, view.Reviewed);
                Equal(false, view.Import.CanExecute(null));
                Equal(false, view.DeselectErrors.CanExecute(null));
                view.Reviewed = true;
                Equal(true, view.Import.CanExecute(null));
                view.Rows[3].Include = true;
                Equal(false, view.HasSelectedErrors);
                view.Rows[4].Include = true;
                Equal(true, view.HasSelectedErrors);
                view.Rows[0].Include = view.Rows[1].Include = false;
                view.DeselectErrors.Execute(null);
                Equal(0, view.Rows.Count(r => r.Include));
                view.Reviewed = true;
                Equal(false, view.Import.CanExecute(null));
            });
            Check("Programa de montos usa el importe bajo término y avisa si el redondeo cambia el total", () =>
            {
                var data = new CatalogSheet { Name = "Programa", Width = 7 };
                data.Rows.Add(new[] { "PROGRAMA DE MONTOS MENSUALES DE EJECUCION DE LOS TRABAJOS" });
                data.Rows.Add(new[] { "Orden", "Código", "Concepto (Descripción)", "Cantidad", "Unidad", "Inicio", "Término" });
                data.Rows.Add(new[] { "10", "EX1", "Excavación", "462.08", "m3", "09/06/2026", "20/06/2026" });
                data.Rows.Add(new[] { "", "", "", "", "", "", "140333.70" });
                data.Rows.Add(new[] { "20", "EX2", "Concreto", "517.44", "m3", "15/06/2026", "31/08/2026" });
                data.Rows.Add(new[] { "", "", "", "", "", "", "1840197.06" });
                var view = new ImportViewModel(null, db, w);
                view.LoadSheets(new List<CatalogSheet> { data, sheet });
                Equal(6, view.Columns[4].Index);
                Equal(true, view.PriceNextRow && view.PriceIsTotal);
                view.BuildPreview();
                Equal(303.70m, view.Rows[0].Concept.UnitPrice);
                Equal(140333.70m, view.Rows[0].Concept.Amount);
                Equal(3556.3487m, view.Rows[2].Concept.UnitPrice);
                Equal(true, view.HasRoundingNotice);
                view.Rows[2].Include = false;
                Equal(false, view.HasRoundingNotice);
                view.PriceIsTotal = false;
                Equal(0, view.Rows.Count);
                view.BuildPreview();
                Equal(140333.70m, view.Rows[0].Concept.UnitPrice);
                view.Sheet = sheet;
                Equal(false, view.PriceIsTotal || view.PriceNextRow);
                data.Rows[2][3] = "0";
                Reject(() => ExcelCatalog.Parse(data, 2, new[] { 1, 2, 4, 3, 6 }, true, w.Id, true));
            });
            Check("Precio en fila siguiente conserva clave y unidad",()=>{var s=new CatalogSheet{Name="Formato doble",Width=5};s.Rows.Add(new[]{"0001","Trabajo","m²","2",""});s.Rows.Add(new[]{"","","","","75.25"});var c=ExcelCatalog.Parse(s,0,new[]{0,1,2,3,4},true,w.Id);Equal("0001",c.Code);Equal(150.50m,c.Amount);});
            Check("Lee archivo XLSX real, texto, números y valor guardado de fórmula",()=>{
                var path=Path.Combine(folder,"catalog.xlsx");CreateXlsx(path);var s=ExcelCatalog.Read(path);Equal(1,s.Count);Equal("Catálogo",s[0].Name);var c=ExcelCatalog.Parse(s[0],1,new[]{0,1,2,3,4},false,w.Id);Equal("0007",c.Code);Equal(10.5m,c.Quantity);Equal(25m,c.UnitPrice);Equal(262.50m,c.Amount);
            });
            Check("Reparto diario conserva total y residuo exactos",()=>{var days=Scheduling.Distribute(b,start,start.AddDays(6));Equal(7,days.Count);Equal(3m,days.Sum(d=>d.Quantity));Equal(0.4290m,days.Last().Quantity);Reject(()=>Scheduling.Distribute(a,end,start));});
            Check("No permite fijar programa incompleto",()=>{Reject(()=>db.FreezeProgram(w.Id));db.SavePlan(w.Id,a.Id,new[]{new PlannedDay{ConceptId=a.Id,Date=start,Quantity=40}});Reject(()=>db.FreezeProgram(w.Id));Equal(false,db.IsFrozen(w.Id));});
            Check("Rechaza cantidades excesivas y fechas duplicadas sin perder borrador",()=>{Reject(()=>db.SavePlan(w.Id,a.Id,new[]{new PlannedDay{ConceptId=a.Id,Date=start,Quantity=101}}));Reject(()=>db.SavePlan(w.Id,a.Id,new[]{new PlannedDay{ConceptId=a.Id,Date=start,Quantity=20},new PlannedDay{ConceptId=a.Id,Date=start,Quantity=20}}));Equal(40m,db.GetPlan(w.Id).Sum(d=>d.Quantity));});
            Check("El avance requiere programa fijado",()=>Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start,Quantity=10})));
            Check("Fijar persiste tras reabrir y ningún cambio se guarda sin confirmación",()=>{
                db.SavePlan(w.Id,a.Id,Scheduling.Distribute(a,start,end));db.SavePlan(w.Id,b.Id,Scheduling.Distribute(b,start,end));db.FreezeProgram(w.Id);
                var reopened=new LocalStore(db.FilePath);Equal(true,reopened.IsFrozen(w.Id));Reject(()=>reopened.FreezeProgram(w.Id));
                a.UnitPrice=999;Reject(()=>reopened.SaveConcept(a));a.UnitPrice=100;
                Reject(()=>reopened.ImportConcepts(w.Id,new[]{Item(w.Id)}));Reject(()=>reopened.SavePlan(w.Id,a.Id,new PlannedDay[0]));Reject(()=>reopened.DeleteConcept(w.Id,b.Id));
                var shifted=reopened.GetWorks().Single(x=>x.Id==w.Id);shifted.EndDate=shifted.EndDate.AddDays(1);Reject(()=>reopened.SaveWork(shifted));
                Reject(()=>reopened.DeleteConcept(w.Id,b.Id,new ProgramEdit()));
                Equal(2,reopened.GetConcepts(w.Id).Count);Equal(0,reopened.GetProgramChanges(w.Id).Count);
                Equal(100m,reopened.GetConcepts(w.Id).Single(c=>c.Id==a.Id).UnitPrice);Equal(103m,reopened.GetPlan(w.Id).Sum(d=>d.Quantity));
            });
            Check("Cortes acumulados no se suman y respetan fecha de consulta",()=>{
                db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start,Quantity=20});db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start.AddDays(5),Quantity=60});
                db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start.AddDays(7),Quantity=60});
                var history=db.GetProgress(w.Id);Equal(0m,Scheduling.ActualAt(history,start.AddDays(-1)));Equal(20m,Scheduling.ActualAt(history,start.AddDays(3)));Equal(60m,Scheduling.ActualAt(history,end));
            });
            Check("Registro retroactivo respeta ambos vecinos y rechaza fecha duplicada",()=>{
                Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start.AddDays(2),Quantity=70}));Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start.AddDays(2),Quantity=10}));
                db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start.AddDays(2),Quantity=40});Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=start.AddDays(2),Quantity=45}));Equal(4,db.GetProgress(w.Id).Count);
            });
            Check("Completa 100 por ciento y permite mantener el acumulado sin excederlo",()=>{
                db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=end.AddDays(-1),Quantity=100});
                Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=end,Quantity=101}));
                db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=end,Quantity=100});
                Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=a.Id,Date=end,Quantity=99}));
                Equal(100m,Scheduling.ActualAt(db.GetProgress(w.Id),end));
            });
            Check("Avance fuera del periodo o de otra obra rechazado",()=>{
                Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=b.Id,Date=DateTime.Today.AddDays(1),Quantity=1}));var other=new Work{Title="Otra",Type=Work.Types[0]};db.SaveWork(other);var c=Item(other.Id);db.SaveConcept(c);Reject(()=>db.SavePlan(w.Id,c.Id,new PlannedDay[0]));Reject(()=>db.AddProgress(w.Id,new ProgressEntry{ConceptId=c.Id,Date=end,Quantity=1}));
            });
            Check("Captura porcentual se convierte en cantidad y bloquea 100.01",()=>{
                var shell=new ShellViewModel(db);shell.OpenProgram(w,true,b.Id);var view=(ProgramViewModel)shell.Page;shell.RecordProgress(view);var form=shell.Dialog;form.Fields.Single(f=>f.Key=="mode").Value="Porcentaje adicional";var q=form.Fields.Single(f=>f.Key=="quantity");q.Value="100.01";Equal(false,form.Save.CanExecute(null));q.Value="33.3333";Equal(true,form.Save.CanExecute(null));form.Save.Execute(null);Equal(0.999999m,db.GetProgress(w.Id).Single(p=>p.ConceptId==b.Id).Quantity);Equal(103m,db.GetPlan(w.Id).Sum(d=>d.Quantity));
            });
            var multiCutStore=new LocalStore(Path.Combine(folder,"multiple-workflow-cuts.db"));
            var multiCutStart=DateTime.Today.AddDays(-5);
            var multiCutEnd=DateTime.Today.AddDays(2);
            var multiCutWork=new Work{Title="Cortes sucesivos",Type=Work.Types[0],StartDate=multiCutStart,EndDate=multiCutEnd};
            multiCutStore.SaveWork(multiCutWork);
            var multiCutConcept=Item(multiCutWork.Id,10,1);
            multiCutConcept.PlannedStartDate=multiCutStart;
            multiCutConcept.PlannedEndDate=multiCutEnd;
            multiCutStore.SaveConcept(multiCutConcept);
            multiCutStore.SavePlan(multiCutWork.Id,multiCutConcept.Id,Scheduling.Distribute(multiCutConcept,multiCutStart,multiCutEnd));
            multiCutStore.FreezeProgram(multiCutWork.Id);
            Check("Captura por obra conserva varios cortes hasta completar el concepto y bloquea mañana",()=>{
                var shell=new ShellViewModel(multiCutStore);
                shell.OpenProgram(multiCutWork,true,multiCutConcept.Id,multiCutStart);
                shell.RecordProgress((ProgramViewModel)shell.Page);
                var first=shell.Dialog;
                Equal(multiCutStart.ToString("yyyy-MM-dd"),first.Fields.Single(field=>field.Key=="date").Value);
                Equal(DateTime.Today,first.Fields.Single(field=>field.Key=="date").DateMaximum.Value);
                first.Fields.Single(field=>field.Key=="mode").Value="Porcentaje adicional";
                first.Fields.Single(field=>field.Key=="quantity").Value="10";
                first.Fields.Single(field=>field.Key=="date").Value=multiCutStart.AddDays(1).ToString("yyyy-MM-dd");
                first.Save.Execute(null);
                Equal(1m,multiCutStore.GetProgress(multiCutWork.Id).Single().Quantity);
                shell.RecordProgress((ProgramViewModel)shell.Page);
                var second=shell.Dialog;
                Equal(multiCutStart.AddDays(2).ToString("yyyy-MM-dd"),second.Fields.Single(field=>field.Key=="date").Value);
                second.Fields.Single(field=>field.Key=="mode").Value="Porcentaje adicional";
                second.Fields.Single(field=>field.Key=="quantity").Value="50";
                second.Save.Execute(null);
                Equal(6m,multiCutStore.GetProgress(multiCutWork.Id).OrderBy(entry=>entry.Date).Last().Quantity);
                shell.RecordProgress((ProgramViewModel)shell.Page);
                var third=shell.Dialog;
                Equal(multiCutStart.AddDays(3).ToString("yyyy-MM-dd"),third.Fields.Single(field=>field.Key=="date").Value);
                third.Fields.Single(field=>field.Key=="mode").Value="Porcentaje adicional";
                third.Fields.Single(field=>field.Key=="quantity").Value="20";
                third.Save.Execute(null);
                shell.RecordProgress((ProgramViewModel)shell.Page);
                var fourth=shell.Dialog;
                Equal(multiCutStart.AddDays(4).ToString("yyyy-MM-dd"),fourth.Fields.Single(field=>field.Key=="date").Value);
                fourth.Fields.Single(field=>field.Key=="mode").Value="Porcentaje adicional";
                fourth.Fields.Single(field=>field.Key=="quantity").Value="20";
                fourth.Save.Execute(null);
                Equal(4,multiCutStore.GetProgress(multiCutWork.Id).Count);
                Equal(10m,((ProgramViewModel)shell.Page).Selected.Actual);
                Equal(false,((ProgramViewModel)shell.Page).Record.CanExecute(null));
                shell.Dispose();
            });
            Check("Menú lateral abre el programa completo y permite agregar conceptos",()=>{
                var menuStore=new LocalStore(Path.Combine(folder,"sidebar-program.db"));
                var menuStart=DateTime.Today.AddDays(-2);
                var menuWork=new Work{Title="Programa desde menú",Type=Work.Types[0],StartDate=menuStart,EndDate=DateTime.Today};
                menuStore.SaveWork(menuWork);
                var menuShell=new ShellViewModel(menuStore);
                menuShell.ShowPrograma.Execute(null);
                var menuProgram=(ProgramViewModel)menuShell.Page;
                Equal(menuWork.Id,menuProgram.Work.Id);
                Equal(true,menuShell.IsProgramaSection);
                Equal(menuStart,menuProgram.TimelineDays.First().Date);
                menuProgram.AddConcept.Execute(null);
                menuShell.Dialog.Fields.Single(field=>field.Key=="code").Value="A-1";
                menuShell.Dialog.Fields.Single(field=>field.Key=="description").Value="Concepto agregado desde programa";
                menuShell.Dialog.Fields.Single(field=>field.Key=="unit").Value="m";
                menuShell.Dialog.Fields.Single(field=>field.Key=="quantity").Value="10";
                menuShell.Dialog.Fields.Single(field=>field.Key=="price").Value="25";
                Equal(menuStart,menuShell.Dialog.Fields.Single(field=>field.Key=="start").DateMinimum.Value);
                Equal(DateTime.Today,menuShell.Dialog.Fields.Single(field=>field.Key=="end").DateMaximum.Value);
                menuShell.Dialog.Save.Execute(null);
                Equal(true,object.ReferenceEquals(menuProgram,menuShell.Page));
                Equal(1,menuProgram.Rows.Count);
                Equal(3,menuProgram.TimelineDays.Count);
                menuShell.Dispose();
            });
            Check("Consulta al corte compara programa y real sin alterar gastos",()=>{
                var shell=new ShellViewModel(db);var view=new ProgramViewModel(shell,db,w,true,a.Id,start.AddDays(2));Equal(30m,view.Selected.Planned);Equal(40m,view.Selected.Actual);Equal("Adelantado",view.Selected.State);db.SaveExpense(new Expense{WorkId=w.Id,Category="Servicios",Description="Servicio",Amount=100});Equal(10030m,db.GetWorks().Single(x=>x.Id==w.Id).Subtotal);Equal(100m,db.GetExpenses(w.Id).Single().Total);
            });
            Check("Respaldo mantiene línea base y todo el historial",()=>{var path=Path.Combine(folder,"program.trazal");db.Backup(path);var restored=new LocalStore(path);Equal(true,restored.IsFrozen(w.Id));Equal(7,restored.GetProgress(w.Id).Count);Equal(103m,restored.GetPlan(w.Id).Sum(d=>d.Quantity));});
            Check("Migración v2 conserva gastos y crea respaldo previo",()=>{
                var path=Path.Combine(folder,"v2.db");var old=new LocalStore(path);old.SaveWork(w);old.SaveExpense(new Expense{WorkId=w.Id,Category="Servicios",Description="Anterior",Amount=50});
                using(var connection=new System.Data.SQLite.SQLiteConnection("Data Source="+path+";Pooling=False")){connection.Open();using(var cmd=connection.CreateCommand()){cmd.CommandText="DROP TABLE progress; DROP TABLE planned_days; DROP TABLE baselines; PRAGMA user_version=2;";cmd.ExecuteNonQuery();}}
                var migrated=new LocalStore(path);Equal(50m,migrated.GetExpenses(w.Id).Single().Total);Equal(false,migrated.IsFrozen(w.Id));Equal(1,Directory.GetFiles(folder,"v2.db.v2-*.trazal").Length);
            });
            Check("Rangos de obra, conceptos, programa y fechas reales actualDates",()=>{
                var v2db=new LocalStore(Path.Combine(folder,"v2-ranges.db"));
                var s0=DateTime.Today.AddDays(-10);var e0=DateTime.Today;
                Reject(()=>new Work{Title="Inválida",Type=Work.Types[0],StartDate=e0,EndDate=s0}.Validate());
                var vw=new Work{Title="Obra v2",Type=Work.Types[0],StartDate=s0,EndDate=e0};v2db.SaveWork(vw);
                var cOut=Item(vw.Id,10,50);cOut.PlannedStartDate=s0.AddDays(-1);cOut.PlannedEndDate=e0;
                Reject(()=>v2db.SaveConcept(cOut));
                var vc=Item(vw.Id,10,50);vc.PlannedStartDate=s0.AddDays(2);vc.PlannedEndDate=e0.AddDays(-1);
                v2db.SaveConcept(vc);
                // En borrador, encoger la obra reacomoda sus conceptos sin pedir confirmación ni crear historial
                vw.StartDate=s0.AddDays(3);v2db.SaveWork(vw);Equal(vw.StartDate,v2db.GetConcepts(vw.Id).Single().PlannedStartDate);
                Equal(0,v2db.GetProgramChanges(vw.Id).Count);
                vw.StartDate=s0;v2db.SaveWork(vw);v2db.SaveConcept(vc);
                // No permite programar días fuera del rango planeado del concepto
                Reject(()=>Scheduling.Distribute(vc,s0,e0.AddDays(-1)));
                Reject(()=>v2db.SavePlan(vw.Id,vc.Id,new[]{new PlannedDay{ConceptId=vc.Id,Date=s0,Quantity=10}}));
                v2db.SavePlan(vw.Id,vc.Id,Scheduling.Distribute(vc,vc.PlannedStartDate,vc.PlannedEndDate));
                v2db.FreezeProgram(vw.Id);
                Equal((DateTime?)null,Scheduling.ActualDatesFor(vc,v2db.GetProgress(vw.Id)).StartDate);
                v2db.AddProgress(vw.Id,new ProgressEntry{ConceptId=vc.Id,Date=s0.AddDays(3),Quantity=4});
                var adPartial=Scheduling.ActualDatesFor(vc,v2db.GetProgress(vw.Id));
                Equal((DateTime?)s0.AddDays(3),adPartial.StartDate);Equal((DateTime?)null,adPartial.EndDate);
                v2db.AddProgress(vw.Id,new ProgressEntry{ConceptId=vc.Id,Date=s0.AddDays(5),Quantity=10});
                var adDone=Scheduling.ActualDatesFor(vc,v2db.GetProgress(vw.Id));
                Equal((DateTime?)s0.AddDays(3),adDone.StartDate);Equal((DateTime?)s0.AddDays(5),adDone.EndDate);
            });
            Check("Modales de obra y presupuesto capturan fechas v2 y validan rangos",()=>{
                var mdb=new LocalStore(Path.Combine(folder,"modals-v2.db"));
                var ms=new ShellViewModel(mdb);
                ms.CreateWork.Execute(null);
                ms.Dialog.Fields.Single(f=>f.Key=="title").Value="Obra modal";
                ms.Dialog.Fields.Single(f=>f.Key=="type").Value=Work.Types[0];
                ms.Dialog.Fields.Single(f=>f.Key=="start").Value=DateTime.Today.AddDays(-5).ToString("yyyy-MM-dd");
                ms.Dialog.Fields.Single(f=>f.Key=="end").Value=DateTime.Today.ToString("yyyy-MM-dd");
                Equal(true,ms.Dialog.Save.CanExecute(null));
                ms.Dialog.Save.Execute(null);
                var mw=mdb.GetWorks().Single();
                Equal(DateTime.Today.AddDays(-5),mw.StartDate);
                ms.ShowBudget.Execute(null);
                var bv=(Trazal.Desktop.Modules.Presupuesto.Presentation.BudgetViewModel)ms.Page;
                ms.BudgetAddConcept(bv);
                Equal(mw.StartDate,ms.Dialog.Fields.Single(field=>field.Key=="start").DateMinimum.Value);
                Equal(mw.EndDate,ms.Dialog.Fields.Single(field=>field.Key=="end").DateMaximum.Value);
                ms.Dialog.Fields.Single(f=>f.Key=="code").Value="C-01";
                ms.Dialog.Fields.Single(f=>f.Key=="description").Value="Banqueta";
                ms.Dialog.Fields.Single(f=>f.Key=="unit").Value="m²";
                ms.Dialog.Fields.Single(f=>f.Key=="quantity").Value="10";
                ms.Dialog.Fields.Single(f=>f.Key=="price").Value="100";
                // Fuera de rango -> Save deshabilitado
                ms.Dialog.Fields.Single(f=>f.Key=="start").Value=DateTime.Today.AddDays(-6).ToString("yyyy-MM-dd");
                Equal(false,ms.Dialog.Save.CanExecute(null));
                ms.Dialog.Fields.Single(f=>f.Key=="start").Value=DateTime.Today.AddDays(-4).ToString("yyyy-MM-dd");
                Equal(true,ms.Dialog.Save.CanExecute(null));
                ms.Dialog.Save.Execute(null);
                Equal(DateTime.Today.AddDays(-4),mdb.GetConcepts(mw.Id).Single().PlannedStartDate);
            });
            Check("Programa fijado o en borrador permite editar valores, reacomodar conceptos y fechas del proyecto",()=>{
                var edPath=Path.Combine(folder,"editable_frozen.db");
                var edb=new LocalStore(edPath);
                var s0=DateTime.Today.AddDays(-10);
                var e0=DateTime.Today.AddDays(10);
                var ew=new Work{Title="Obra editable",Type=Work.Types[0],StartDate=s0,EndDate=e0};
                edb.SaveWork(ew);
                var ec1=new Concept{WorkId=ew.Id,Code="E-01",Description="Trazo",Unit="m²",Quantity=100,UnitPrice=50,PlannedStartDate=s0,PlannedEndDate=e0};
                var ec2=new Concept{WorkId=ew.Id,Code="E-02",Description="Limpieza",Unit="m²",Quantity=20,UnitPrice=10,PlannedStartDate=s0,PlannedEndDate=e0};
                edb.SaveConcept(ec1);
                edb.SaveConcept(ec2);
                edb.SavePlan(ew.Id,ec1.Id,Scheduling.Distribute(ec1,s0,e0));
                edb.SavePlan(ew.Id,ec2.Id,Scheduling.Distribute(ec2,s0,e0));
                edb.SaveAmounts(ew.Id,ec1.Id,Scheduling.DistributeMoney(ec1,s0,e0));
                edb.FreezeProgram(ew.Id);
                edb.AddProgress(ew.Id,new ProgressEntry{ConceptId=ec1.Id,Date=s0.AddDays(1),Quantity=40});

                var confirmed=new ProgramEdit{Author="Ana Prueba (ana@example.com)",Reason="Volumen autorizado"};

                // Bloquea reducir cantidad por debajo del avance registrado, aun con confirmación
                ec1.Quantity=30;
                Reject(()=>edb.SaveConcept(ec1,confirmed));
                Equal(0,edb.GetProgramChanges(ew.Id).Count);

                // Editar cantidad, precio y fechas tras fijar reacomoda plan físico y monetario
                ec1.Quantity=120;
                ec1.UnitPrice=60;
                ec1.PlannedStartDate=s0.AddDays(2);
                ec1.PlannedEndDate=e0.AddDays(-2);
                edb.SaveConcept(ec1,confirmed);
                var logged=edb.GetProgramChanges(ew.Id).Single();
                Equal("Ana Prueba (ana@example.com)",logged.Author);Equal("Volumen autorizado",logged.Reason);Equal("Concepto editado",logged.Action);
                Equal(true,logged.Detail.Contains("cantidad 100 → 120") && logged.Detail.Contains("precio $50.00 → $60.00") && logged.Detail.Contains("inicio "));
                Equal(true,Math.Abs((DateTime.UtcNow-logged.At).TotalMinutes)<1 && Math.Abs((DateTime.Now-logged.LocalTime).TotalMinutes)<1);
                edb.SaveConcept(ec1);Equal(1,edb.GetProgramChanges(ew.Id).Count); // Guardar sin cambios no ensucia el historial
                var c1Days=edb.GetPlan(ew.Id).Where(d=>d.ConceptId==ec1.Id).ToList();
                var c1Amts=edb.GetAmounts(ew.Id).Where(amt=>amt.ConceptId==ec1.Id).ToList();
                Equal(120m,c1Days.Sum(d=>d.Quantity));
                Equal(true,c1Days.All(d=>d.Date>=ec1.PlannedStartDate && d.Date<=ec1.PlannedEndDate));
                Equal(7200m,c1Amts.Sum(amt=>amt.Amount));
                Equal(true,c1Amts.All(amt=>amt.Date>=ec1.PlannedStartDate && amt.Date<=ec1.PlannedEndDate));

                // Reacomodar fechas del proyecto recorta conceptos y recalcula su programa
                ew.StartDate=s0.AddDays(4);
                ew.EndDate=e0.AddDays(-4);
                Reject(()=>edb.SaveWork(ew));
                edb.SaveWork(ew,confirmed);
                Equal("Fechas de la obra",edb.GetProgramChanges(ew.Id).First().Action);
                ew.Title="Obra editable · título nuevo";edb.SaveWork(ew);Equal(2,edb.GetProgramChanges(ew.Id).Count);
                var updatedC1=edb.GetConcepts(ew.Id).Single(c=>c.Id==ec1.Id);
                Equal(ew.StartDate,updatedC1.PlannedStartDate);
                Equal(ew.EndDate,updatedC1.PlannedEndDate);
                var c1DaysAfterWork=edb.GetPlan(ew.Id).Where(d=>d.ConceptId==ec1.Id).ToList();
                Equal(120m,c1DaysAfterWork.Sum(d=>d.Quantity));
                Equal(true,c1DaysAfterWork.All(d=>d.Date>=ew.StartDate && d.Date<=ew.EndDate));

                // ProgramViewModel permite editar cuando está fijado
                var eshell=new ShellViewModel(edb);
                var pvm=new ProgramViewModel(eshell,edb,ew,false);
                Equal(true,pvm.Frozen);
                Equal(true,pvm.Editable);
                Equal(false,pvm.CanFreeze);
                Equal(true,pvm.EditWork.CanExecute(null));

                // Eliminar concepto limpia catálogo, plan y avances
                edb.DeleteConcept(ew.Id,ec2.Id,confirmed);
                Equal("Concepto eliminado",edb.GetProgramChanges(ew.Id).First().Action);
                Reject(()=>edb.DeleteConcept(ew.Id,ec1.Id,confirmed)); // Un programa fijado no puede quedar vacío
                Equal(1,edb.GetConcepts(ew.Id).Count);
                Equal(0,edb.GetPlan(ew.Id).Count(d=>d.ConceptId==ec2.Id));
            });
            Check("Historial del programa viaja al sincronizar, respaldar y copiar la obra",()=>{
                var source=new LocalStore(Path.Combine(folder,"history.db"));var day=DateTime.Today.AddDays(-3);
                var hw=new Work{Title="Obra con historial",Type=Work.Types[0],StartDate=day,EndDate=DateTime.Today};source.SaveWork(hw);
                var hc=Item(hw.Id,8,10);hc.PlannedStartDate=day;hc.PlannedEndDate=DateTime.Today;source.SaveConcept(hc);
                source.SavePlan(hw.Id,hc.Id,Scheduling.Distribute(hc,day,DateTime.Today));source.FreezeProgram(hw.Id);
                Equal(2,source.CaptureSyncDocument(hw.Id).SchemaVersion);
                var who=new ProgramEdit{Author="Joseph Prueba",Reason="Ajuste de obra"};
                source.SavePlan(hw.Id,hc.Id,new[]{new PlannedDay{ConceptId=hc.Id,Date=day,Quantity=8}},who);
                var doc=source.CaptureSyncDocument(hw.Id);doc.Validate();Equal(4,doc.SchemaVersion);Equal("Joseph Prueba",doc.ProgramChanges.Single().Author);
                var other=new LocalStore(Path.Combine(folder,"history-remote.db"));Equal(true,other.ApplySyncDocument(doc,"1",null));
                Equal(doc.ToJson(),other.CaptureSyncDocument(hw.Id).ToJson());
                // Una redistribución a medias no se sincroniza, pero sí se puede respaldar y recuperar.
                source.SavePlan(hw.Id,hc.Id,new[]{new PlannedDay{ConceptId=hc.Id,Date=day,Quantity=5}},who);
                Reject(()=>source.CaptureSyncDocument(hw.Id).Validate());
                var file=Path.Combine(folder,"history.trazal");source.Backup(file);
                using(var preview=other.PrepareRestore(file))other.Restore(preview);
                Equal(2,other.GetProgramChanges(hw.Id).Count);
                var target=new LocalStore(Path.Combine(folder,"history-account.db"));
                using(var copy=target.PrepareLocalWorkCopy(source.FilePath))target.CopyLocalWorks(copy,new[]{hw.Id},"uid");
                Equal("Ajuste de obra",target.GetProgramChanges(hw.Id).First().Reason);
                target.DeleteWork(hw.Id);Equal(0,target.GetProgramChanges(hw.Id).Count);
            });
            Check("Editar un programa fijado pregunta antes, distingue el avance real y registra al usuario",()=>{
                var cdb=new LocalStore(Path.Combine(folder,"confirm.db"));var day=DateTime.Today.AddDays(-3);
                var cw=new Work{Title="Obra confirmada",Type=Work.Types[0],StartDate=day,EndDate=DateTime.Today};cdb.SaveWork(cw);
                var cc=Item(cw.Id,8,10);cc.PlannedStartDate=day;cc.PlannedEndDate=DateTime.Today;cdb.SaveConcept(cc);
                cdb.SavePlan(cw.Id,cc.Id,Scheduling.Distribute(cc,day,DateTime.Today));
                var cs=new ShellViewModel(cdb);
                cs.EditConcept(cw,cc);Equal("Editar concepto",cs.Dialog.Title);cs.Dialog.Cancel.Execute(null); // Borrador: sin pregunta
                cdb.FreezeProgram(cw.Id);
                const string question="¿Seguro que deseas editar el programa fijado?";
                cs.OpenProgram(cw);var pv=(ProgramViewModel)cs.Page;pv.Selected=pv.Rows.Single();
                foreach(var command in new[]{pv.AddConcept,pv.EditConcept,pv.Distribute,pv.Day,pv.SpreadMoney,pv.SingleMoney,pv.EditMoney})
                {command.Execute(null);Equal(question,cs.Dialog.Title);Equal(true,cs.Dialog.SummaryText.Contains("no el avance real"));cs.Dialog.Cancel.Execute(null);Equal(false,cs.DialogOpen);}

                // Sin perfil se exige el nombre
                pv.EditConcept.Execute(null);Equal(false,cs.Dialog.Save.CanExecute(null));
                cs.Dialog.Fields.Single(x=>x.Key=="author").Value="Residente de obra";cs.Dialog.Save.Execute(null);
                Equal("Editar concepto",cs.Dialog.Title);cs.Dialog.Cancel.Execute(null);
                Equal(0,cdb.GetProgramChanges(cw.Id).Count); // Confirmar sin guardar no registra nada

                // Con perfil se toma nombre y correo
                cdb.SaveProfile(new Profile{FirstName="Joseph",LastName="Prueba",Email="joseph@example.com"});
                cs=new ShellViewModel(cdb);cs.OpenProgram(cw);pv=(ProgramViewModel)cs.Page;pv.Selected=pv.Rows.Single();
                pv.EditConcept.Execute(null);Equal(false,cs.Dialog.Fields.Any(x=>x.Key=="author"));
                cs.Dialog.Fields.Single(x=>x.Key=="reason").Value="Cambio de alcance";cs.Dialog.Save.Execute(null);
                cs.Dialog.Fields.Single(x=>x.Key=="quantity").Value="12";cs.Dialog.Save.Execute(null);
                Equal(false,cs.DialogOpen);
                var entry=((ProgramViewModel)cs.Page).Changes.Single();
                Equal("Joseph Prueba (joseph@example.com)",entry.Author);Equal("Cambio de alcance",entry.Reason);Equal(true,entry.Detail.Contains("cantidad 8 → 12"));

                // Fechas de la obra: pregunta al guardar y cancelar conserva lo escrito
                cs.EditWork(cdb.GetWorks().Single());var form=cs.Dialog;
                form.Fields.Single(x=>x.Key=="end").Value=DateTime.Today.AddDays(5).ToString("yyyy-MM-dd");form.Save.Execute(null);
                Equal(question,cs.Dialog.Title);cs.Dialog.Cancel.Execute(null);Equal(true,ReferenceEquals(form,cs.Dialog));
                form.Save.Execute(null);cs.Dialog.Save.Execute(null);Equal(false,cs.DialogOpen);
                Equal(DateTime.Today.AddDays(5),cdb.GetWorks().Single().EndDate);Equal(2,cdb.GetProgramChanges(cw.Id).Count);

                // Un error después de confirmar se muestra en el formulario original
                cs.EditConcept(cdb.GetWorks().Single(),cdb.GetConcepts(cw.Id).Single());cs.Dialog.Save.Execute(null);
                cs.Dialog.SecondaryAction.Execute(null);cs.Dialog.Save.Execute(null);
                Equal(true,cs.Dialog.HasError);Equal(1,cdb.GetConcepts(cw.Id).Count);
            });
        }
        private static void CreateXlsx(string path)
        {
            using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
            {
                Action<string,string> add=(name,xml)=>{using(var writer=new StreamWriter(zip.CreateEntry(name).Open()))writer.Write(xml);};
                add("[Content_Types].xml","<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
                add("_rels/.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                add("xl/workbook.xml","<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Catálogo\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                add("xl/_rels/workbook.xml.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
                add("xl/worksheets/sheet1.xml","<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Clave</t></is></c></row><row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>0007</t></is></c><c r=\"B2\" t=\"inlineStr\"><is><t>Trabajo sintético</t></is></c><c r=\"C2\" t=\"inlineStr\"><is><t>m²</t></is></c><c r=\"D2\"><v>10.5</v></c><c r=\"E2\"><f>5*5</f><v>25</v></c></row></sheetData></worksheet>");
            }
        }
    }
}
