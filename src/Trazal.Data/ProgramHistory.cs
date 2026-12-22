using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    public sealed partial class LocalStore
    {
        private const string ProgramHistorySchema = @"CREATE TABLE IF NOT EXISTS program_changes(id TEXT PRIMARY KEY,work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,at TEXT NOT NULL,author TEXT NOT NULL,action TEXT NOT NULL,detail TEXT NOT NULL,reason TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS ix_program_changes_work ON program_changes(work_id,at);";

        private static bool IsFrozen(SQLiteConnection db, SQLiteTransaction tx, string workId)
            => Scalar(db, "SELECT work_id FROM baselines WHERE work_id=@p0", tx, workId) != null;

        // Se escribe en la misma transacción que el cambio: no puede existir uno sin el otro.
        private static void RecordProgramChange(SQLiteConnection db, SQLiteTransaction tx, string workId, ProgramEdit edit, string action, string detail)
        {
            if (!IsFrozen(db, tx, workId)) return;
            if (edit == null)
                throw new ArgumentException("El programa está fijado. Confirma que deseas editarlo para guardar el cambio.");
            if (Convert.ToInt32(Scalar(db, "SELECT COUNT(*) FROM program_changes WHERE work_id=@p0", tx, workId)) >= ProgramChange.MaxPerWork)
                throw new ArgumentException("El historial de esta obra alcanzó el límite de " + ProgramChange.MaxPerWork + " cambios.");
            var change = new ProgramChange
            {
                WorkId = workId,
                Author = (edit.Author ?? "").Trim(),
                Action = action,
                Detail = detail.Length > ProgramChange.MaxDetail ? detail.Substring(0, ProgramChange.MaxDetail - 1) + "…" : detail,
                Reason = (edit.Reason ?? "").Trim()
            };
            change.Validate();
            Execute(db, "INSERT INTO program_changes(id,work_id,at,author,action,detail,reason) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)", tx,
                change.Id, workId, UtcText(change.At), change.Author, change.Action, change.Detail, change.Reason);
        }

        /// <summary>Cambios al programa fijado, del más reciente al más antiguo.</summary>
        public List<ProgramChange> GetProgramChanges(string workId)
        {
            var items = new List<ProgramChange>();
            using (var db = Open())
            using (var cmd = Command(db, "SELECT id,at,author,action,detail,reason FROM program_changes WHERE work_id=@p0 ORDER BY at DESC,rowid DESC", null, workId))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    items.Add(new ProgramChange
                    {
                        Id = r.GetString(0),
                        WorkId = workId,
                        At = SyncDocument.UtcTimestamp(r.GetString(1)),
                        Author = r.GetString(2),
                        Action = r.GetString(3),
                        Detail = r.GetString(4),
                        Reason = r.GetString(5)
                    });
            return items;
        }

        private static string ShortDay(DateTime value) => value.ToString("dd/MM/yyyy", Inv);
        private static string Qty(decimal value) => value.ToString("#,##0.####", Inv);
        private static string Pesos(decimal value) => "$" + value.ToString("#,##0.00##", Inv);

        private static string DescribeConcept(Concept c)
            => c.Code.Trim() + ": " + c.Description.Trim() + ", " + Qty(c.Quantity) + " " + c.Unit.Trim() + " a " + Pesos(c.UnitPrice)
                + ", " + ShortDay(c.PlannedStartDate) + " – " + ShortDay(c.PlannedEndDate);

        private static string DescribeConceptChange(Concept old, Concept next)
        {
            var parts = new List<string>();
            Action<string, string, string> compare = (label, before, after) => { if (before != after) parts.Add(label + " " + before + " → " + after); };
            compare("clave", old.Code, next.Code.Trim());
            compare("unidad", old.Unit, next.Unit.Trim());
            compare("cantidad", Qty(old.Quantity), Qty(next.Quantity));
            compare("precio", Pesos(old.UnitPrice), Pesos(next.UnitPrice));
            compare("inicio", ShortDay(old.PlannedStartDate), ShortDay(next.PlannedStartDate));
            compare("término", ShortDay(old.PlannedEndDate), ShortDay(next.PlannedEndDate));
            compare("descripción", old.Description, next.Description.Trim());
            return parts.Count == 0 ? "" : old.Code + ": " + string.Join("; ", parts);
        }

        private static string DescribeDays(Concept c, IDictionary<DateTime, decimal> before, IDictionary<DateTime, decimal> after, Func<decimal, string> format)
        {
            Func<IDictionary<DateTime, decimal>, DateTime, string> value = (items, day) => items.ContainsKey(day) ? format(items[day]) : format(0m);
            var changed = before.Keys.Union(after.Keys).OrderBy(d => d)
                .Where(d => !before.ContainsKey(d) || !after.ContainsKey(d) || before[d] != after[d]).ToList();
            if (changed.Count == 0) return "";
            if (changed.Count <= 3)
                return c.Code + ": " + string.Join("; ", changed.Select(d => ShortDay(d) + " " + value(before, d) + " → " + value(after, d)));
            Func<IDictionary<DateTime, decimal>, string> total = items => items.Count == 0 ? "sin asignar"
                : format(items.Values.Sum()) + " en " + items.Count + (items.Count == 1 ? " día (" : " días (") + ShortDay(items.Keys.Min()) + " – " + ShortDay(items.Keys.Max()) + ")";
            return c.Code + ": " + total(before) + " → " + total(after);
        }
    }
}
