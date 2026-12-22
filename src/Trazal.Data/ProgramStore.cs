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

        public void ImportConcepts(string workId, IList<Concept> concepts, ProgramEdit edit = null, IList<PlannedDay> days = null, IList<PlannedAmount> amounts = null)
        {
            if(concepts.Count==0) throw new ArgumentException("Selecciona al menos un concepto.");
            foreach(var c in concepts) { c.Validate(); if(c.WorkId!=workId) throw new ArgumentException("El concepto pertenece a otra obra."); }
            if(concepts.Select(c=>c.Code.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=concepts.Count)
                throw new ArgumentException("Hay claves repetidas en la selección.");
            var planned=(days??new PlannedDay[0]).ToLookup(d=>d.ConceptId); var money=(amounts??new PlannedAmount[0]).ToLookup(a=>a.ConceptId);
            foreach(var c in concepts) { Scheduling.ValidateDays(c,planned[c.Id].ToList(),false); Scheduling.ValidateAmounts(c,money[c.Id].ToList(),false); }
            using(var db=Open()) using(var tx=db.BeginTransaction())
            {
                var work=ReadWork(db,tx,workId);
                if(work==null) throw new ArgumentException("La obra no está disponible.");
                if(CountConcepts(db,tx,workId) + concepts.Count > 2000)
                    throw new ArgumentException("Esta importación superaría el límite de 2,000 conceptos por obra.");
                foreach(var c in concepts) Rules.ValidateConceptRange(work,c);
                using(var existing=Command(db,"SELECT id FROM concepts WHERE work_id=@p0 AND code=@p1",tx,workId,""))
                    foreach(var c in concepts)
                    {
                        existing.Parameters[1].Value=c.Code.Trim();
                        if(existing.ExecuteScalar()!=null)
                            throw new ArgumentException("La clave " + c.Code + " ya existe. No se importó ninguna fila.");
                    }
                InsertConcepts(db,tx,workId,concepts.Select(Trimmed));
                InsertDays(db,tx,concepts.SelectMany(c=>planned[c.Id]));
                InsertAmounts(db,tx,concepts.SelectMany(c=>money[c.Id]));
                if(money.Count>0) MarkFinancial(db,tx,workId);
                RecordProgramChange(db, tx, workId, edit, "Catálogo importado", concepts.Count + (concepts.Count == 1 ? " concepto: " : " conceptos: ") + string.Join(", ", concepts.Select(c => c.Code.Trim())));
                tx.Commit();
            }
        }
        public List<PlannedDay> GetPlan(string workId)
        {
            using(var db=Open()) return ReadPlan(db,null,workId);
        }
        public void SavePlan(string workId,string conceptId,IList<PlannedDay> days,ProgramEdit edit=null)
        {
            using(var db=Open()) using(var tx=db.BeginTransaction())
            {
                var c=ReadConcept(db,tx,workId,conceptId);
                if(c==null) throw new ArgumentException("Concepto no disponible en esta obra.");
                Scheduling.ValidateDays(c,days,false);
                var detail = DescribeDays(c, ReadConceptPlan(db, tx, conceptId).ToDictionary(d => d.Date.Date, d => d.Quantity),
                    days.ToDictionary(d => d.Date.Date, d => d.Quantity), q => Qty(q) + " " + c.Unit);
                if (detail == "") return;
                RecordProgramChange(db, tx, workId, edit, "Cantidades por día", detail);
                Execute(db,"DELETE FROM planned_days WHERE concept_id=@p0",tx,conceptId);
                InsertDays(db,tx,days);
                tx.Commit();
            }
        }
        public List<PlannedAmount> GetAmounts(string workId)
        {
            using (var db = Open()) return ReadAmounts(db, null, workId);
        }

        public void SaveAmounts(string workId, string conceptId, IList<PlannedAmount> amounts, ProgramEdit edit = null)
        {
            using (var db = Open())
            using (var tx = db.BeginTransaction())
            {
                var concept = ReadConcept(db, tx, workId, conceptId);
                if (concept == null) throw new ArgumentException("Concepto no disponible en esta obra.");
                Scheduling.ValidateAmounts(concept, amounts, false);
                var detail = DescribeDays(concept, ReadConceptAmounts(db, tx, conceptId).ToDictionary(a => a.Date.Date, a => a.Amount),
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
                var concepts=ReadCatalog(db,tx,workId); var days=ReadPlan(db,tx,workId).ToLookup(d=>d.ConceptId);
                var amounts = ReadAmounts(db, tx, workId).ToLookup(a => a.ConceptId);
                if(concepts.Count==0) throw new ArgumentException("Agrega conceptos al presupuesto antes de fijar el programa.");
                foreach(var c in concepts)
                {
                    Rules.ValidateConceptRange(work,c);
                    Scheduling.ValidateAmounts(c, amounts[c.Id].ToList(), true);
                    Scheduling.ValidateDays(c,days[c.Id].ToList(),true);
                }
                Execute(db,"INSERT INTO baselines(work_id,approved) VALUES(@p0,@p1)",tx,workId,DateTime.UtcNow.ToString("o",Inv));
                tx.Commit();
            }
        }
        public List<ProgressEntry> GetProgress(string workId)
        { using(var db=Open()) return ReadProgress(db,null,workId); }
        public void AddProgress(string workId,ProgressEntry entry)
        {
            using(var db=Open()) using(var tx=db.BeginTransaction())
            {
                if(!IsFrozen(db,tx,workId)) throw new ArgumentException("Primero fija el programa de obra.");
                var c=ReadConcept(db,tx,workId,entry.ConceptId);
                if(c==null) throw new ArgumentException("El concepto no pertenece a esta obra.");
                Scheduling.ValidateProgress(c,entry,ReadConceptProgress(db,tx,entry.ConceptId));
                entry.Note=(entry.Note??"").Trim();
                InsertProgress(db,tx,new[]{entry});
                tx.Commit();
            }
        }
    }
}
