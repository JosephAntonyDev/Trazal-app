using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    public sealed partial class LocalStore
    {
        private static void EnsureNotFrozen(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            if (IsFrozen(db, tx, workId))
                throw new ArgumentException("El programa ya está fijado.");
        }
        public bool IsFrozen(string workId)
        { using(var db=Open()) return IsFrozen(db, null, workId); }

        public void ImportConcepts(string workId, IList<Concept> concepts, ProgramEdit edit = null)
        {
            if(concepts.Count==0) throw new ArgumentException("Selecciona al menos un concepto.");
            foreach(var c in concepts) { c.Validate(); if(c.WorkId!=workId) throw new ArgumentException("El concepto pertenece a otra obra."); }
            if(concepts.Select(c=>c.Code.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=concepts.Count)
                throw new ArgumentException("Hay claves repetidas en la selección.");
            using(var db=Open()) using(var tx=db.BeginTransaction())
            {
                var work=ReadWork(db,tx,workId);
                if(work==null) throw new ArgumentException("La obra no está disponible.");
                var currentCount = Convert.ToInt32(Scalar(db,"SELECT COUNT(*) FROM concepts WHERE work_id=@p0",tx,workId));
                if(currentCount + concepts.Count > 2000)
                    throw new ArgumentException("Esta importación superaría el límite de 2,000 conceptos por obra.");
                foreach(var c in concepts) Rules.ValidateConceptRange(work,c);
                foreach(var c in concepts)
                {
                    if(Scalar(db,"SELECT id FROM concepts WHERE work_id=@p0 AND code=@p1",tx,workId,c.Code.Trim())!=null)
                        throw new ArgumentException("La clave " + c.Code + " ya existe. No se importó ninguna fila.");
                    Execute(db,"INSERT INTO concepts(id,work_id,code,description,unit,quantity,price,planned_start_date,planned_end_date) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",tx,c.Id,workId,c.Code.Trim(),c.Description.Trim(),c.Unit.Trim(),Number(c.Quantity),Number(c.UnitPrice),DayText(c.PlannedStartDate),DayText(c.PlannedEndDate));
                }
                RecordProgramChange(db, tx, workId, edit, "Catálogo importado", concepts.Count + (concepts.Count == 1 ? " concepto: " : " conceptos: ") + string.Join(", ", concepts.Select(c => c.Code.Trim())));
                tx.Commit();
            }
        }
        public List<PlannedDay> GetPlan(string workId)
        {
            using(var db=Open()) return ReadPlan(db,null,workId);
        }
        private static List<PlannedDay> ReadPlan(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            var items=new List<PlannedDay>();
            using(var cmd=Command(db,"SELECT p.concept_id,p.date,p.quantity FROM planned_days p JOIN concepts c ON c.id=p.concept_id WHERE c.work_id=@p0 ORDER BY p.date",tx,workId))
            using(var r=cmd.ExecuteReader()) while(r.Read()) items.Add(new PlannedDay{ConceptId=r.GetString(0),Date=DateTime.ParseExact(r.GetString(1),"yyyy-MM-dd",Inv),Quantity=decimal.Parse(r.GetString(2),Inv)});
            return items;
        }
        private static List<Concept> ReadCatalog(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            var items=new List<Concept>();
            using(var cmd=Command(db,"SELECT id,code,description,unit,quantity,price,planned_start_date,planned_end_date FROM concepts WHERE work_id=@p0",tx,workId))
            using(var r=cmd.ExecuteReader()) while(r.Read()) items.Add(new Concept{Id=r.GetString(0),WorkId=workId,Code=r.GetString(1),Description=r.GetString(2),Unit=r.GetString(3),Quantity=decimal.Parse(r.GetString(4),Inv),UnitPrice=decimal.Parse(r.GetString(5),Inv),PlannedStartDate=ParseDay(r.GetString(6)),PlannedEndDate=ParseDay(r.GetString(7))});
            return items;
        }
        public void SavePlan(string workId,string conceptId,IList<PlannedDay> days,ProgramEdit edit=null)
        {
            using(var db=Open()) using(var tx=db.BeginTransaction())
            {
                var c=ReadCatalog(db,tx,workId).SingleOrDefault(x=>x.Id==conceptId);
                if(c==null) throw new ArgumentException("Concepto no disponible en esta obra.");
                Scheduling.ValidateDays(c,days,false);
                var detail = DescribeDays(c, ReadPlan(db, tx, workId).Where(d => d.ConceptId == conceptId).ToDictionary(d => d.Date.Date, d => d.Quantity),
                    days.ToDictionary(d => d.Date.Date, d => d.Quantity), q => Qty(q) + " " + c.Unit);
                if (detail == "") return;
                RecordProgramChange(db, tx, workId, edit, "Cantidades por día", detail);
                Execute(db,"DELETE FROM planned_days WHERE concept_id=@p0",tx,conceptId);
                foreach(var d in days) Execute(db,"INSERT INTO planned_days(concept_id,date,quantity) VALUES(@p0,@p1,@p2)",tx,conceptId,d.Date.ToString("yyyy-MM-dd",Inv),Number(d.Quantity));
                tx.Commit();
            }
        }
        public List<PlannedAmount> GetAmounts(string workId)
        {
            using (var db = Open()) return ReadAmounts(db, null, workId);
        }

        private static List<PlannedAmount> ReadAmounts(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            var items = new List<PlannedAmount>();
            using (var cmd = Command(db, "SELECT a.concept_id,a.date,a.amount FROM planned_amounts a JOIN concepts c ON c.id=a.concept_id WHERE c.work_id=@p0 ORDER BY a.concept_id,a.date", tx, workId))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) items.Add(new PlannedAmount { ConceptId = r.GetString(0), Date = ParseDay(r.GetString(1)), Amount = decimal.Parse(r.GetString(2), Inv) });
            return items;
        }

        private static void InsertAmounts(SQLiteConnection db, SQLiteTransaction tx, IEnumerable<PlannedAmount> amounts)
        {
            foreach (var day in amounts)
                Execute(db, "INSERT INTO planned_amounts(concept_id,date,amount) VALUES(@p0,@p1,@p2)", tx, day.ConceptId, DayText(day.Date), Number(day.Amount));
        }

        public void SaveAmounts(string workId, string conceptId, IList<PlannedAmount> amounts, ProgramEdit edit = null)
        {
            using (var db = Open())
            using (var tx = db.BeginTransaction())
            {
                var concept = ReadCatalog(db, tx, workId).SingleOrDefault(c => c.Id == conceptId);
                if (concept == null) throw new ArgumentException("Concepto no disponible en esta obra.");
                Scheduling.ValidateAmounts(concept, amounts, false);
                var detail = DescribeDays(concept, ReadAmounts(db, tx, workId).Where(a => a.ConceptId == conceptId).ToDictionary(a => a.Date.Date, a => a.Amount),
                    amounts.ToDictionary(a => a.Date.Date, a => a.Amount), Pesos);
                if (detail == "") return;
                RecordProgramChange(db, tx, workId, edit, "Importes por fecha", amounts.Count == 0 ? concept.Code + ": vuelve al cálculo por cantidad" : detail);
                if (amounts.Count > 0) MarkFinancial(db, tx, workId);
                Execute(db, "DELETE FROM planned_amounts WHERE concept_id=@p0", tx, conceptId);
                InsertAmounts(db, tx, amounts);
                tx.Commit();
            }
        }

        public void FreezeProgram(string workId)
        {
            using(var db=Open()) using(var tx=db.BeginTransaction())
            {
                EnsureNotFrozen(db,tx,workId);
                var work=ReadWork(db,tx,workId);
                if(work==null) throw new ArgumentException("La obra no está disponible.");
                var concepts=ReadCatalog(db,tx,workId); var days=ReadPlan(db,tx,workId);
                var amounts = ReadAmounts(db, tx, workId).ToLookup(a => a.ConceptId);
                if(concepts.Count==0) throw new ArgumentException("Agrega conceptos al presupuesto antes de fijar el programa.");
                foreach(var c in concepts)
                {
                    Rules.ValidateConceptRange(work,c);
                    Scheduling.ValidateAmounts(c, amounts[c.Id].ToList(), true);
                    Scheduling.ValidateDays(c,days.Where(d=>d.ConceptId==c.Id).ToList(),true);
                }
                Execute(db,"INSERT INTO baselines(work_id,approved) VALUES(@p0,@p1)",tx,workId,DateTime.UtcNow.ToString("o",Inv));
                tx.Commit();
            }
        }
        public List<ProgressEntry> GetProgress(string workId)
        { using(var db=Open()) return ReadProgress(db,null,workId); }
        private static List<ProgressEntry> ReadProgress(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            var items=new List<ProgressEntry>();
            using(var cmd=Command(db,"SELECT p.id,p.concept_id,p.date,p.quantity,p.note FROM progress p JOIN concepts c ON c.id=p.concept_id WHERE c.work_id=@p0 ORDER BY p.date DESC",tx,workId))
            using(var r=cmd.ExecuteReader()) while(r.Read()) items.Add(new ProgressEntry{Id=r.GetString(0),ConceptId=r.GetString(1),Date=DateTime.ParseExact(r.GetString(2),"yyyy-MM-dd",Inv),Quantity=decimal.Parse(r.GetString(3),Inv),Note=r.GetString(4)});
            return items;
        }
        public void AddProgress(string workId,ProgressEntry entry)
        {
            using(var db=Open()) using(var tx=db.BeginTransaction())
            {
                if(Scalar(db,"SELECT work_id FROM baselines WHERE work_id=@p0",tx,workId)==null) throw new ArgumentException("Primero fija el programa de obra.");
                var c=ReadCatalog(db,tx,workId).SingleOrDefault(x=>x.Id==entry.ConceptId);
                if(c==null) throw new ArgumentException("El concepto no pertenece a esta obra.");
                if(ReadWork(db,tx,workId)==null) throw new ArgumentException("La obra no está disponible.");
                Scheduling.ValidateProgress(c,entry,ReadProgress(db,tx,workId).Where(p=>p.ConceptId==entry.ConceptId));
                Execute(db,"INSERT INTO progress(id,concept_id,date,quantity,note) VALUES(@p0,@p1,@p2,@p3,@p4)",tx,entry.Id,entry.ConceptId,entry.Date.ToString("yyyy-MM-dd",Inv),Number(entry.Quantity),(entry.Note??"").Trim());
                tx.Commit();
            }
        }
    }
}
