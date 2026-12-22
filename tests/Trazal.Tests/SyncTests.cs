using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private sealed class FakeCloud : ISyncRemote
        {
            public string Origin=>"https://sync.test";public string User="test-user";public bool DropAfterWrite;
            public int Writes;private long clock;
            public readonly Dictionary<string,CloudWork> Works=new Dictionary<string,CloudWork>();
            private readonly Dictionary<string,string> receipts=new Dictionary<string,string>();
            public Task<string> UserAsync(CancellationToken token)=>Task.FromResult(User);
            public Task<string> PutAsync(SyncJob job,CancellationToken token)
            {
                string prior;if(receipts.TryGetValue(job.RequestId,out prior))return Task.FromResult(prior);
                CloudWork current;Works.TryGetValue(job.WorkId,out current);
                if((current?.Revision??"0")!=job.Revision)throw new CloudException(409,"revision_conflict","Otra computadora modificó la obra.");
                var revision=(++clock).ToString();Works[job.WorkId]=new CloudWork{Revision=revision,Document=SyncJson.Read<SyncDocument>(job.Json)};receipts[job.RequestId]=revision;Writes++;
                if(DropAfterWrite){DropAfterWrite=false;throw new IOException("Se perdió la respuesta después del envío.");}return Task.FromResult(revision);
            }
            public Task<CloudChanges> ChangesAsync(string cursor,CancellationToken token)
            {
                var rows=Works.Where(p=>long.Parse(p.Value.Revision)>long.Parse(cursor)).OrderBy(p=>long.Parse(p.Value.Revision)).Select(p=>new CloudChange{Id=p.Key,Revision=p.Value.Revision}).ToList();
                return Task.FromResult(new CloudChanges{Changes=rows,NextCursor=rows.LastOrDefault()?.Revision??cursor,HasMore=false});
            }
            public Task<CloudWork> GetAsync(string id,CancellationToken token)=>Task.FromResult(Works[id]);
        }
        private static void SyncTests(string folder)
        {
            Check("Comprobar conexión valida la cuenta sin subir ni vincular obras",()=>{
                var local=ReportFixture(Path.Combine(folder,"probe"));var remote=new FakeCloud();
                var before=local.CaptureSyncDocument(local.GetWorks().Single().Id).ToJson();
                new SyncEngine(local,remote,"test-user").CheckConnectionAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal(0,remote.Writes);Equal(0,local.GetSyncStates().Count);Equal("0",local.SyncCursor);
                Equal(before,local.CaptureSyncDocument(local.GetWorks().Single().Id).ToJson());
                local.BindSyncAccount("another-user","https://another.test");
            });
            Check("Cuenta remota distinta del espacio se rechaza antes de enviar",()=>{
                var local=ReportFixture(Path.Combine(folder,"identity-guard"));var remote=new FakeCloud{User="wrong-user"};
                var engine=new SyncEngine(local,remote,"expected-user");
                foreach(var action in new Func<Task>[] {()=>engine.CheckConnectionAsync(CancellationToken.None),()=>engine.RunAsync(CancellationToken.None)})
                {
                    bool rejected=false;try{action().GetAwaiter().GetResult();}catch(CloudException ex){Equal("identity_mismatch",ex.Code);rejected=true;}
                    Equal(true,rejected);
                }
                Equal(0,remote.Writes);Equal(0,local.GetSyncStates().Count);Equal("0",local.SyncCursor);
                local.BindSyncAccount("expected-user",remote.Origin);
            });
            Check("Respuesta remota sin UID no habilita conexión",()=>{
                var local=new LocalStore(Path.Combine(folder,"empty-uid.db"));var remote=new FakeCloud{User=""};
                bool rejected=false;try{new SyncEngine(local,remote).CheckConnectionAsync(CancellationToken.None).GetAwaiter().GetResult();}catch(CloudException){rejected=true;}
                Equal(true,rejected);Equal(0,remote.Writes);
            });
            Check("Sincronización explica sesión, correo y servidor pendientes",()=>{
                var local=new LocalStore(Path.Combine(folder,"readiness.db"));var shell=new ShellViewModel(local);
                shell.ConfigureAccount(null,true,"",()=>{});shell.ShowSync.Execute(null);
                Equal(true,((SyncViewModel)shell.Page).Guidance.Contains("Inicia sesión"));
                var provider=new FakeIdentity{Verified=false};var session=new Trazal.Identity.Application.AccountSession(provider,new MemorySession(),provider.Clock);
                Login(session);shell.ConfigureAccount(session,true,"",()=>{});shell.ShowSync.Execute(null);
                Equal(true,((SyncViewModel)shell.Page).Guidance.Contains("Confirma tu correo"));
                provider.Verified=true;session.CheckIdentityAsync(CancellationToken.None).GetAwaiter().GetResult();shell.ShowSync.Execute(null);
                Equal(true,((SyncViewModel)shell.Page).Guidance.Contains("Falta configurar el servidor"));
                Equal(false,((SyncViewModel)shell.Page).CheckConnection.CanExecute(null));
            });
            Check("Comprobación de conexión muestra resultado y conserva obras locales",()=>{
                var local=ReportFixture(Path.Combine(folder,"probe-ui"));var shell=new ShellViewModel(local);var remote=new FakeCloud();
                shell.ConfigureSync(remote,"test-user");shell.CheckSyncConnection().GetAwaiter().GetResult();
                var view=(SyncViewModel)shell.Page;Equal(true,view.HasResult);Equal(true,view.Result.Contains("No se enviaron"));
                Equal(0,remote.Writes);Equal(false,shell.IsBusy);Equal(true,view.CheckConnection.CanExecute(null));
            });
            var db=ReportFixture(Path.Combine(folder,"cloud-source"));var w=db.GetWorks().Single();
            Check("Contrato de sincronización v2 conserva decimales, fechas de obra/concepto y programa",()=>{
                var snapshot=db.CaptureSyncDocument(w.Id);snapshot.Validate();
                Equal(2,snapshot.SchemaVersion);
                Equal(w.StartDate.ToString("yyyy-MM-dd"),snapshot.Work.StartDate);
                Equal(w.EndDate.ToString("yyyy-MM-dd"),snapshot.Work.EndDate);
                var restored=SyncJson.Read<SyncDocument>(snapshot.ToJson());
                Equal(snapshot.ToJson(),restored.ToJson());Equal("100",restored.Concepts.Single().Quantity);Equal(true,restored.Frozen);
                // Rechaza nuevas escrituras con schemaVersion 1
                restored.SchemaVersion=1;Reject(()=>restored.Validate());
                // Rechaza concepto fuera del rango de la obra
                restored.SchemaVersion=2;restored.Concepts[0].PlannedStartDate=w.StartDate.AddDays(-1).ToString("yyyy-MM-dd");Reject(()=>restored.Validate());
                // Rechaza día del programa fuera del rango del concepto
                restored.Concepts[0].PlannedStartDate=w.StartDate.AddDays(2).ToString("yyyy-MM-dd");Reject(()=>restored.Validate());
            });
            Check("PUT serializa exactamente los campos requeridos del contrato v2",()=>{
                const string workId="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
                const string conceptId="bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
                const string expenseId="cccccccccccccccccccccccccccccccc";
                const string progressId="dddddddddddddddddddddddddddddddd";
                var document=new SyncDocument
                {
                    Work=new SyncWork{Id=workId,Title="Obra",Type=Work.Types[0],Scope="",Vat=null,CreatedAt="2026-01-01T00:00:00Z",StartDate="2026-01-01",EndDate="2026-12-31"},
                    Frozen=true,
                    Concepts={new SyncConcept{Id=conceptId,Code="C1",Description="Muro",Unit="m",Quantity="10",UnitPrice="2.5",PlannedStartDate="2026-01-01",PlannedEndDate="2026-12-31"}},
                    Plan={new SyncDay{ConceptId=conceptId,Date="2026-01-02",Quantity="10"}},
                    Progress={new SyncProgress{Id=progressId,ConceptId=conceptId,Date="2026-01-04",Quantity="5",Note=""}},
                    Expenses={new SyncExpense{Id=expenseId,Date="2026-01-03",Category="Materiales",Description="Cemento",Amount="5.25",Vat="16"}}
                };
                document.Validate();
                Equal("{\"schemaVersion\":2,\"work\":{\"id\":\""+workId+"\",\"title\":\"Obra\",\"type\":\"Caminos y carreteras\",\"scope\":\"\",\"vat\":null,\"createdAt\":\"2026-01-01T00:00:00Z\",\"startDate\":\"2026-01-01\",\"endDate\":\"2026-12-31\"},\"frozen\":true,\"concepts\":[{\"id\":\""+conceptId+"\",\"code\":\"C1\",\"description\":\"Muro\",\"unit\":\"m\",\"quantity\":\"10\",\"unitPrice\":\"2.5\",\"plannedStartDate\":\"2026-01-01\",\"plannedEndDate\":\"2026-12-31\"}],\"plan\":[{\"conceptId\":\""+conceptId+"\",\"date\":\"2026-01-02\",\"quantity\":\"10\"}],\"progress\":[{\"id\":\""+progressId+"\",\"conceptId\":\""+conceptId+"\",\"date\":\"2026-01-04\",\"quantity\":\"5\",\"note\":\"\"}],\"expenses\":[{\"id\":\""+expenseId+"\",\"date\":\"2026-01-03\",\"category\":\"Materiales\",\"description\":\"Cemento\",\"amount\":\"5.25\",\"vat\":\"16\"}]}",document.ToJson());
            });
            Check("GET remoto con actualDates se deserializa sin reenviar actualDates en PUT",()=>{
                var snapshot=db.CaptureSyncDocument(w.Id);
                var payloadJson="{\"revision\":\"7\",\"document\":"+snapshot.ToJson()+",\"actualDates\":{\"work\":{\"startDate\":\"2026-11-22\",\"endDate\":null},\"concepts\":[]}}";
                var cw=SyncJson.Read<CloudWork>(payloadJson);
                Equal("7",cw.Revision);Equal(2,cw.Document.SchemaVersion);
                Equal(false,cw.Document.ToJson().Contains("actualDates"));
            });
            Check("Documento v1 almacenado se descarga y actualiza a v2 preservando línea base y avances",()=>{
                var legacyId=Guid.NewGuid().ToString("N");var cid=Guid.NewGuid().ToString("N");
                var s0=DateTime.Today.AddDays(-4).ToString("yyyy-MM-dd");var e0=DateTime.Today.ToString("yyyy-MM-dd");
                var v1Json="{\"schemaVersion\":1,\"work\":{\"id\":\""+legacyId+"\",\"title\":\"Obra v1 remota\",\"type\":\"Caminos y carreteras\",\"scope\":\"\",\"vat\":\"16\",\"createdAt\":\"2026-01-01T00:00:00Z\"},\"frozen\":true,\"concepts\":[{\"id\":\""+cid+"\",\"code\":\"0001\",\"description\":\"Banqueta\",\"unit\":\"m²\",\"quantity\":\"10\",\"unitPrice\":\"50\"}],\"plan\":[{\"conceptId\":\""+cid+"\",\"date\":\""+s0+"\",\"quantity\":\"5\"},{\"conceptId\":\""+cid+"\",\"date\":\""+e0+"\",\"quantity\":\"5\"}],\"progress\":[{\"id\":\""+Guid.NewGuid().ToString("N")+"\",\"conceptId\":\""+cid+"\",\"date\":\""+s0+"\",\"quantity\":\"5\",\"note\":\"Primer corte\"}],\"expenses\":[]}";
                var v1Doc=SyncJson.Read<SyncDocument>(v1Json);
                Reject(()=>v1Doc.Validate());
                var local=new LocalStore(Path.Combine(folder,"upgrade-v1.db"));
                local.BindSyncAccount("test-user","https://sync.test");
                Equal(true,local.ApplySyncDocument(v1Doc,"3",null));
                var upgraded=local.CaptureSyncDocument(legacyId);
                Equal(2,upgraded.SchemaVersion);Equal(s0,upgraded.Work.StartDate);Equal(e0,upgraded.Work.EndDate);
                Equal(s0,upgraded.Concepts.Single().PlannedStartDate);Equal(e0,upgraded.Concepts.Single().PlannedEndDate);
                Equal(true,upgraded.Frozen);Equal(1,upgraded.Progress.Count);
                // Queda listo en cola para enviar actualización v2 con revision "3"
                var job=local.QueueSyncWork(legacyId);
                Equal(true,job!=null);Equal("3",job.Revision);
                Equal(2,SyncJson.Read<SyncDocument>(job.Json).SchemaVersion);
            });
            Check("Cuenta vinculada no puede cambiar de usuario ni servidor",()=>{db.BindSyncAccount("test-user","https://sync.test");bool failed=false;try{db.BindSyncAccount("other","https://sync.test");}catch(InvalidOperationException){failed=true;}Equal(true,failed);failed=false;try{db.BindSyncAccount("test-user","https://other.test");}catch(InvalidOperationException){failed=true;}Equal(true,failed);});
            Check("Cola durable conserva solicitud y documento tras reiniciar",()=>{var job=db.QueueSyncWork(w.Id);var again=new LocalStore(db.FilePath).QueueSyncWork(w.Id);Equal(job.RequestId,again.RequestId);Equal(job.Json,again.Json);});
            Check("Edición durante envío queda pendiente después de confirmar",()=>{var job=db.QueueSyncWork(w.Id);w.Title="Editada mientras se enviaba";db.SaveWork(w);db.AcknowledgeSync(job,"1");var next=db.QueueSyncWork(w.Id);Equal(false,job.RequestId==next.RequestId);Equal("1",next.Revision);Equal(w.Title,SyncJson.Read<SyncDocument>(next.Json).Work.Title);db.DiscardRejectedJob(next);});
            var a=ReportFixture(Path.Combine(folder,"device-a"));var aw=a.GetWorks().Single();var b=new LocalStore(Path.Combine(folder,"device-b.db"));var cloud=new FakeCloud();
            Check("Dos SQLite comparten obra mediante subida y descarga completas",()=>{
                Equal(1,new SyncEngine(a,cloud).RunAsync(CancellationToken.None).GetAwaiter().GetResult().Uploaded);
                Equal(1,new SyncEngine(b,cloud).RunAsync(CancellationToken.None).GetAwaiter().GetResult().Downloaded);
                Equal(a.CaptureSyncDocument(aw.Id).ToJson(),b.CaptureSyncDocument(aw.Id).ToJson());Equal(0,new SyncEngine(a,cloud).RunAsync(CancellationToken.None).GetAwaiter().GetResult().Uploaded);
            });
            Check("Ediciones en dos equipos generan conflicto sin sobrescribir",()=>{
                var bw=b.GetWorks().Single();bw.Title="Cambio desde B";b.SaveWork(bw);new SyncEngine(b,cloud).RunAsync(CancellationToken.None).GetAwaiter().GetResult();
                aw.Title="Cambio local A";a.SaveWork(aw);var result=new SyncEngine(a,cloud).RunAsync(CancellationToken.None).GetAwaiter().GetResult();Equal(1,result.Conflicts);Equal("Cambio local A",a.GetWorks().Single().Title);Equal("Cambio desde B",cloud.Works[aw.Id].Document.Work.Title);Equal((SyncJob)null,a.QueueSyncWork(aw.Id));
            });
            Check("Respuesta perdida se reintenta sin duplicar revisión ni registros",()=>{
                var c=ReportFixture(Path.Combine(folder,"retry"));var remote=new FakeCloud{DropAfterWrite=true};bool failed=false;
                try{new SyncEngine(c,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult();}catch(IOException){failed=true;}Equal(true,failed);
                var cw=c.GetWorks().Single();var job=c.QueueSyncWork(cw.Id);var reopened=new LocalStore(c.FilePath);Equal(job.RequestId,reopened.QueueSyncWork(cw.Id).RequestId);
                new SyncEngine(reopened,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult();Equal(1,remote.Writes);Equal((SyncJob)null,reopened.QueueSyncWork(cw.Id));
            });
            Check("Descarga no pisa una edición ocurrida durante la petición",()=>{
                var local=b.CaptureSyncDocument(aw.Id);var hash=SyncJson.Hash(local.ToJson());var work=b.GetWorks().Single();work.Title="Edición mientras descarga";b.SaveWork(work);
                Equal(false,b.ApplySyncDocument(local,"3",hash));Equal(work.Title,b.GetWorks().Single().Title);
            });
            Check("Descarga inválida revierte todo y conserva la obra",()=>{var doc=b.CaptureSyncDocument(aw.Id);var before=doc.ToJson();doc.Progress[0].Quantity="999999";Reject(()=>b.ApplySyncDocument(doc,"99",SyncJson.Hash(before)));Equal(before,b.CaptureSyncDocument(aw.Id).ToJson());});
            Check("Restaurar respaldo elimina cola, cursor y vinculación anteriores",()=>{var path=Path.Combine(folder,"cloud.trazal");db.Backup(path);using(var prepared=db.PrepareRestore(path))db.Restore(prepared);Equal(0,db.GetSyncStates().Count);Equal("0",db.SyncCursor);db.BindSyncAccount("restored-account","https://sync.test");Equal(true,db.QueueSyncWork(w.Id)!=null);});
            Check("Migración v4 a v5 conserva obras, programa, avances y limpia cola v1",()=>{
                var file=Path.Combine(folder,"v4.db");
                var legacyId=Guid.NewGuid().ToString("N");var cid=Guid.NewGuid().ToString("N");
                var d1=DateTime.Today.AddDays(-3).ToString("yyyy-MM-dd");var d2=DateTime.Today.ToString("yyyy-MM-dd");
                // Construye manualmente una base SQLite con esquema v4 real (sin columnas start_date/end_date/planned_start_date/planned_end_date)
                Sql(file,string.Format(@"CREATE TABLE works(id TEXT PRIMARY KEY,title TEXT NOT NULL,type TEXT NOT NULL,scope TEXT NOT NULL,vat TEXT,created TEXT NOT NULL);
CREATE TABLE concepts(id TEXT PRIMARY KEY,work_id TEXT NOT NULL REFERENCES works(id),code TEXT NOT NULL COLLATE NOCASE,description TEXT NOT NULL,unit TEXT NOT NULL,quantity TEXT NOT NULL,price TEXT NOT NULL,UNIQUE(work_id,code));
CREATE TABLE settings(key TEXT PRIMARY KEY,value TEXT NOT NULL);
CREATE TABLE expenses(id TEXT PRIMARY KEY,work_id TEXT NOT NULL REFERENCES works(id),date TEXT NOT NULL,category TEXT NOT NULL,description TEXT NOT NULL,amount TEXT NOT NULL,vat TEXT NOT NULL);
CREATE TABLE planned_days(concept_id TEXT NOT NULL REFERENCES concepts(id),date TEXT NOT NULL,quantity TEXT NOT NULL,PRIMARY KEY(concept_id,date));
CREATE TABLE baselines(work_id TEXT PRIMARY KEY REFERENCES works(id),approved TEXT NOT NULL);
CREATE TABLE progress(id TEXT PRIMARY KEY,concept_id TEXT NOT NULL REFERENCES concepts(id),date TEXT NOT NULL,quantity TEXT NOT NULL,note TEXT NOT NULL,UNIQUE(concept_id,date));
CREATE TABLE cloud_identity(id INTEGER PRIMARY KEY CHECK(id=1),uid TEXT NOT NULL,origin TEXT NOT NULL,cursor TEXT NOT NULL DEFAULT '0');
CREATE TABLE cloud_state(work_id TEXT PRIMARY KEY REFERENCES works(id),revision TEXT NOT NULL DEFAULT '0',synced_hash TEXT NOT NULL DEFAULT '',conflict TEXT NOT NULL DEFAULT '');
CREATE TABLE cloud_outbox(work_id TEXT PRIMARY KEY REFERENCES works(id),request_id TEXT NOT NULL,revision TEXT NOT NULL,payload TEXT NOT NULL,hash TEXT NOT NULL);
INSERT INTO works VALUES('{0}','Obra v4','Caminos y carreteras','','16','2026-01-01T00:00:00Z');
INSERT INTO concepts VALUES('{1}','{0}','0001','Banqueta','m²','10','25');
INSERT INTO planned_days VALUES('{1}','{2}','5'),('{1}','{3}','5');
INSERT INTO baselines VALUES('{0}','2026-01-02T00:00:00Z');
INSERT INTO cloud_identity VALUES(1,'u1','https://sync.test','1');
INSERT INTO cloud_state VALUES('{0}','1','oldhash','');
INSERT INTO cloud_outbox VALUES('{0}','req1','1','{{""schemaVersion"":1}}','oldhash');
PRAGMA user_version=4;",legacyId,cid,d1,d2));
                var migrated=new LocalStore(file);
                var mw=migrated.GetWorks().Single();
                Equal("Obra v4",mw.Title);Equal(DateTime.Today.AddDays(-3),mw.StartDate);Equal(DateTime.Today,mw.EndDate);
                var mc=migrated.GetConcepts(legacyId).Single();
                Equal(DateTime.Today.AddDays(-3),mc.PlannedStartDate);Equal(DateTime.Today,mc.PlannedEndDate);
                Equal(true,migrated.IsFrozen(legacyId));
                Equal(1,Directory.GetFiles(folder,"v4.db.v4-*.trazal").Length);
                var nextJob=migrated.QueueSyncWork(legacyId);
                Equal(true,nextJob!=null);Equal("1",nextJob.Revision);
                Equal(2,SyncJson.Read<SyncDocument>(nextJob.Json).SchemaVersion);
            });
            Check("Vista de sincronización marca navegación y no simula sesión",()=>{var shell=new ShellViewModel(db);shell.ShowSync.Execute(null);Equal(true,shell.IsSyncSection);Equal(false,shell.IsWorksSection);Equal(false,((SyncViewModel)shell.Page).Run.CanExecute(null));});
            Check("Transporte rechaza HTTP público y credenciales en URL",()=>{Reject(()=>new CloudClient("http://server.test",_=>Task.FromResult("token")));Reject(()=>new CloudClient("https://user:password@server.test",_=>Task.FromResult("token")));});
        }
        private static int HttpSyncQa(string folder,string origin)
        {
            try
            {
                var a=ReportFixture(Path.Combine(folder,"http-a"),true);var b=new LocalStore(Path.Combine(folder,"http-b.db"));
                var aw=a.GetWorks().Single();
                a.SaveExpense(new Expense{WorkId=aw.Id,Date=aw.StartDate,Category="Central · Seguros y fianzas · Fianza de cumplimiento",Description="Fianza E2E",Amount=125m,Vat=16m});
                using(var remote=new CloudClient(origin,_=>Task.FromResult("integration-test"),true))
                {
                    var first=new SyncEngine(a,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult();Equal(1,first.Uploaded);
                    var second=new SyncEngine(b,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult();Equal(1,second.Downloaded);
                    var wa=a.GetWorks().Single();Equal(a.CaptureSyncDocument(wa.Id).ToJson(),b.CaptureSyncDocument(wa.Id).ToJson());
                    // Editar el programa fijado desde A llega a B con su historial
                    var editedConcept=a.GetConcepts(wa.Id).Single();editedConcept.UnitPrice+=1m;
                    a.SaveConcept(editedConcept,new ProgramEdit{Author="Equipo A",Reason="Ajuste E2E"});
                    var edited=new SyncEngine(a,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult();Equal(1,edited.Uploaded);Equal(0,edited.Conflicts);
                    Equal(1,new SyncEngine(b,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult().Downloaded);
                    Equal("Equipo A",b.GetProgramChanges(wa.Id).Single().Author);Equal(a.CaptureSyncDocument(wa.Id).ToJson(),b.CaptureSyncDocument(wa.Id).ToJson());
                    var wb=b.GetWorks().Single();wb.Title="Edición HTTP desde B";b.SaveWork(wb);Equal(1,new SyncEngine(b,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult().Uploaded);
                    Equal(1,new SyncEngine(a,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult().Downloaded);Equal(wb.Title,a.GetWorks().Single().Title);
                    wa=a.GetWorks().Single();wa.Title="Conflicto local A";a.SaveWork(wa);wb.Title="Cambio ganador B";b.SaveWork(wb);new SyncEngine(b,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult();Equal(1,new SyncEngine(a,remote).RunAsync(CancellationToken.None).GetAwaiter().GetResult().Conflicts);Equal(wa.Title,a.GetWorks().Single().Title);
                }
                Console.WriteLine("OK HTTP: SQLite A -> Worker handler -> PostgreSQL -> SQLite B; actualización, programa fijado editado y conflicto verificados.");return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        private static void PreviewSyncQa(string folder)
        {
            var store=ReportFixture(folder);
            var app=new System.Windows.Application();
            foreach(var name in new[]{"Styles.xaml","DateControls.xaml"})app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary{Source=new Uri("/Trazal;component/"+name,UriKind.Relative)});
            var shell=new ShellViewModel(store);Theme.Apply("Claro");shell.ShowSync.Execute(null);
            app.Run(new MainWindow{DataContext=shell,Title="Trazal · Revisión de sincronización",Width=1100,Height=760,ShowActivated=false});
        }
    }
}
