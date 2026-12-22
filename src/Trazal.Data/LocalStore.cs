using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    public sealed partial class LocalStore
    {
        public string FilePath { get; }
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public LocalStore(string path) : this(path, true) { }
        internal LocalStore(string path, bool migrationBackup)
        {
            FilePath = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            using (var db = Open())
            {
                var version = Convert.ToInt32(Scalar(db, "PRAGMA user_version"));
                if (version > 7) throw new InvalidOperationException("Estos datos requieren una versión más reciente de Trazal.");
                if (migrationBackup && version > 0 && version < 7) Backup(FilePath + ".v" + version + "-" + Guid.NewGuid().ToString("N") + ".trazal");
                using (var tx = db.BeginTransaction())
                {
                    Execute(db, @"CREATE TABLE IF NOT EXISTS works(id TEXT PRIMARY KEY,title TEXT NOT NULL,type TEXT NOT NULL,scope TEXT NOT NULL,vat TEXT,created TEXT NOT NULL,start_date TEXT NOT NULL DEFAULT '',end_date TEXT NOT NULL DEFAULT '');
CREATE TABLE IF NOT EXISTS concepts(id TEXT PRIMARY KEY,work_id TEXT NOT NULL REFERENCES works(id),code TEXT NOT NULL COLLATE NOCASE,description TEXT NOT NULL,unit TEXT NOT NULL,quantity TEXT NOT NULL,price TEXT NOT NULL,planned_start_date TEXT NOT NULL DEFAULT '',planned_end_date TEXT NOT NULL DEFAULT '',UNIQUE(work_id,code));
CREATE INDEX IF NOT EXISTS ix_concepts_work ON concepts(work_id);
CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY,value TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS financial_works(work_id TEXT PRIMARY KEY REFERENCES works(id) ON DELETE CASCADE);
CREATE TABLE IF NOT EXISTS planned_amounts(concept_id TEXT NOT NULL REFERENCES concepts(id) ON DELETE CASCADE,date TEXT NOT NULL,amount TEXT NOT NULL,PRIMARY KEY(concept_id,date));
CREATE TABLE IF NOT EXISTS incomes(id TEXT PRIMARY KEY,work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,date TEXT NOT NULL,category TEXT NOT NULL,description TEXT NOT NULL,amount TEXT NOT NULL,vat TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS ix_incomes_work_date ON incomes(work_id,date);
CREATE TABLE IF NOT EXISTS expenses(id TEXT PRIMARY KEY,work_id TEXT NOT NULL REFERENCES works(id),date TEXT NOT NULL,category TEXT NOT NULL,description TEXT NOT NULL,amount TEXT NOT NULL,vat TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS ix_expenses_work_date ON expenses(work_id,date);
CREATE TABLE IF NOT EXISTS planned_days(concept_id TEXT NOT NULL REFERENCES concepts(id),date TEXT NOT NULL,quantity TEXT NOT NULL,PRIMARY KEY(concept_id,date));
CREATE TABLE IF NOT EXISTS baselines(work_id TEXT PRIMARY KEY REFERENCES works(id),approved TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS progress(id TEXT PRIMARY KEY,concept_id TEXT NOT NULL REFERENCES concepts(id),date TEXT NOT NULL,quantity TEXT NOT NULL,note TEXT NOT NULL,UNIQUE(concept_id,date));", tx);
                    Execute(db, SyncSchema, tx);
                    Execute(db, ProgramHistorySchema, tx);
                    MigrateV5(db, tx, version);
                    Execute(db, "PRAGMA user_version=7;", tx);
                    tx.Commit();
                }
            }
        }
        private static void MigrateV5(SQLiteConnection db, SQLiteTransaction tx, int version)
        {
            EnsureColumn(db, tx, "works", "start_date", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(db, tx, "works", "end_date", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(db, tx, "concepts", "planned_start_date", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(db, tx, "concepts", "planned_end_date", "TEXT NOT NULL DEFAULT ''");
            if (version <= 0 || version >= 5) return;

            var planDates = new Dictionary<string, List<DateTime>>();
            using (var cmd = Command(db, "SELECT concept_id,date FROM planned_days", tx))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    var cid = r.GetString(0);
                    List<DateTime> list;
                    if (!planDates.TryGetValue(cid, out list)) { list = new List<DateTime>(); planDates[cid] = list; }
                    list.Add(ParseDay(r.GetString(1)));
                }

            var workRows = new List<Tuple<string, DateTime, string, string>>();
            using (var cmd = Command(db, "SELECT id,created,start_date,end_date FROM works", tx))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    DateTime created;
                    if (!DateTime.TryParse(r.GetString(1), Inv, DateTimeStyles.RoundtripKind, out created)) created = DateTime.Today;
                    var fallback = created.Date;
                    if (fallback.Year < 1900 || fallback.Year > 2100) fallback = DateTime.Today;
                    workRows.Add(Tuple.Create(r.GetString(0), fallback, r.GetString(2), r.GetString(3)));
                }

            foreach (var w in workRows)
            {
                var concepts = new List<Tuple<string, string, string>>();
                using (var cmd = Command(db, "SELECT id,planned_start_date,planned_end_date FROM concepts WHERE work_id=@p0", tx, w.Item1))
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) concepts.Add(Tuple.Create(r.GetString(0), r.GetString(1), r.GetString(2)));

                var cStarts = new List<DateTime>();
                var cEnds = new List<DateTime>();
                foreach (var c in concepts)
                {
                    DateTime ps, pe;
                    if (!string.IsNullOrEmpty(c.Item2) && !string.IsNullOrEmpty(c.Item3))
                    {
                        ps = ParseDay(c.Item2); pe = ParseDay(c.Item3);
                    }
                    else
                    {
                        List<DateTime> days;
                        if (planDates.TryGetValue(c.Item1, out days) && days.Count > 0)
                        {
                            ps = days.Min(); pe = days.Max();
                        }
                        else
                        {
                            ps = w.Item2; pe = w.Item2;
                        }
                        Execute(db, "UPDATE concepts SET planned_start_date=@p1,planned_end_date=@p2 WHERE id=@p0", tx, c.Item1, DayText(ps), DayText(pe));
                    }
                    cStarts.Add(ps); cEnds.Add(pe);
                }

                if (string.IsNullOrEmpty(w.Item3) || string.IsNullOrEmpty(w.Item4))
                {
                    var ws = cStarts.Count > 0 ? cStarts.Min() : w.Item2;
                    var we = cEnds.Count > 0 ? cEnds.Max() : w.Item2;
                    Execute(db, "UPDATE works SET start_date=@p1,end_date=@p2 WHERE id=@p0", tx, w.Item1, DayText(ws), DayText(we));
                }
            }
            // Clear any queued v1 outbox payloads so the next sync generates schemaVersion 2 documents.
            Execute(db, "DELETE FROM cloud_outbox", tx);
        }
        private static void EnsureColumn(SQLiteConnection db, SQLiteTransaction tx, string table, string column, string definition)
        {
            var exists = false;
            using (var cmd = Command(db, "PRAGMA table_info(" + table + ")", tx))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
            if (!exists) Execute(db, "ALTER TABLE " + table + " ADD COLUMN " + column + " " + definition, tx);
        }
        private static DateTime ParseDay(string value) => DateTime.ParseExact(value, "yyyy-MM-dd", Inv);
        private static string DayText(DateTime value) => value.ToString("yyyy-MM-dd", Inv);
        private static string UtcText(DateTime value)
            => (value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc)).ToString("o", Inv);
        private SQLiteConnection Open()
        {
            var db = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = FilePath, ForeignKeys = true, Pooling = false, DefaultTimeout = 5 }.ToString());
            db.Open();
            return db;
        }
        private static SQLiteCommand Command(SQLiteConnection db, string sql, SQLiteTransaction tx = null, params object[] values)
        {
            var cmd = new SQLiteCommand(sql, db, tx);
            for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("@p" + i, values[i] ?? DBNull.Value);
            return cmd;
        }
        private static string Number(decimal? value) => value.HasValue ? value.Value.ToString(Inv) : null;
        private static object Scalar(SQLiteConnection db, string sql, SQLiteTransaction tx = null, params object[] values)
        { using (var cmd = Command(db, sql, tx, values)) return cmd.ExecuteScalar(); }
        private static int Execute(SQLiteConnection db, string sql, SQLiteTransaction tx = null, params object[] values)
        { using (var cmd = Command(db, sql, tx, values)) return cmd.ExecuteNonQuery(); }
        private static Work ReadWork(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            using (var cmd = Command(db, "SELECT id,title,type,scope,vat,created,start_date,end_date FROM works WHERE id=@p0", tx, workId))
            using (var r = cmd.ExecuteReader())
                return r.Read() ? MapWork(r) : null;
        }
        private static Work MapWork(SQLiteDataReader r) => new Work
        {
            Id = r.GetString(0),
            Title = r.GetString(1),
            Type = r.GetString(2),
            Scope = r.GetString(3),
            Vat = r.IsDBNull(4) ? (decimal?)null : decimal.Parse(r.GetString(4), Inv),
            CreatedAt = DateTime.Parse(r.GetString(5), Inv, DateTimeStyles.RoundtripKind),
            StartDate = ParseDay(r.GetString(6)),
            EndDate = ParseDay(r.GetString(7))
        };
        public List<Work> GetWorks()
        {
            var items = new List<Work>();
            using (var db = Open())
            {
                using (var cmd = Command(db, "SELECT id,title,type,scope,vat,created,start_date,end_date FROM works ORDER BY created DESC"))
                using (var r = cmd.ExecuteReader()) while (r.Read()) items.Add(MapWork(r));
                // Aggregate from decimal text in C#, never SQLite floating point SUM for money.
                var map = items.ToDictionary(w => w.Id);
                using (var cmd = Command(db, "SELECT work_id,quantity,price FROM concepts"))
                using (var r = cmd.ExecuteReader()) while (r.Read())
                {
                    var w = map[r.GetString(0)];
                    w.ConceptCount++;
                    w.Subtotal += Budget.Round(decimal.Parse(r.GetString(1), Inv) * decimal.Parse(r.GetString(2), Inv));
                }
            }
            return items;
        }
        public void SaveWork(Work w, ProgramEdit edit = null)
        {
            w.Validate();
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                var before = ReadWork(db, tx, w.Id);
                var adjusted = new List<string>();
                Execute(db, "INSERT OR IGNORE INTO works(id,title,type,scope,vat,created,start_date,end_date) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)", tx, w.Id, w.Title.Trim(), w.Type, (w.Scope ?? "").Trim(), Number(w.Vat), UtcText(w.CreatedAt), DayText(w.StartDate), DayText(w.EndDate));
                Execute(db, "UPDATE works SET title=@p1,type=@p2,scope=@p3,vat=@p4,start_date=@p5,end_date=@p6 WHERE id=@p0", tx, w.Id, w.Title.Trim(), w.Type, (w.Scope ?? "").Trim(), Number(w.Vat), DayText(w.StartDate), DayText(w.EndDate));
                foreach (var c in ReadCatalog(db, tx, w.Id))
                {
                    var oldStart = c.PlannedStartDate.Date;
                    var oldEnd = c.PlannedEndDate.Date;
                    var newStart = oldStart < w.StartDate.Date ? w.StartDate.Date : oldStart;
                    if (newStart > w.EndDate.Date) newStart = w.EndDate.Date;
                    var newEnd = oldEnd > w.EndDate.Date ? w.EndDate.Date : oldEnd;
                    if (newEnd < newStart) newEnd = newStart;
                    if (newStart != oldStart || newEnd != oldEnd)
                    {
                        var previous = CloneConcept(c);
                        c.PlannedStartDate = newStart;
                        c.PlannedEndDate = newEnd;
                        Rules.ValidateConceptRange(w, c);
                        Execute(db, "UPDATE concepts SET planned_start_date=@p2,planned_end_date=@p3 WHERE id=@p0 AND work_id=@p1", tx, c.Id, w.Id, DayText(c.PlannedStartDate), DayText(c.PlannedEndDate));
                        ReconcileConceptSchedule(db, tx, c, previous);
                        adjusted.Add(c.Code);
                    }
                }
                if (before != null && (before.StartDate.Date != w.StartDate.Date || before.EndDate.Date != w.EndDate.Date))
                    RecordProgramChange(db, tx, w.Id, edit, "Fechas de la obra",
                        ShortDay(before.StartDate) + " – " + ShortDay(before.EndDate) + " → " + ShortDay(w.StartDate) + " – " + ShortDay(w.EndDate)
                        + (adjusted.Count == 0 ? "" : ". Conceptos reacomodados: " + string.Join(", ", adjusted)));
                tx.Commit();
            }
        }
        public bool CanDeleteWork(string workId)
        {
            using (var db = Open())
            {
                var exists = Scalar(db, "SELECT id FROM works WHERE id=@p0", null, workId) != null;
                return exists && !HasCloudRecord(db, null, workId);
            }
        }
        public void DeleteWork(string workId)
        {
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                if (Scalar(db, "SELECT id FROM works WHERE id=@p0", tx, workId) == null)
                    throw new InvalidOperationException("La obra ya no está disponible.");
                if (HasCloudRecord(db, tx, workId))
                    throw new InvalidOperationException("No se puede eliminar una obra sincronizada o pendiente de sincronización. La API actual no permite borrar su copia remota.");
                Execute(db, "DELETE FROM planned_amounts WHERE concept_id IN (SELECT id FROM concepts WHERE work_id=@p0);DELETE FROM incomes WHERE work_id=@p0;DELETE FROM financial_works WHERE work_id=@p0;DELETE FROM progress WHERE concept_id IN (SELECT id FROM concepts WHERE work_id=@p0);DELETE FROM planned_days WHERE concept_id IN (SELECT id FROM concepts WHERE work_id=@p0);DELETE FROM baselines WHERE work_id=@p0;DELETE FROM program_changes WHERE work_id=@p0;DELETE FROM expenses WHERE work_id=@p0;DELETE FROM concepts WHERE work_id=@p0;DELETE FROM works WHERE id=@p0;", tx, workId);
                tx.Commit();
            }
        }
        private static bool HasCloudRecord(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Convert.ToInt32(Scalar(db, "SELECT CASE WHEN EXISTS(SELECT 1 FROM cloud_state WHERE work_id=@p0) OR EXISTS(SELECT 1 FROM cloud_outbox WHERE work_id=@p0) THEN 1 ELSE 0 END", tx, workId)) != 0;
        public List<Concept> GetConcepts(string workId)
        {
            var list = new List<Concept>();
            using (var db = Open()) using (var cmd = Command(db, "SELECT id,code,description,unit,quantity,price,planned_start_date,planned_end_date FROM concepts WHERE work_id=@p0 ORDER BY rowid", null, workId))
            using (var r = cmd.ExecuteReader()) while (r.Read())
                list.Add(new Concept { Id = r.GetString(0), WorkId = workId, Code = r.GetString(1), Description = r.GetString(2), Unit = r.GetString(3), Quantity = decimal.Parse(r.GetString(4), Inv), UnitPrice = decimal.Parse(r.GetString(5), Inv), PlannedStartDate = ParseDay(r.GetString(6)), PlannedEndDate = ParseDay(r.GetString(7)) });
            return list;
        }
        public void ValidateConceptDraftCompatibility(Concept c)
            => ValidateConceptProgressCompatibility(c);

        public void ValidateConceptProgressCompatibility(Concept c)
        {
            using (var db = Open())
            using (var tx = db.BeginTransaction())
            {
                ValidateConceptProgressCompatibility(db, tx, c);
            }
        }

        private static void ValidateConceptProgressCompatibility(SQLiteConnection db, SQLiteTransaction tx, Concept c)
        {
            var maxProgress = ReadProgress(db, tx, c.WorkId)
                .Where(p => p.ConceptId == c.Id)
                .Select(p => (decimal?)p.Quantity)
                .Max();
            if (maxProgress.HasValue && c.Quantity < maxProgress.Value)
                throw new ArgumentException("La nueva cantidad (" + c.Quantity.ToString("0.####") + " " + c.Unit
                    + ") no puede ser menor al avance real ya registrado (" + maxProgress.Value.ToString("0.####") + " " + c.Unit + ").");
        }

        private static Concept CloneConcept(Concept c) => new Concept
        {
            Id = c.Id,
            WorkId = c.WorkId,
            Code = c.Code,
            Description = c.Description,
            Unit = c.Unit,
            Quantity = c.Quantity,
            UnitPrice = c.UnitPrice,
            PlannedStartDate = c.PlannedStartDate,
            PlannedEndDate = c.PlannedEndDate
        };

        private static void ReconcileConceptSchedule(SQLiteConnection db, SQLiteTransaction tx, Concept updated, Concept previous)
        {
            var existingDays = ReadPlan(db, tx, updated.WorkId).Where(d => d.ConceptId == updated.Id).ToList();
            if (existingDays.Count > 0)
            {
                var datesChangedOutOfRange = existingDays.Any(d => d.Date.Date < updated.PlannedStartDate.Date || d.Date.Date > updated.PlannedEndDate.Date);
                var quantityChanged = previous != null && updated.Quantity != previous.Quantity;
                var scheduledQty = existingDays.Sum(d => d.Quantity);
                if (datesChangedOutOfRange || quantityChanged || scheduledQty > updated.Quantity)
                {
                    var oldQty = previous?.Quantity ?? updated.Quantity;
                    var targetQty = scheduledQty == oldQty ? updated.Quantity : Math.Min(scheduledQty, updated.Quantity);
                    Execute(db, "DELETE FROM planned_days WHERE concept_id=@p0", tx, updated.Id);
                    if (targetQty > 0)
                    {
                        var proxy = CloneConcept(updated);
                        proxy.Quantity = targetQty;
                        var redistributed = Scheduling.Distribute(proxy, updated.PlannedStartDate, updated.PlannedEndDate);
                        foreach (var d in redistributed)
                            Execute(db, "INSERT INTO planned_days(concept_id,date,quantity) VALUES(@p0,@p1,@p2)", tx, updated.Id, d.Date.ToString("yyyy-MM-dd", Inv), Number(d.Quantity));
                    }
                }
            }

            var existingAmounts = ReadAmounts(db, tx, updated.WorkId).Where(a => a.ConceptId == updated.Id).ToList();
            if (existingAmounts.Count > 0)
            {
                if (updated.Amount <= 0)
                {
                    Execute(db, "DELETE FROM planned_amounts WHERE concept_id=@p0", tx, updated.Id);
                    return;
                }
                var datesChangedOutOfRange = existingAmounts.Any(a => a.Date.Date < updated.PlannedStartDate.Date || a.Date.Date > updated.PlannedEndDate.Date);
                var amountChanged = previous != null && updated.Amount != previous.Amount;
                var scheduledAmt = existingAmounts.Sum(a => a.Amount);
                if (datesChangedOutOfRange || amountChanged || scheduledAmt > updated.Amount)
                {
                    var oldAmt = previous?.Amount ?? updated.Amount;
                    var targetAmt = scheduledAmt == oldAmt ? updated.Amount : Math.Min(scheduledAmt, updated.Amount);
                    Execute(db, "DELETE FROM planned_amounts WHERE concept_id=@p0", tx, updated.Id);
                    if (targetAmt > 0)
                    {
                        var proxy = CloneConcept(updated);
                        proxy.Quantity = 1m;
                        proxy.UnitPrice = targetAmt;
                        var redistributed = Scheduling.DistributeMoney(proxy, updated.PlannedStartDate, updated.PlannedEndDate);
                        InsertAmounts(db, tx, redistributed);
                    }
                }
            }
        }

        public void SaveConcept(Concept c, ProgramEdit edit = null)
        {
            c.Validate();
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                var work = ReadWork(db, tx, c.WorkId);
                if (work == null) throw new ArgumentException("La obra no está disponible.");
                Rules.ValidateConceptRange(work, c);
                var owner = Scalar(db, "SELECT work_id FROM concepts WHERE id=@p0", tx, c.Id);
                if (owner != null && Convert.ToString(owner) != c.WorkId) throw new InvalidOperationException("No se puede mover un concepto a otra obra.");
                if (owner == null && Convert.ToInt32(Scalar(db, "SELECT COUNT(*) FROM concepts WHERE work_id=@p0", tx, c.WorkId)) >= 2000)
                    throw new ArgumentException("No se pueden registrar más de 2,000 conceptos en esta obra.");
                var oldConcept = owner == null ? null : ReadCatalog(db, tx, c.WorkId).SingleOrDefault(x => x.Id == c.Id);
                ValidateConceptProgressCompatibility(db, tx, c);
                try
                {
                    var rows = Execute(db, "UPDATE concepts SET code=@p2,description=@p3,unit=@p4,quantity=@p5,price=@p6,planned_start_date=@p7,planned_end_date=@p8 WHERE id=@p0 AND work_id=@p1", tx, c.Id, c.WorkId, c.Code.Trim(), c.Description.Trim(), c.Unit.Trim(), Number(c.Quantity), Number(c.UnitPrice), DayText(c.PlannedStartDate), DayText(c.PlannedEndDate));
                    if (rows == 0) Execute(db, "INSERT INTO concepts(id,work_id,code,description,unit,quantity,price,planned_start_date,planned_end_date) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)", tx, c.Id, c.WorkId, c.Code.Trim(), c.Description.Trim(), c.Unit.Trim(), Number(c.Quantity), Number(c.UnitPrice), DayText(c.PlannedStartDate), DayText(c.PlannedEndDate));
                    if (oldConcept == null)
                        RecordProgramChange(db, tx, c.WorkId, edit, "Concepto agregado", DescribeConcept(c));
                    else
                    {
                        ReconcileConceptSchedule(db, tx, c, oldConcept);
                        var detail = DescribeConceptChange(oldConcept, c);
                        if (detail != "") RecordProgramChange(db, tx, c.WorkId, edit, "Concepto editado", detail);
                    }
                    tx.Commit();
                }
                catch (SQLiteException e) when (e.ResultCode == SQLiteErrorCode.Constraint)
                { throw new ArgumentException("La clave ya existe o la obra no está disponible. Revisa el concepto.", e); }
            }
        }

        public void DeleteConcept(string workId, string conceptId, ProgramEdit edit = null)
        {
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                var owner = Scalar(db, "SELECT work_id FROM concepts WHERE id=@p0", tx, conceptId);
                if (owner == null || Convert.ToString(owner) != workId)
                    throw new ArgumentException("El concepto no está disponible en esta obra.");
                var catalog = ReadCatalog(db, tx, workId);
                if (catalog.Count == 1 && IsFrozen(db, tx, workId))
                    throw new ArgumentException("Un programa fijado necesita al menos un concepto. Agrega otro antes de eliminar este.");
                var cuts = ReadProgress(db, tx, workId).Count(p => p.ConceptId == conceptId);
                RecordProgramChange(db, tx, workId, edit, "Concepto eliminado", DescribeConcept(catalog.Single(c => c.Id == conceptId))
                    + (cuts == 0 ? "" : ". Se eliminaron también " + cuts + (cuts == 1 ? " avance real registrado" : " avances reales registrados")));
                Execute(db, "DELETE FROM planned_amounts WHERE concept_id=@p0;DELETE FROM planned_days WHERE concept_id=@p0;DELETE FROM progress WHERE concept_id=@p0;DELETE FROM concepts WHERE id=@p0 AND work_id=@p1;", tx, conceptId, workId);
                tx.Commit();
            }
        }
        public List<Expense> GetExpenses(string workId) => ReadMovements<Expense>(workId);
        public List<Income> GetIncomes(string workId) => ReadMovements<Income>(workId);

        private List<T> ReadMovements<T>(string workId) where T : Movement, new()
        {
            var table = typeof(T) == typeof(Income) ? "incomes" : "expenses";
            var list = new List<T>();
            using (var db = Open()) using (var cmd = Command(db, "SELECT id,date,category,description,amount,vat FROM " + table + " WHERE work_id=@p0 ORDER BY date DESC,rowid DESC", null, workId))
            using (var r = cmd.ExecuteReader()) while (r.Read())
                list.Add(new T { Id=r.GetString(0), WorkId=workId, Date=DateTime.ParseExact(r.GetString(1), "yyyy-MM-dd", Inv), Category=r.GetString(2), Description=r.GetString(3), Amount=decimal.Parse(r.GetString(4),Inv), Vat=decimal.Parse(r.GetString(5),Inv) });
            return list;
        }
        public void SaveExpense(Expense e) => SaveMovement(e);
        public void SaveIncome(Income income) => SaveMovement(income);

        private static void MarkFinancial(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Execute(db, "INSERT OR IGNORE INTO financial_works(work_id) VALUES(@p0)", tx, workId);

        private void SaveMovement(Movement e)
        {
            var table = e is Income ? "incomes" : "expenses";
            e.Validate();
            using (var db=Open()) using (var tx=db.BeginTransaction())
            {
                var owner=Scalar(db,"SELECT work_id FROM " + table + " WHERE id=@p0",tx,e.Id);
                if(owner!=null && Convert.ToString(owner)!=e.WorkId) throw new InvalidOperationException("El movimiento pertenece a otra obra.");
                if (e is Income || !Expense.IsLegacy(e.Category)) MarkFinancial(db, tx, e.WorkId);
                var rows=Execute(db,"UPDATE " + table + " SET date=@p2,category=@p3,description=@p4,amount=@p5,vat=@p6 WHERE id=@p0 AND work_id=@p1",tx,e.Id,e.WorkId,e.Date.ToString("yyyy-MM-dd",Inv),e.Category,e.Description.Trim(),Number(e.Amount),Number(e.Vat));
                if(rows==0) Execute(db,"INSERT INTO " + table + "(id,work_id,date,category,description,amount,vat) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",tx,e.Id,e.WorkId,e.Date.ToString("yyyy-MM-dd",Inv),e.Category,e.Description.Trim(),Number(e.Amount),Number(e.Vat));
                tx.Commit();
            }
        }
        public string GetSetting(string key, string fallback = "")
        {
            using (var db = Open()) return Convert.ToString(Scalar(db, "SELECT value FROM settings WHERE key=@p0", null, key)) is string value && value.Length > 0 ? value : fallback;
        }
        public void SaveSetting(string key, string value)
        {
            using (var db = Open()) Execute(db, "INSERT OR REPLACE INTO settings(key,value) VALUES(@p0,@p1)", null, key, value ?? "");
        }
        public Profile GetProfile() => new Profile { FirstName = GetSetting("firstName"), LastName = GetSetting("lastName"), Email = GetSetting("email"), Phone = GetSetting("phone"), Company = GetSetting("company") };
        public void SaveProfile(Profile p)
        {
            p.Validate();
            using (var db = Open()) using (var tx = db.BeginTransaction())
            {
                var data = new Dictionary<string,string> { {"firstName",p.FirstName.Trim()}, {"lastName",p.LastName.Trim()}, {"email",p.Email.Trim()}, {"phone",p.Phone.Trim()}, {"company",p.Company.Trim()} };
                foreach (var item in data) Execute(db, "INSERT OR REPLACE INTO settings(key,value) VALUES(@p0,@p1)", tx, item.Key, item.Value);
                tx.Commit();
            }
        }
        public void Backup(string destination)
        {
            if (string.Equals(Path.GetFullPath(destination), FilePath, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Elige otra ubicación para el respaldo.");
            var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination)), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var source = Open())
                using (var copy = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString()))
                {
                    copy.Open();
                    source.BackupDatabase(copy, "main", "main", -1, null, 0);
                    if (Convert.ToString(Scalar(copy, "PRAGMA integrity_check")) != "ok") throw new IOException("No se pudo verificar el respaldo.");
                }
                if (File.Exists(destination)) File.Replace(temp, destination, null); else File.Move(temp, destination);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
