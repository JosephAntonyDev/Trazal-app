using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;
using Trazal.Desktop.Modules.FlujoEfectivo.Presentation;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private static LocalStore ReportFixture(string folder, bool financial = false)
        {
            Directory.CreateDirectory(folder);var db=new LocalStore(Path.Combine(folder,"report.db"));
            if(db.GetWorks().Count>0)return db;
            var start=DateTime.Today.AddDays(-9);
            var w=new Work{Title="Banqueta de prueba · San José",Type=Work.Types[0],Scope="100 m²",Vat=16,StartDate=start,EndDate=DateTime.Today};db.SaveWork(w);
            var c=Item(w.Id,100,10);c.Code="0007";c.Description="Construcción de banqueta de concreto con acabado escobillado, cimbra, colocación, nivelación y curado. Incluye materiales, mano de obra y equipo.";c.PlannedStartDate=start;c.PlannedEndDate=DateTime.Today;db.SaveConcept(c);
            db.SavePlan(w.Id,c.Id,Scheduling.Distribute(c,start,DateTime.Today));if (financial)
            {
                db.SaveAmounts(w.Id,c.Id,Scheduling.DistributeMoney(c,start,start));
                db.SaveIncome(new Income { WorkId=w.Id, Date=start, Category="Anticipo", Description="Inicio", Amount=500, Vat=16 });
                db.SaveExpense(new Expense { WorkId=w.Id, Date=start, Category="Central · Servicios", Description="Luz", Amount=30 });
            }
            db.FreezeProgram(w.Id);
            db.AddProgress(w.Id,new ProgressEntry{ConceptId=c.Id,Date=start.AddDays(1),Quantity=20,Note="Primer corte"});
            db.AddProgress(w.Id,new ProgressEntry{ConceptId=c.Id,Date=start.AddDays(2),Quantity=40,Note="Medición acumulada, no sumar al corte anterior"});
            db.AddProgress(w.Id,new ProgressEntry{ConceptId=c.Id,Date=DateTime.Today,Quantity=100,Note="Concluido"});
            db.SaveExpense(new Expense{WorkId=w.Id,Date=start.AddDays(1),Category="Servicios",Description="Servicio topográfico del tramo de prueba",Amount=300,Vat=16});
            db.SaveExpense(new Expense{WorkId=w.Id,Date=start.AddDays(2),Category="Materiales",Description="Compra anticipada de cemento",Amount=200,Vat=16});
            db.SaveExpense(new Expense{WorkId=w.Id,Date=DateTime.Today,Category="Gastos de oficina",Description="=No es una fórmula + 1",Amount=50});
            db.SaveExpense(new Expense{WorkId=w.Id,Date=DateTime.Today.AddDays(1),Category="Servicios",Description="Fecha posterior al corte",Amount=9000});
            return db;
        }
        private static void FinancialTests(string folder)
        {
            Check("Migración v5, formularios de reparto y cobro, copia de obra", () =>
            {
                var file=Path.Combine(folder,"migration5.db");
                var legacyStore=new LocalStore(file);
                var start=DateTime.Today.AddDays(-2);
                var work=new Work { Title="Obra con cobros", Type=Work.Types[0], Scope="Prueba", StartDate=start, EndDate=DateTime.Today };
                legacyStore.SaveWork(work);
                var c=Item(work.Id,3,100);
                c.PlannedStartDate=start;
                c.PlannedEndDate=DateTime.Today;
                legacyStore.SaveConcept(c);
                legacyStore.SavePlan(work.Id,c.Id,Scheduling.Distribute(c,start,DateTime.Today));
                Sql(file,"DROP TABLE planned_amounts; DROP TABLE financial_works; DROP TABLE incomes; PRAGMA user_version=5;");
                var local=new LocalStore(file);
                Equal(2,local.CaptureSyncDocument(work.Id).SchemaVersion);
                Equal(1,Directory.GetFiles(folder,"migration5.db.v5-*.trazal").Length);
                var shell=new ShellViewModel(local);
                shell.OpenProgram(work,false,c.Id);
                var program=(ProgramViewModel)shell.Page;
                Equal(3,program.AmountDays.Count);
                program.EditMoney.Execute(null);
                shell.Dialog.Fields.Single(f=>f.Key=="amount").Value="50";
                shell.Dialog.Save.Execute(null);
                program=(ProgramViewModel)shell.Page;
                Equal(false,program.Freeze.CanExecute(null));
                Equal(true,program.ActionGuidance.Contains("importe"));
                program.SingleMoney.Execute(null);
                var form=shell.Dialog;
                Equal(true,form.Save.CanExecute(null));
                form.Save.Execute(null);
                Equal(300m,local.GetAmounts(work.Id).Single().Amount);
                Equal(true,((ProgramViewModel)shell.Page).Freeze.CanExecute(null));
                Equal(3,local.GetPlan(work.Id).Count);
                var comparison=new ProgramViewModel(shell,local,work,true,c.Id,start);
                Equal(true,comparison.Totals.Contains(ShellViewModel.Money(300m)));
                local.FreezeProgram(work.Id);
                var flow=new FlujoViewModel(shell,local);
                flow.AddIncome.Execute(null);
                var receipt=shell.Dialog;
                receipt.Fields.Single(f=>f.Key=="category").Value="Estimación cobrada";
                receipt.Fields.Single(f=>f.Key=="description").Value="Estimación 01";
                receipt.Fields.Single(f=>f.Key=="amount").Value="120";
                Equal(true,receipt.Save.CanExecute(null));
                receipt.Save.Execute(null);
                Equal(120m,flow.Period.Net);
                flow.EditIncome.Execute(flow.Receipts.Single());
                shell.Dialog.Fields.Single(f=>f.Key=="amount").Value="150";
                shell.Dialog.Save.Execute(null);
                Equal(150m,local.GetIncomes(work.Id).Single().Amount);
                var actual=new Trazal.Desktop.Modules.AvanceReal.Presentation.AvanceRealViewModel(shell,local);
                shell.CaptureAvance(actual,c);
                var complete=shell.Dialog;
                complete.Fields.Single(f=>f.Key=="mode").Value="Completar al 100 %";
                Equal(true,complete.Save.CanExecute(null));
                complete.Save.Execute(null);
                Equal(3m,local.GetProgress(work.Id).Single().Quantity);
                var target=new LocalStore(Path.Combine(folder,"account-copy.db"));
                target.BindSyncAccount("test-user","https://sync.test");
                using (var prepared=target.PrepareLocalWorkCopy(file))
                    Equal(1,target.CopyLocalWorks(prepared,new[]{work.Id},"test-user").Copied);
                Equal(local.CaptureSyncDocument(work.Id).ToJson(),target.CaptureSyncDocument(work.Id).ToJson());
            });
            Check("Reparto de centavos y captura física independiente", () =>
            {
                var start=DateTime.Today.AddDays(-7);
                var c=Item(Guid.NewGuid().ToString("N"),1,140333.70m);
                c.PlannedStartDate=start;
                c.PlannedEndDate=DateTime.Today;
                var days=Scheduling.DistributeMoney(c,start,DateTime.Today);
                Equal(8,days.Count);
                Equal(17541.71m,days.First().Amount);
                Equal(17541.72m,days.Last().Amount);
                Equal(c.Amount,days.Sum(d=>d.Amount));
                Reject(()=>Scheduling.ValidateAmounts(c,days.Take(7).ToList(),true));
                Reject(()=>Scheduling.ValidateAmounts(c,new[]{days[0],days[0]},false));
                Reject(()=>Scheduling.DistributeMoney(c,start.AddDays(-1),start));
            });
            Check("Flujo, avance y calendario monetario se conservan al restaurar y sincronizar", () =>
            {
                var local=ReportFixture(Path.Combine(folder,"financial"),true);
                var work=local.GetWorks().Single();
                var concept=local.GetConcepts(work.Id).Single();
                var day=work.StartDate;
                Reject(()=>local.SaveAmounts(work.Id,concept.Id,new PlannedAmount[0]));
                var snap=WorkReport.Read(local,work.Id,day.AddDays(2));
                Equal(1000m,snap.Performance.Planned);
                Equal(400m,snap.Performance.Earned);
                Equal(530m,snap.Performance.Spent);
                var flow=new FlujoViewModel(new ShellViewModel(local),local);
                flow.CutDate=day.AddDays(2);
                Equal(580m,flow.Period.Collected);
                Equal(610m,flow.Period.Paid);
                Equal(30m,flow.Period.Central);
                Equal(-30m,flow.Period.OperatingResult(500m));
                Equal(170m,flow.Period.OperatingResult(700m));
                Reject(()=>flow.Period.OperatingResult(0.001m));
                Equal(300m,flow.Period.Pending);
                Equal(200m,flow.Period.Direct);
                flow.From=day.AddDays(2);
                Equal(-232m,flow.Period.Net);
                Equal(-30m,flow.Accumulated.Net);
                var doc=local.CaptureSyncDocument(work.Id);
                Equal(3,doc.SchemaVersion);
                doc.Validate();
                var other=new LocalStore(Path.Combine(folder,"financial-copy.db"));
                Equal(true,other.ApplySyncDocument(doc,"1",null));
                Equal(doc.ToJson(),other.CaptureSyncDocument(work.Id).ToJson());
                var moneyBackup=Path.Combine(folder,"money.trazal");
                local.Backup(moneyBackup);
                using(var preview=other.PrepareRestore(moneyBackup)) other.Restore(preview);
                Equal(500m,other.GetIncomes(work.Id).Single().Amount);
                Equal(1000m,other.GetAmounts(work.Id).Single().Amount);
                var file=Path.Combine(folder,"money.xlsx");
                ExcelReport.Write(snap,file);
                Equal(9,ExcelCatalog.Read(file).Count);
            });
            Check("Atrasos reales sin alterar plazo, obras homónimas, cascada P&G y reportes sin cobros", () =>
            {
                var auditDb = new LocalStore(Path.Combine(folder, "audit-fixes.db"));
                var pStart = DateTime.Today.AddDays(-6);
                var pEnd = DateTime.Today.AddDays(-4);
                var delayedWork = new Work { Title = "Obra Homónima", Type = Work.Types[0], StartDate = pStart, EndDate = pEnd };
                var secondWork = new Work { Title = "Obra Homónima", Type = Work.Types[1], StartDate = pStart, EndDate = pEnd };
                auditDb.SaveWork(delayedWork);
                auditDb.SaveWork(secondWork);

                var c1 = new Concept { WorkId = delayedWork.Id, Code = "C-01", Description = "Excavación", Unit = "m³", Quantity = 10m, UnitPrice = 100m, PlannedStartDate = pStart, PlannedEndDate = pEnd };
                var c2 = new Concept { WorkId = secondWork.Id, Code = "C-02", Description = "Muro", Unit = "m²", Quantity = 10m, UnitPrice = 200m, PlannedStartDate = pStart, PlannedEndDate = pEnd };
                auditDb.SaveConcept(c1);
                auditDb.SaveConcept(c2);

                var shell = new ShellViewModel(auditDb);
                var budgetVm = new Trazal.Desktop.Modules.Presupuesto.Presentation.BudgetViewModel(shell, auditDb);
                var opt1 = budgetVm.WorkOptions.Single(o => o.WorkId == delayedWork.Id);
                var opt2 = budgetVm.WorkOptions.Single(o => o.WorkId == secondWork.Id);
                budgetVm.SelectedWorkOption = opt1;
                Equal(1, budgetVm.Items.Count);
                Equal(ShellViewModel.Money(1000m), budgetVm.TotalImporte);
                budgetVm.SelectedWorkOption = opt2;
                Equal(1, budgetVm.Items.Count);
                Equal(ShellViewModel.Money(2000m), budgetVm.TotalImporte);

                // SingleMoney 100% en un día autocompleta la cantidad física cuando aún no estaba distribuida
                shell.OpenProgram(delayedWork, false, c1.Id);
                var prog = (ProgramViewModel)shell.Page;
                prog.SingleMoney.Execute(null);
                shell.Dialog.Save.Execute(null);
                Equal(10m, auditDb.GetPlan(delayedWork.Id).Single().Quantity);
                Equal(1000m, auditDb.GetAmounts(delayedWork.Id).Single().Amount);
                auditDb.FreezeProgram(delayedWork.Id);

                // Avances fuera del rango planeado (inicio anticipado y término con atraso) sin modificar Work.StartDate / EndDate
                var earlyDate = pStart.AddDays(-1);
                var lateDate = pEnd.AddDays(2);
                auditDb.AddProgress(delayedWork.Id, new ProgressEntry { ConceptId = c1.Id, Date = earlyDate, Quantity = 2.1234567891m, Note = "Inicio anticipado con 10 decimales" });
                auditDb.AddProgress(delayedWork.Id, new ProgressEntry { ConceptId = c1.Id, Date = lateDate, Quantity = 10m, Note = "Terminó con 2 días de atraso" });
                Equal(pStart, auditDb.GetWorks().Single(w => w.Id == delayedWork.Id).StartDate);
                Equal(pEnd, auditDb.GetWorks().Single(w => w.Id == delayedWork.Id).EndDate);

                // Sincronización descarga obra atrasada sin fallar
                var syncDoc = auditDb.CaptureSyncDocument(delayedWork.Id);
                syncDoc.Validate();
                var replica = new LocalStore(Path.Combine(folder, "audit-replica.db"));
                Equal(true, replica.ApplySyncDocument(syncDoc, "1", null));

                // Gastos con Subcontratos (directo), Gastos de oficina de campo (campo) y fianza con incumplimiento
                auditDb.SaveExpense(new Expense { WorkId = delayedWork.Id, Date = pStart, Category = "Subcontratos", Description = "Subcontrato carpeta", Amount = 400m, Vat = 16m });
                auditDb.SaveExpense(new Expense { WorkId = delayedWork.Id, Date = pStart, Category = "Gastos de oficina de campo", Description = "Papelería campo heredada", Amount = 50m, Vat = 0m });
                auditDb.SaveExpense(new Expense { WorkId = delayedWork.Id, Date = pStart, Category = "Central · Seguros y fianzas · Penalización por incumplimiento", Description = "Cargo afianzadora", Amount = 120m, Vat = 0m });

                // Reporte sin ingresos conserva desglose de costos clasificados en Resumen
                var repNoIncome = WorkReport.Read(auditDb, delayedWork.Id, lateDate);
                var summaryMap = repNoIncome.Tables.Single(t => t.Name == "Resumen").Rows.ToDictionary(r => (string)r[0], r => r[1]);
                Equal(400m, (decimal)summaryMap["Costo directo sin IVA"]);
                Equal(120m, (decimal)summaryMap["Indirectos de oficina central sin IVA"]);
                Equal(50m, (decimal)summaryMap["Indirectos de campo sin IVA"]);
                Equal(0m, (decimal)summaryMap["Por clasificar sin IVA"]);

                // Cascada completa de Pérdidas y Ganancias en FlujoViewModel
                var flowVm = new FlujoViewModel(shell, auditDb, delayedWork);
                flowVm.CutDate = lateDate;
                flowVm.UseEarnedValueSales.Execute(null);
                Equal("1000.00", flowVm.Sales);
                Equal(true, flowVm.HasStatement);
                Equal(600m, flowVm.Statement.GrossProfit);
                Equal(170m, flowVm.Statement.OperatingExpenses);
                Equal(120m, flowVm.Statement.BondPenalties);
                Equal(430m, flowVm.Statement.OperatingResult);
                // Agregar gasto desde FlujoViewModel conserva Sales
                flowVm.AddExpense.Execute(null);
                shell.Dialog.Fields.Single(f => f.Key == "group").Value = Expense.FieldCost;
                shell.Dialog.Fields.Single(f => f.Key == "category").Value = "Seguros y fianzas";
                shell.Dialog.Fields.Single(f => f.Key == "bond").Value = "Fianza de anticipo";
                shell.Dialog.Fields.Single(f => f.Key == "description").Value = "Póliza anticipo";
                shell.Dialog.Fields.Single(f => f.Key == "amount").Value = "30";
                shell.Dialog.Save.Execute(null);
                Equal("1000.00", flowVm.Sales);
                Equal(400m, flowVm.Statement.OperatingResult);
                shell.Dispose();
            });
        }

        private static void ReportingTests(string folder)
        {
            FinancialTests(folder);
            var db=ReportFixture(Path.Combine(folder,"reports"));var w=db.GetWorks().Single();var cut=DateTime.Today.AddDays(-7);
            var report=WorkReport.Read(db,w.Id,cut);var p=report.Performance;
            Check("Curva: adelantado y gasto superior al ejecutado son estados independientes",()=>{Equal(300m,p.Planned);Equal(400m,p.Earned);Equal(500m,p.Spent);Equal(400m/300m,p.Spi.Value);Equal(.8m,p.Cpi.Value);Equal(40m,p.Percent.Value);});
            Check("Curva conserva programa completo y corta gasto y avance",()=>{Equal(1000m,p.Points.Last().Planned);Equal((decimal?)null,p.Points.Last().Earned);Equal((decimal?)null,p.Points.Last().Spent);Equal(10,p.Points.Count);Equal(100m,p.Points.First().Planned);Equal(2,report.Tables.Single(t=>t.Name=="Gastos").Rows.Count);});
            Check("Curva S muestra acumulados para cada día del periodo",()=>{
                var start=DateTime.Today;
                var end=start.AddDays(3);
                var concept=Item(w.Id,10,100);
                concept.PlannedStartDate=start;
                concept.PlannedEndDate=end;
                var plan=Scheduling.Distribute(concept,start,end);
                var snapshot=Performance.Calculate(
                    new[]{concept},
                    plan,
                    new[]{new ProgressEntry{ConceptId=concept.Id,Date=start.AddDays(1),Quantity=4},new ProgressEntry{ConceptId=concept.Id,Date=end,Quantity=10}},
                    new[]{new Expense{WorkId=w.Id,Date=start.AddDays(2),Category="Materiales",Description="Gasto diario",Amount=20}},
                    end,
                    start,
                    end);
                Equal(4,snapshot.Points.Count);
                Equal(start,snapshot.Points[0].Date);
                Equal(end,snapshot.Points[3].Date);
                Equal(250m,snapshot.Points[0].Planned);
                Equal(400m,snapshot.Points[1].Earned.Value);
                Equal(20m,snapshot.Points[2].Spent.Value);
                Equal(1000m,snapshot.Points[3].Earned.Value);
            });
            Check("Corte final usa último acumulado, no suma mediciones",()=>{var end=WorkReport.Read(db,w.Id,DateTime.Today).Performance;Equal(1000m,end.Earned);Equal(550m,end.Spent);Equal(1m,end.Spi.Value);Equal(100m,end.Percent.Value);});
            Check("Sin denominador los índices no inventan cero ni infinito",()=>{var before=WorkReport.Read(db,w.Id,DateTime.Today.AddYears(-1)).Performance;Equal((decimal?)null,before.Cpi);Equal((decimal?)null,before.Spi);var empty=Performance.Calculate(new Concept[0],new PlannedDay[0],new ProgressEntry[0],new Expense[0],cut);Equal((decimal?)null,empty.Percent);});
            Check("Redondeo de programa llega exactamente al importe contratado",()=>{var c=Item(w.Id,3,.3333m);c.PlannedStartDate=cut.AddDays(-6);c.PlannedEndDate=cut;var days=Scheduling.Distribute(c,cut.AddDays(-6),cut);var s=Performance.Calculate(new[]{c},days,new ProgressEntry[0],new Expense[0],cut);Equal(1m,s.Planned);});
            Check("Presupuesto cero mantiene valores finitos",()=>{var c=Item(w.Id,10,0);c.PlannedStartDate=cut;c.PlannedEndDate=cut;var s=Performance.Calculate(new[]{c},Scheduling.Distribute(c,cut,cut),new[]{new ProgressEntry{ConceptId=c.Id,Date=cut,Quantity=5}},new Expense[0],cut);Equal(0m,s.Earned);Equal((decimal?)null,s.Percent);});
            Check("Consulta y exportación no alteran línea base ni cantidades",()=>{var quantities=db.GetPlan(w.Id).Sum(d=>d.Quantity);var again=WorkReport.Read(db,w.Id,cut.AddDays(2));Equal(p.Points.Last().Planned,again.Performance.Points.Last().Planned);Equal(quantities,db.GetPlan(w.Id).Sum(d=>d.Quantity));Equal(true,db.IsFrozen(w.Id));});
            Check("La vista de gastos al corte usa solo gastos guardados y no movimientos ficticios",()=>{
                var view=new FlujoViewModel(new ShellViewModel(db),db);
                view.CutDate=cut;
                Equal(2,view.Items.Count);Equal(ShellViewModel.Money(500),view.SubtotalDisplay);
                Equal(ShellViewModel.Money(80),view.TaxDisplay);Equal(ShellViewModel.Money(580),view.TotalDisplay);
            });
            Check("Vista bloquea exportación sin corte y resalta Curva S",()=>{var shell=new ShellViewModel(db);shell.OpenPerformance(w);Equal(true,shell.IsPerformanceSection);Equal(false,shell.IsWorksSection);var view=(PerformanceViewModel)shell.Page;view.Cut=null;Equal(false,view.Pdf.CanExecute(null));Equal(false,view.Excel.CanExecute(null));view.Cut=cut;Equal(true,view.Pdf.CanExecute(null));Equal("0.80",view.Cpi);});
            var xlsx=Path.Combine(folder,"report.xlsx");
            Check("Excel real contiene ocho hojas, importes y claves con ceros",()=>{ExcelReport.Write(report,xlsx);var sheets=ExcelCatalog.Read(xlsx);Equal(8,sheets.Count);Equal("0007",sheets.Single(s=>s.Name=="Presupuesto").Cell(4,0));Equal("400",sheets[0].Rows.First(r=>r[0]=="Ejecutado al corte (EV)")[1]);Equal("500",sheets[0].Rows.First(r=>r[0]=="Gastos al corte (AC)")[1]);});
            Check("Excel trata descripciones como texto, incluso si empiezan con igual",()=>{ExcelReport.Write(WorkReport.Read(db,w.Id,DateTime.Today),xlsx);using(var zip=ZipFile.OpenRead(xlsx))using(var reader=new StreamReader(zip.GetEntry("xl/worksheets/sheet5.xml").Open())){var xml=reader.ReadToEnd();Equal(true,xml.Contains("=No es una fórmula"));Equal(false,xml.Contains("<f>"));}});
            Check("Fallo de exportación conserva el archivo anterior",()=>{var target=Path.Combine(folder,"existing.txt");File.WriteAllText(target,"anterior");try{WorkReport.WriteAtomically(target,temp=>{File.WriteAllText(temp,"parcial");throw new IOException("Prueba");});}catch(IOException){}Equal("anterior",File.ReadAllText(target));});
            Check("PDF genera documento local sin Office",()=>{var pdf=Path.Combine(folder,"report.pdf");PdfReport.Write(report,pdf);Equal("%PDF-",System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf),0,5));Equal(true,new FileInfo(pdf).Length>10000);});
            var backup=Path.Combine(folder,"valid.trazal");db.Backup(backup);var original=File.ReadAllBytes(backup);
            Check("Preparar y cancelar restauración no toca base ni respaldo",()=>{using(var preview=db.PrepareRestore(backup)){Equal(1,preview.WorkCount);Equal(3,preview.ProgressCount);Equal(4,preview.ExpenseCount);}Equal(true,original.SequenceEqual(File.ReadAllBytes(backup)));Equal(1,db.GetWorks().Count);});
            Check("Restaurar reemplaza todas las obras y conserva copia automática",()=>{var added=new Work{Title="Obra posterior",Type=Work.Types[0]};db.SaveWork(added);using(var preview=db.PrepareRestore(backup)){var before=db.Restore(preview);Equal(2,new LocalStore(before).GetWorks().Count);}Equal(1,db.GetWorks().Count);Equal(3,db.GetProgress(w.Id).Count);Equal(true,db.IsFrozen(w.Id));Equal(true,original.SequenceEqual(File.ReadAllBytes(backup)));});
            Check("Rechaza archivo inválido sin perder obras",()=>{var invalid=Path.Combine(folder,"invalid.trazal");File.WriteAllText(invalid,"no sqlite");bool rejected=false;try{using(var preview=db.PrepareRestore(invalid)){} }catch(Exception){rejected=true;}Equal(true,rejected);Equal(1,db.GetWorks().Count);});
            Check("Rechaza versión futura y auto-restauración",()=>{Reject(()=>db.PrepareRestore(db.FilePath));var future=Path.Combine(folder,"future.trazal");db.Backup(future);Sql(future,"PRAGMA user_version=999;");Reject(()=>db.PrepareRestore(future));Equal(1,db.GetWorks().Count);});
            Check("Rechaza esquema incompleto aunque declare versión válida",()=>{var broken=Path.Combine(folder,"broken.trazal");db.Backup(broken);Sql(broken,"DROP TABLE expenses;");bool rejected=false;try{using(var preview=db.PrepareRestore(broken)){} }catch(Exception){rejected=true;}Equal(true,rejected);Equal(4,db.GetExpenses(w.Id).Count);});
            Check("Restaura respaldo v2 migrando solo la copia de trabajo",()=>{var old=Path.Combine(folder,"old.trazal");db.Backup(old);Sql(old,"DROP TABLE progress;DROP TABLE planned_days;DROP TABLE baselines;PRAGMA user_version=2;");var bytes=File.ReadAllBytes(old);using(var preview=db.PrepareRestore(old)){Equal(0,preview.ProgressCount);db.Restore(preview);}Equal(true,bytes.SequenceEqual(File.ReadAllBytes(old)));Equal(4,db.GetExpenses(w.Id).Count);Equal(false,db.IsFrozen(w.Id));});
            Check("Borrador no presenta SPI o CPI como línea base aprobada",()=>{var view=new PerformanceViewModel(new ShellViewModel(db),db,w);Equal("Sin línea base",view.Spi);Equal("Sin línea base",view.Cpi);});
            Check("Curva S global habilita PV, EV y AC conforme se registran",()=>{
                var stagedDb=new LocalStore(Path.Combine(folder,"curve-stages.db"));
                var start=DateTime.Today.AddDays(-2);
                var stagedWork=new Work{Title="Curva por etapas",Type=Work.Types[0],StartDate=start,EndDate=DateTime.Today};stagedDb.SaveWork(stagedWork);
                var stagedConcept=Item(stagedWork.Id,10,100);stagedConcept.PlannedStartDate=start;stagedConcept.PlannedEndDate=DateTime.Today;stagedDb.SaveConcept(stagedConcept);
                stagedDb.SavePlan(stagedWork.Id,stagedConcept.Id,Scheduling.Distribute(stagedConcept,start,DateTime.Today));stagedDb.FreezeProgram(stagedWork.Id);
                var shell=new ShellViewModel(stagedDb);shell.ShowPerformance.Execute(null);
                var view=(PerformanceViewModel)shell.Page;
                Equal(true,shell.IsPerformanceSection);Equal(false,shell.IsWorksSection);
                Equal(true,view.HasProgram);Equal(false,view.HasProgress);Equal(false,view.HasExpenses);
                Equal((int)(stagedWork.EndDate.Date-start.Date).TotalDays+1,view.Snapshot.Points.Count);
                Equal(true,view.Snapshot.Points.All(point=>!point.Earned.HasValue&&!point.Spent.HasValue));
                stagedDb.AddProgress(stagedWork.Id,new ProgressEntry{ConceptId=stagedConcept.Id,Date=DateTime.Today,Quantity=5});
                shell.ShowPerformance.Execute(null);view=(PerformanceViewModel)shell.Page;
                Equal(true,view.HasProgram);Equal(true,view.HasProgress);Equal(false,view.HasExpenses);
                Equal(ShellViewModel.Money(-500),view.ScheduleVariance);Equal("0.50",view.Spi);
                stagedDb.SaveExpense(new Expense{WorkId=stagedWork.Id,Date=DateTime.Today,Category="Materiales",Description="Costo registrado",Amount=200});
                shell.ShowPerformance.Execute(null);view=(PerformanceViewModel)shell.Page;
                Equal(true,view.HasExpenses);Equal(true,view.HasCostComparison);Equal(ShellViewModel.Money(300),view.CostVariance);
                Equal("2.50",view.Cpi);Equal(ShellViewModel.Money(400),view.EstimateAtCompletion);
                Equal(ShellViewModel.Money(200),view.EstimateToComplete);
                Equal(start.AddDays(5).ToString("dd/MM/yyyy",System.Globalization.CultureInfo.GetCultureInfo("es-MX")),view.EstimatedFinish);

                // Obra de 1 día al 10 % proyecta 10 días naturales (9 días de atraso) en lugar de 0
                var oneDayWork=new Work{Title="Obra de un día",Type=Work.Types[0],StartDate=start,EndDate=start};stagedDb.SaveWork(oneDayWork);
                var oneDayConcept=Item(oneDayWork.Id,100,10);oneDayConcept.PlannedStartDate=start;oneDayConcept.PlannedEndDate=start;stagedDb.SaveConcept(oneDayConcept);
                stagedDb.SavePlan(oneDayWork.Id,oneDayConcept.Id,Scheduling.Distribute(oneDayConcept,start,start));stagedDb.FreezeProgram(oneDayWork.Id);
                stagedDb.AddProgress(oneDayWork.Id,new ProgressEntry{ConceptId=oneDayConcept.Id,Date=start,Quantity=10});
                var oneDayView=new PerformanceViewModel(shell,stagedDb,oneDayWork,start);
                Equal(start.AddDays(9).ToString("dd/MM/yyyy",System.Globalization.CultureInfo.GetCultureInfo("es-MX")),oneDayView.EstimatedFinish);
            });
        }
        private static void Sql(string path,string sql)
        {using(var c=new System.Data.SQLite.SQLiteConnection("Data Source="+path+";Pooling=False")){c.Open();using(var cmd=c.CreateCommand()){cmd.CommandText=sql;cmd.ExecuteNonQuery();}}}
        private static void ReportsQa(string folder,bool ui)
        {
            var db=ReportFixture(folder);var work=db.GetWorks().First();var cut=DateTime.Today.AddDays(-7);var report=WorkReport.Read(db,work.Id,cut);
            PdfReport.Write(report,Path.Combine(folder,"reporte-prueba.pdf"));ExcelReport.Write(report,Path.Combine(folder,"reporte-prueba.xlsx"));db.Backup(Path.Combine(folder,"respaldo-prueba.trazal"));
            if(!ui)return;
            System.Threading.Thread.CurrentThread.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("es-MX");
            System.Windows.FrameworkElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.FrameworkElement),new System.Windows.FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("es-MX")));
            var app=new System.Windows.Application();
            foreach(var name in new[]{"Styles.xaml","DateControls.xaml"})app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary{Source=new Uri("/Trazal;component/"+name,UriKind.Relative)});
            var shell=new ShellViewModel(db);Theme.Apply("Claro");shell.OpenPerformance(work);((PerformanceViewModel)shell.Page).Cut=cut;
            app.Run(new MainWindow{DataContext=shell,Title="Trazal · Revisión de reportes",Width=1280,Height=900});
        }
    }
}
