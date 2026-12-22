using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    [Flags]
    public enum WorkParts
    {
        None = 0,
        Concepts = 1,
        Plan = 2,
        Amounts = 4,
        Progress = 8,
        Expenses = 16,
        Incomes = 32,
        Changes = 64,
        All = 127
    }

    /// <summary>Datos de una obra leídos juntos: todas las listas corresponden al mismo instante.</summary>
    public sealed class WorkData
    {
        /// <summary>Null si la obra ya no existe; en ese caso las listas quedan vacías.</summary>
        public Work Work { get; internal set; }
        public bool Frozen { get; internal set; }
        public List<Concept> Concepts { get; internal set; } = new List<Concept>();
        public List<PlannedDay> Plan { get; internal set; } = new List<PlannedDay>();
        public List<PlannedAmount> Amounts { get; internal set; } = new List<PlannedAmount>();
        public List<ProgressEntry> Progress { get; internal set; } = new List<ProgressEntry>();
        public List<Expense> Expenses { get; internal set; } = new List<Expense>();
        public List<Income> Incomes { get; internal set; } = new List<Income>();
        public List<ProgramChange> Changes { get; internal set; } = new List<ProgramChange>();
    }

    // Lecturas y escrituras de filas compartidas por la edición local, la importación y la sincronización.
    public sealed partial class LocalStore
    {
        private const string WorkSql = "SELECT id,title,type,scope,vat,created,start_date,end_date FROM works";
        private const string ConceptSql = "SELECT id,code,description,unit,quantity,price,planned_start_date,planned_end_date FROM concepts WHERE work_id=@p0";
        private const string ProgressSql = "SELECT p.id,p.concept_id,p.date,p.quantity,p.note FROM progress p";
        private const string ChangeSql = "SELECT id,at,author,action,detail,reason FROM program_changes WHERE work_id=@p0";

        /// <summary>Lee en una sola conexión lo que necesita una pantalla, sin bloquear a quien esté guardando.</summary>
        public WorkData ReadWorkData(string workId, WorkParts parts = WorkParts.All)
        {
            using (var db = Open()) using (var tx = BeginRead(db))
                return ReadWorkData(db, tx, ReadWork(db, tx, workId), workId, parts);
        }

        public List<WorkData> ReadAllWorkData(WorkParts parts)
        {
            using (var db = Open()) using (var tx = BeginRead(db))
                return ReadWorks(db, tx).Select(w => ReadWorkData(db, tx, w, w.Id, parts)).ToList();
        }

        public HashSet<string> GetFrozenWorkIds()
        {
            using (var db = Open()) return new HashSet<string>(Query(db, null, r => r.GetString(0), "SELECT work_id FROM baselines"));
        }

        private static WorkData ReadWorkData(SQLiteConnection db, SQLiteTransaction tx, Work work, string workId, WorkParts parts)
        {
            var data = new WorkData { Work = work, Frozen = IsFrozen(db, tx, workId) };
            if ((parts & WorkParts.Concepts) != 0)
            {
                data.Concepts = ReadCatalog(db, tx, workId);
                if (work != null)
                {
                    work.ConceptCount = data.Concepts.Count;
                    work.Subtotal = data.Concepts.Sum(c => c.Amount);
                }
            }
            if ((parts & WorkParts.Plan) != 0) data.Plan = ReadPlan(db, tx, workId);
            if ((parts & WorkParts.Amounts) != 0) data.Amounts = ReadAmounts(db, tx, workId);
            if ((parts & WorkParts.Progress) != 0) data.Progress = ReadProgress(db, tx, workId);
            if ((parts & WorkParts.Expenses) != 0) data.Expenses = ReadMovements<Expense>(db, tx, workId);
            if ((parts & WorkParts.Incomes) != 0) data.Incomes = ReadMovements<Income>(db, tx, workId);
            if ((parts & WorkParts.Changes) != 0) data.Changes = ReadChanges(db, tx, workId);
            return data;
        }

        // Transacción diferida: ve un solo instante y no toma el bloqueo de escritura.
        private static SQLiteTransaction BeginRead(SQLiteConnection db) => db.BeginTransaction(IsolationLevel.ReadCommitted);

        private static List<T> Query<T>(SQLiteConnection db, SQLiteTransaction tx, Func<SQLiteDataReader, T> map, string sql, params object[] values)
        {
            var items = new List<T>();
            using (var cmd = Command(db, sql, tx, values))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) items.Add(map(r));
            return items;
        }

        private static Work MapWork(SQLiteDataReader r) => new Work
        {
            Id = r.GetString(0),
            Title = r.GetString(1),
            Type = r.GetString(2),
            Scope = r.GetString(3),
            Vat = r.IsDBNull(4) ? (decimal?)null : decimal.Parse(r.GetString(4), Inv),
            CreatedAt = DateTime.Parse(r.GetString(5), Inv, System.Globalization.DateTimeStyles.RoundtripKind),
            StartDate = ParseDay(r.GetString(6)),
            EndDate = ParseDay(r.GetString(7))
        };

        private static Work ReadWork(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Query(db, tx, MapWork, WorkSql + " WHERE id=@p0", workId).SingleOrDefault();

        private static List<Work> ReadWorks(SQLiteConnection db, SQLiteTransaction tx)
            => Query(db, tx, MapWork, WorkSql + " ORDER BY created DESC");

        private static Concept MapConcept(SQLiteDataReader r, string workId) => new Concept
        {
            Id = r.GetString(0),
            WorkId = workId,
            Code = r.GetString(1),
            Description = r.GetString(2),
            Unit = r.GetString(3),
            Quantity = decimal.Parse(r.GetString(4), Inv),
            UnitPrice = decimal.Parse(r.GetString(5), Inv),
            PlannedStartDate = ParseDay(r.GetString(6)),
            PlannedEndDate = ParseDay(r.GetString(7))
        };

        private static List<Concept> ReadCatalog(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Query(db, tx, r => MapConcept(r, workId), ConceptSql + " ORDER BY rowid", workId);

        private static Concept ReadConcept(SQLiteConnection db, SQLiteTransaction tx, string workId, string conceptId)
            => Query(db, tx, r => MapConcept(r, workId), ConceptSql + " AND id=@p1", workId, conceptId).SingleOrDefault();

        private static PlannedDay MapDay(SQLiteDataReader r) => new PlannedDay
        { ConceptId = r.GetString(0), Date = ParseDay(r.GetString(1)), Quantity = decimal.Parse(r.GetString(2), Inv) };

        private static List<PlannedDay> ReadPlan(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Query(db, tx, MapDay, "SELECT p.concept_id,p.date,p.quantity FROM planned_days p JOIN concepts c ON c.id=p.concept_id WHERE c.work_id=@p0 ORDER BY p.date", workId);

        private static List<PlannedDay> ReadConceptPlan(SQLiteConnection db, SQLiteTransaction tx, string conceptId)
            => Query(db, tx, MapDay, "SELECT concept_id,date,quantity FROM planned_days WHERE concept_id=@p0 ORDER BY date", conceptId);

        private static PlannedAmount MapAmount(SQLiteDataReader r) => new PlannedAmount
        { ConceptId = r.GetString(0), Date = ParseDay(r.GetString(1)), Amount = decimal.Parse(r.GetString(2), Inv) };

        private static List<PlannedAmount> ReadAmounts(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Query(db, tx, MapAmount, "SELECT a.concept_id,a.date,a.amount FROM planned_amounts a JOIN concepts c ON c.id=a.concept_id WHERE c.work_id=@p0 ORDER BY a.concept_id,a.date", workId);

        private static List<PlannedAmount> ReadConceptAmounts(SQLiteConnection db, SQLiteTransaction tx, string conceptId)
            => Query(db, tx, MapAmount, "SELECT concept_id,date,amount FROM planned_amounts WHERE concept_id=@p0 ORDER BY date", conceptId);

        private static ProgressEntry MapProgress(SQLiteDataReader r) => new ProgressEntry
        { Id = r.GetString(0), ConceptId = r.GetString(1), Date = ParseDay(r.GetString(2)), Quantity = decimal.Parse(r.GetString(3), Inv), Note = r.GetString(4) };

        private static List<ProgressEntry> ReadProgress(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Query(db, tx, MapProgress, ProgressSql + " JOIN concepts c ON c.id=p.concept_id WHERE c.work_id=@p0 ORDER BY p.date DESC", workId);

        private static List<ProgressEntry> ReadConceptProgress(SQLiteConnection db, SQLiteTransaction tx, string conceptId)
            => Query(db, tx, MapProgress, ProgressSql + " WHERE p.concept_id=@p0 ORDER BY p.date DESC", conceptId);

        private static List<T> ReadMovements<T>(SQLiteConnection db, SQLiteTransaction tx, string workId) where T : Movement, new()
            => Query(db, tx, r => new T
            {
                Id = r.GetString(0),
                WorkId = workId,
                Date = ParseDay(r.GetString(1)),
                Category = r.GetString(2),
                Description = r.GetString(3),
                Amount = decimal.Parse(r.GetString(4), Inv),
                Vat = decimal.Parse(r.GetString(5), Inv)
            }, "SELECT id,date,category,description,amount,vat FROM " + MovementTable(typeof(T)) + " WHERE work_id=@p0 ORDER BY date DESC,rowid DESC", workId);

        private static List<ProgramChange> ReadChanges(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Query(db, tx, r => new ProgramChange
            {
                Id = r.GetString(0),
                WorkId = workId,
                At = SyncDocument.UtcTimestamp(r.GetString(1)),
                Author = r.GetString(2),
                Action = r.GetString(3),
                Detail = r.GetString(4),
                Reason = r.GetString(5)
            }, ChangeSql + " ORDER BY at DESC,rowid DESC", workId);

        private static string MovementTable(Type type) => type == typeof(Income) ? "incomes" : "expenses";

        // Prepara la instrucción una sola vez; con miles de filas evita analizar el mismo SQL en cada una.
        private static void InsertAll<T>(SQLiteConnection db, SQLiteTransaction tx, string table, string columns, IEnumerable<T> rows, Func<T, object[]> values)
        {
            var count = columns.Split(',').Length;
            var sql = "INSERT INTO " + table + "(" + columns + ") VALUES(" + string.Join(",", Enumerable.Range(0, count).Select(i => "@p" + i)) + ")";
            using (var cmd = Command(db, sql, tx, new object[count]))
                foreach (var row in rows)
                {
                    var items = values(row);
                    for (int i = 0; i < count; i++) cmd.Parameters[i].Value = items[i] ?? DBNull.Value;
                    cmd.ExecuteNonQuery();
                }
        }

        private static void InsertConcepts(SQLiteConnection db, SQLiteTransaction tx, string workId, IEnumerable<Concept> concepts)
            => InsertAll(db, tx, "concepts", "id,work_id,code,description,unit,quantity,price,planned_start_date,planned_end_date", concepts, c => new object[]
            { c.Id, workId, c.Code, c.Description, c.Unit, Number(c.Quantity), Number(c.UnitPrice), DayText(c.PlannedStartDate), DayText(c.PlannedEndDate) });

        private static void InsertDays(SQLiteConnection db, SQLiteTransaction tx, IEnumerable<PlannedDay> days)
            => InsertAll(db, tx, "planned_days", "concept_id,date,quantity", days, d => new object[] { d.ConceptId, DayText(d.Date), Number(d.Quantity) });

        private static void InsertAmounts(SQLiteConnection db, SQLiteTransaction tx, IEnumerable<PlannedAmount> amounts)
            => InsertAll(db, tx, "planned_amounts", "concept_id,date,amount", amounts, a => new object[] { a.ConceptId, DayText(a.Date), Number(a.Amount) });

        private static void InsertProgress(SQLiteConnection db, SQLiteTransaction tx, IEnumerable<ProgressEntry> entries)
            => InsertAll(db, tx, "progress", "id,concept_id,date,quantity,note", entries, p => new object[] { p.Id, p.ConceptId, DayText(p.Date), Number(p.Quantity), p.Note });

        private static void InsertMovements<T>(SQLiteConnection db, SQLiteTransaction tx, string workId, IEnumerable<T> movements) where T : Movement
            => InsertAll(db, tx, MovementTable(typeof(T)), "id,work_id,date,category,description,amount,vat", movements, m => new object[]
            { m.Id, workId, DayText(m.Date), m.Category, m.Description, Number(m.Amount), Number(m.Vat) });

        // Crea la obra o actualiza sus datos. Sin «created» se conserva la fecha de alta que ya tenía.
        private static void WriteWork(SQLiteConnection db, SQLiteTransaction tx, Work w, string title, string scope, string created = null)
        {
            Execute(db, "INSERT OR IGNORE INTO works(id,title,type,scope,vat,created,start_date,end_date) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)", tx,
                w.Id, title, w.Type, scope, Number(w.Vat), created ?? UtcText(w.CreatedAt), DayText(w.StartDate), DayText(w.EndDate));
            Execute(db, "UPDATE works SET title=@p1,type=@p2,scope=@p3,vat=@p4,created=COALESCE(@p5,created),start_date=@p6,end_date=@p7 WHERE id=@p0", tx,
                w.Id, title, w.Type, scope, Number(w.Vat), created, DayText(w.StartDate), DayText(w.EndDate));
        }

        // Todo lo que cuelga de una obra, sin la obra misma.
        private static void DeleteWorkContent(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            foreach (var table in new[] { "planned_amounts", "progress", "planned_days" })
                Execute(db, "DELETE FROM " + table + " WHERE concept_id IN (SELECT id FROM concepts WHERE work_id=@p0)", tx, workId);
            foreach (var table in new[] { "incomes", "financial_works", "baselines", "program_changes", "expenses", "concepts" })
                Execute(db, "DELETE FROM " + table + " WHERE work_id=@p0", tx, workId);
        }

        private static void DeleteConceptContent(SQLiteConnection db, SQLiteTransaction tx, string conceptId)
        {
            foreach (var table in new[] { "planned_amounts", "planned_days", "progress" })
                Execute(db, "DELETE FROM " + table + " WHERE concept_id=@p0", tx, conceptId);
        }
    }
}
