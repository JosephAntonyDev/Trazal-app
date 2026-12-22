using System;
using System.Collections.Generic;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    // Guardado de lo importado desde Excel. Cada operación se guarda completa o no se guarda nada.
    public sealed partial class LocalStore
    {
        public void ImportWork(WorkImport import)
        {
            var work = import.Work;
            work.Validate();
            if (import.Concepts.Count > 2000) throw new ArgumentException("Una obra admite hasta 2,000 conceptos.");
            if (import.Progress.Count > 0 && !import.Freeze) throw new ArgumentException("El avance real necesita un programa fijado.");
            if (import.Freeze && import.Concepts.Count == 0) throw new ArgumentException("El programa necesita al menos un concepto.");
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var days = import.Plan.ToLookup(d => d.ConceptId);
            var amounts = import.Amounts.ToLookup(a => a.ConceptId);
            foreach (var c in import.Concepts)
            {
                c.Validate();
                if (c.WorkId != work.Id) throw new ArgumentException("El concepto pertenece a otra obra.");
                if (!codes.Add(c.Code.Trim())) throw new ArgumentException("La clave " + c.Code + " está repetida.");
                Rules.ValidateConceptRange(work, c);
                Scheduling.ValidateDays(c, days[c.Id].ToList(), import.Freeze);
                Scheduling.ValidateAmounts(c, amounts[c.Id].ToList(), import.Freeze);
            }
            var catalog = import.Concepts.ToDictionary(c => c.Id);
            ValidateCuts(catalog, import.Progress, new ProgressEntry[0]);
            ValidateMovements(work.Id, import.Movements);

            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                if (Scalar(db, "SELECT id FROM works WHERE id=@p0", tx, work.Id) != null) throw new ArgumentException("Esta obra ya se importó.");
                WriteWork(db, tx, work, work.Title.Trim(), (work.Scope ?? "").Trim());
                InsertConcepts(db, tx, work.Id, import.Concepts.Select(Trimmed));
                InsertDays(db, tx, import.Plan);
                InsertAmounts(db, tx, import.Amounts);
                if (import.Freeze)
                    Execute(db, "INSERT INTO baselines(work_id,approved) VALUES(@p0,@p1)", tx, work.Id, DateTime.UtcNow.ToString("o", Inv));
                InsertProgress(db, tx, import.Progress);
                InsertImported(db, tx, work.Id, import.Movements);
                if (import.Amounts.Count > 0) MarkFinancial(db, tx, work.Id);
                tx.Commit();
            }
        }

        public void ImportMovements(string workId, IList<Movement> movements)
        {
            if (movements.Count == 0) throw new ArgumentException("Selecciona al menos un movimiento.");
            ValidateMovements(workId, movements);
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                if (ReadWork(db, tx, workId) == null) throw new ArgumentException("La obra no está disponible.");
                InsertImported(db, tx, workId, movements);
                tx.Commit();
            }
        }

        /// <summary>Reemplaza fechas y reparto de conceptos ya registrados. Solo mientras el programa es borrador.</summary>
        public void ImportProgram(string workId, IList<Concept> concepts, IEnumerable<PlannedDay> days, IEnumerable<PlannedAmount> amounts)
        {
            if (concepts.Count == 0) throw new ArgumentException("Selecciona al menos un concepto.");
            var plan = days.ToLookup(d => d.ConceptId);
            var money = amounts.ToLookup(a => a.ConceptId);
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                EnsureNotFrozen(db, tx, workId);
                var work = ReadWork(db, tx, workId);
                if (work == null) throw new ArgumentException("La obra no está disponible.");
                foreach (var c in concepts)
                {
                    if (ReadConcept(db, tx, workId, c.Id) == null) throw new ArgumentException("Concepto no disponible en esta obra.");
                    Rules.ValidateConceptRange(work, c);
                    Scheduling.ValidateDays(c, plan[c.Id].ToList(), false);
                    Scheduling.ValidateAmounts(c, money[c.Id].ToList(), false);
                    Execute(db, "UPDATE concepts SET planned_start_date=@p2,planned_end_date=@p3 WHERE id=@p0 AND work_id=@p1", tx, c.Id, workId, DayText(c.PlannedStartDate), DayText(c.PlannedEndDate));
                    Execute(db, "DELETE FROM planned_days WHERE concept_id=@p0", tx, c.Id);
                    Execute(db, "DELETE FROM planned_amounts WHERE concept_id=@p0", tx, c.Id);
                    InsertDays(db, tx, plan[c.Id]);
                    InsertAmounts(db, tx, money[c.Id]);
                }
                if (money.Count > 0) MarkFinancial(db, tx, workId);
                tx.Commit();
            }
        }

        public void ImportProgress(string workId, IList<ProgressEntry> entries)
        {
            if (entries.Count == 0) throw new ArgumentException("Selecciona al menos un avance.");
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                if (!IsFrozen(db, tx, workId)) throw new ArgumentException("Primero fija el programa de obra.");
                ValidateCuts(ReadCatalog(db, tx, workId).ToDictionary(c => c.Id), entries, ReadProgress(db, tx, workId));
                InsertProgress(db, tx, entries);
                tx.Commit();
            }
        }

        private static void ValidateCuts(Dictionary<string, Concept> catalog, IEnumerable<ProgressEntry> entries, IEnumerable<ProgressEntry> saved)
        {
            var history = saved.ToLookup(p => p.ConceptId);
            foreach (var group in entries.GroupBy(p => p.ConceptId))
            {
                Concept concept;
                if (group.Key == null || !catalog.TryGetValue(group.Key, out concept)) throw new ArgumentException("El avance no pertenece a esta obra.");
                var previous = history[group.Key].ToList();
                foreach (var entry in group.OrderBy(p => p.Date))
                {
                    try { Scheduling.ValidateProgress(concept, entry, previous); }
                    catch (ArgumentException ex) { throw new ArgumentException(concept.Code + ", " + ShortDay(entry.Date) + ": " + ex.Message, ex); }
                    previous.Add(entry);
                }
            }
        }

        private static void ValidateMovements(string workId, IEnumerable<Movement> movements)
        {
            foreach (var m in movements)
            {
                if (m.WorkId != workId) throw new ArgumentException("El movimiento pertenece a otra obra.");
                m.Validate();
            }
        }

        private static void InsertImported(System.Data.SQLite.SQLiteConnection db, System.Data.SQLite.SQLiteTransaction tx, string workId, IList<Movement> movements)
        {
            var incomes = movements.OfType<Income>().ToList();
            var expenses = movements.OfType<Expense>().ToList();
            if (incomes.Count > 0 || expenses.Any(e => !Expense.IsLegacy(e.Category))) MarkFinancial(db, tx, workId);
            InsertMovements(db, tx, workId, incomes);
            InsertMovements(db, tx, workId, expenses);
        }
    }
}
