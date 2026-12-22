using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Trazal.Core;

namespace Trazal.Data
{
    [DataContract] public sealed class SyncWork
    {
        [DataMember(Name="id",Order=0)] public string Id {get;set;}
        [DataMember(Name="title",Order=1)] public string Title {get;set;}
        [DataMember(Name="type",Order=2)] public string Type {get;set;}
        [DataMember(Name="scope",Order=3)] public string Scope {get;set;}
        [DataMember(Name="vat",Order=4)] public string Vat {get;set;}
        [DataMember(Name="createdAt",Order=5)] public string CreatedAt {get;set;}
        [DataMember(Name="startDate",Order=6)] public string StartDate {get;set;}
        [DataMember(Name="endDate",Order=7)] public string EndDate {get;set;}
    }
    [DataContract] public sealed class SyncConcept
    {
        [DataMember(Name="id",Order=0)] public string Id {get;set;}
        [DataMember(Name="code",Order=1)] public string Code {get;set;}
        [DataMember(Name="description",Order=2)] public string Description {get;set;}
        [DataMember(Name="unit",Order=3)] public string Unit {get;set;}
        [DataMember(Name="quantity",Order=4)] public string Quantity {get;set;}
        [DataMember(Name="unitPrice",Order=5)] public string UnitPrice {get;set;}
        [DataMember(Name="plannedStartDate",Order=6)] public string PlannedStartDate {get;set;}
        [DataMember(Name="plannedEndDate",Order=7)] public string PlannedEndDate {get;set;}
    }
    [DataContract] public sealed class SyncDay
    {
        [DataMember(Name="conceptId",Order=0)] public string ConceptId {get;set;}
        [DataMember(Name="date",Order=1)] public string Date {get;set;}
        [DataMember(Name="quantity",Order=2)] public string Quantity {get;set;}
    }
    [DataContract] public sealed class SyncAmount
    {
        [DataMember(Name="conceptId",Order=0)] public string ConceptId {get;set;}
        [DataMember(Name="date",Order=1)] public string Date {get;set;}
        [DataMember(Name="amount",Order=2)] public string Amount {get;set;}
    }
    [DataContract] public sealed class SyncProgress
    {
        [DataMember(Name="id",Order=0)] public string Id {get;set;}
        [DataMember(Name="conceptId",Order=1)] public string ConceptId {get;set;}
        [DataMember(Name="date",Order=2)] public string Date {get;set;}
        [DataMember(Name="quantity",Order=3)] public string Quantity {get;set;}
        [DataMember(Name="note",Order=4)] public string Note {get;set;}
    }
    [DataContract] public sealed class SyncExpense
    {
        [DataMember(Name="id",Order=0)] public string Id {get;set;}
        [DataMember(Name="date",Order=1)] public string Date {get;set;}
        [DataMember(Name="category",Order=2)] public string Category {get;set;}
        [DataMember(Name="description",Order=3)] public string Description {get;set;}
        [DataMember(Name="amount",Order=4)] public string Amount {get;set;}
        [DataMember(Name="vat",Order=5)] public string Vat {get;set;}
    }
    [DataContract] public sealed class SyncProgramChange
    {
        [DataMember(Name="id",Order=0)] public string Id {get;set;}
        [DataMember(Name="at",Order=1)] public string At {get;set;}
        [DataMember(Name="author",Order=2)] public string Author {get;set;}
        [DataMember(Name="action",Order=3)] public string Action {get;set;}
        [DataMember(Name="detail",Order=4)] public string Detail {get;set;}
        [DataMember(Name="reason",Order=5)] public string Reason {get;set;}
    }
    [DataContract] public sealed class SyncDocument
    {
        public const int MaxBytes=512*1024;
        [DataMember(Name="schemaVersion",Order=0)] public int SchemaVersion {get;set;}=2;
        [DataMember(Name="work",Order=1)] public SyncWork Work {get;set;}
        [DataMember(Name="frozen",Order=2)] public bool Frozen {get;set;}
        [DataMember(Name="concepts",Order=3)] public List<SyncConcept> Concepts {get;set;}=new List<SyncConcept>();
        [DataMember(Name="plan",Order=4)] public List<SyncDay> Plan {get;set;}=new List<SyncDay>();
        [DataMember(Name="progress",Order=5)] public List<SyncProgress> Progress {get;set;}=new List<SyncProgress>();
        [DataMember(Name="expenses",Order=6)] public List<SyncExpense> Expenses {get;set;}=new List<SyncExpense>();

        [DataMember(Name="incomes",Order=7,EmitDefaultValue=false)] public List<SyncExpense> Incomes {get;set;}
        [DataMember(Name="moneyPlan",Order=8,EmitDefaultValue=false)] public List<SyncAmount> MoneyPlan {get;set;}
        // v4: historial de cambios al programa fijado. Solo crece.
        [DataMember(Name="programChanges",Order=9,EmitDefaultValue=false)] public List<SyncProgramChange> ProgramChanges {get;set;}

        internal List<PlannedAmount> ToAmounts() => (MoneyPlan ?? new List<SyncAmount>()).Select(a =>
            new PlannedAmount { ConceptId=a.ConceptId, Date=Day(a.Date), Amount=Number(a.Amount) }).ToList();
        internal List<ProgramChange> ToProgramChanges() => (ProgramChanges ?? new List<SyncProgramChange>()).Select(c =>
            new ProgramChange { Id=c.Id, WorkId=Work.Id, At=UtcTimestamp(c.At), Author=c.Author, Action=c.Action, Detail=c.Detail ?? "", Reason=c.Reason ?? "" }).ToList();
        internal List<Income> ToIncomes() => (Incomes ?? new List<SyncExpense>()).Select(e =>
            new Income { Id=e.Id, WorkId=Work.Id, Date=Day(e.Date), Category=e.Category, Description=e.Description, Amount=Number(e.Amount), Vat=Number(e.Vat) }).ToList();

        internal static decimal Number(string value)
        {
            decimal n;
            if (value == null || !Regex.IsMatch(value, @"^(0|[1-9][0-9]*)(\.[0-9]+)?$") || !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n))
                throw new ArgumentException("Decimal inválido en la obra remota.");
            return n;
        }
        internal static DateTime Day(string value)
        {
            DateTime d;
            if (string.IsNullOrEmpty(value) || value.Length != 10 || !DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) || d.Year < 1900 || d.Year > 2100)
                throw new ArgumentException("Fecha inválida en la obra remota.");
            return d;
        }
        internal static DateTime UtcTimestamp(string value)
        {
            DateTime d;
            if (string.IsNullOrEmpty(value) || !Regex.IsMatch(value, @"^\d{4}-\d\d-\d\dT.*(?:Z|\+00:00)$") || !DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out d))
                throw new ArgumentException("Fecha y hora inválidas en la obra remota.");
            return d;
        }
        internal static string Numeric(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);

        private DateTime FallbackWorkDate()
        {
            var d = UtcTimestamp(Work.CreatedAt).Date;
            return d.Year < 1900 || d.Year > 2100 ? DateTime.Today : d;
        }

        internal Work ToWork()
        {
            var created = UtcTimestamp(Work.CreatedAt);
            DateTime start, end;
            if (SchemaVersion == 1)
            {
                var ds = ToPlan();
                var cs = ToConcepts();
                if (cs.Count > 0)
                {
                    start = cs.Min(c => c.PlannedStartDate);
                    end = cs.Max(c => c.PlannedEndDate);
                }
                else if (ds.Count > 0)
                {
                    start = ds.Min(p => p.Date);
                    end = ds.Max(p => p.Date);
                }
                else
                {
                    start = FallbackWorkDate();
                    end = start;
                }
            }
            else
            {
                start = Day(Work.StartDate);
                end = Day(Work.EndDate);
            }
            return new Work
            {
                Id = Work.Id,
                Title = Work.Title,
                Type = Work.Type,
                Scope = Work.Scope,
                Vat = Work.Vat == null ? (decimal?)null : Number(Work.Vat),
                CreatedAt = created,
                StartDate = start,
                EndDate = end
            };
        }

        internal List<Concept> ToConcepts()
        {
            var fallback = FallbackWorkDate();
            var planByConcept = SchemaVersion == 1 ? ToPlan().ToLookup(p => p.ConceptId) : null;
            return Concepts.Select(c =>
            {
                DateTime start, end;
                if (SchemaVersion == 1)
                {
                    var days = planByConcept[c.Id].ToList();
                    start = days.Count > 0 ? days.Min(d => d.Date) : fallback;
                    end = days.Count > 0 ? days.Max(d => d.Date) : fallback;
                }
                else
                {
                    start = Day(c.PlannedStartDate);
                    end = Day(c.PlannedEndDate);
                }
                return new Concept
                {
                    Id = c.Id,
                    WorkId = Work.Id,
                    Code = c.Code,
                    Description = c.Description,
                    Unit = c.Unit,
                    Quantity = Number(c.Quantity),
                    UnitPrice = Number(c.UnitPrice),
                    PlannedStartDate = start,
                    PlannedEndDate = end
                };
            }).ToList();
        }

        internal List<PlannedDay> ToPlan()=>Plan.Select(p=>new PlannedDay{ConceptId=p.ConceptId,Date=Day(p.Date),Quantity=Number(p.Quantity)}).ToList();
        internal List<ProgressEntry> ToProgress()=>Progress.Select(p=>new ProgressEntry{Id=p.Id,ConceptId=p.ConceptId,Date=Day(p.Date),Quantity=Number(p.Quantity),Note=p.Note}).ToList();
        internal List<Expense> ToExpenses()=>Expenses.Select(e=>new Expense{Id=e.Id,WorkId=Work.Id,Date=Day(e.Date),Category=e.Category,Description=e.Description,Amount=Number(e.Amount),Vat=Number(e.Vat)}).ToList();

        public void Validate() => Validate(false);

        public void Validate(bool allowLegacyV1)
        {
            if ((SchemaVersion != 4 && SchemaVersion != 3 && SchemaVersion != 2 && !(allowLegacyV1 && SchemaVersion == 1)) || Work == null || Concepts == null || Plan == null || Progress == null || Expenses == null)
                throw new ArgumentException("Documento remoto incompleto o versión incompatible.");
            if (SchemaVersion >= 3 ? Incomes == null || MoneyPlan == null :
                Incomes != null || MoneyPlan != null || Expenses.Any(e => !Expense.IsLegacy(e.Category)))
                throw new ArgumentException("Versión financiera incompatible.");
            if ((SchemaVersion == 4) != (ProgramChanges != null) || (ProgramChanges?.Count > 0 && !Frozen))
                throw new ArgumentException("Historial del programa incompatible.");
            if (ProgramChanges?.Count > ProgramChange.MaxPerWork)
                throw new ArgumentException("El historial del programa excede el límite de sincronización.");
            if (Incomes?.Count > 5000 || MoneyPlan?.Count > 10000 || Concepts.Count > 2000 || Plan.Count > 10000 || Progress.Count > 5000 || Expenses.Count > 5000)
                throw new ArgumentException("La obra excede los límites del piloto de sincronización.");

            var w = ToWork();
            w.Validate();
            ValidateId(w.Id);

            var cs = ToConcepts();
            var ds = ToPlan();
            var ps = ToProgress();
            var es = ToExpenses();

            var ids = new HashSet<string>();
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cs)
            {
                ValidateId(c.Id);
                c.Validate();
                Rules.ValidateConceptRange(w, c);
                if (!ids.Add(c.Id) || !codes.Add(c.Code.Trim()))
                    throw new ArgumentException("Concepto duplicado.");
            }
            var changes = ToProgramChanges();
            foreach (var change in changes) { ValidateId(change.Id); change.Validate(); }
            if (changes.Select(c => c.Id).Distinct().Count() != changes.Count)
                throw new ArgumentException("Cambios del programa duplicados.");
            var money = ToAmounts();
            var incomes = ToIncomes();
            if (incomes.Select(i => i.Id).Distinct().Count() != incomes.Count)
                throw new ArgumentException("Ingresos duplicados.");
            foreach (var income in incomes) { ValidateId(income.Id); income.Validate(); }
            if (money.Any(a => !ids.Contains(a.ConceptId)) || ds.Any(d => !ids.Contains(d.ConceptId)) || ps.Any(p => !ids.Contains(p.ConceptId)))
                throw new ArgumentException("Registro sin concepto.");
            if (Frozen && cs.Count == 0)
                throw new ArgumentException("El programa fijo está vacío.");
            if (!Frozen && ps.Count > 0)
                throw new ArgumentException("Avances sin programa fijo.");

            var moneyGroups = money.ToLookup(a => a.ConceptId);
            var planGroups = ds.ToLookup(d => d.ConceptId);
            var progressGroups = ps.ToLookup(p => p.ConceptId);
            foreach (var c in cs)
            {
                Scheduling.ValidateAmounts(c, moneyGroups[c.Id].ToList(), Frozen);
                Scheduling.ValidateDays(c, planGroups[c.Id].ToList(), Frozen);
                ProgressEntry previous = null;
                var maxProgressDate = DateTime.UtcNow.Date > DateTime.Today ? DateTime.UtcNow.Date : DateTime.Today;
                foreach (var p in progressGroups[c.Id].OrderBy(p => p.Date))
                {
                    ValidateId(p.Id);
                    Scheduling.ValidateProgress(c, p, new ProgressEntry[0], maxProgressDate);
                    if (previous != null && (p.Date == previous.Date || p.Quantity < previous.Quantity))
                        throw new ArgumentException("Avance remoto inválido.");
                    previous = p;
                }
            }
            if (ps.Select(p => p.Id).Distinct().Count() != ps.Count || es.Select(e => e.Id).Distinct().Count() != es.Count)
                throw new ArgumentException("Registros remotos duplicados.");
            foreach (var e in es)
            {
                ValidateId(e.Id);
                e.Validate();
            }
        }
        private static void ValidateId(string value) { if(value==null||value.Length!=32||!Regex.IsMatch(value,"^[0-9a-f]{32}$"))throw new ArgumentException("Identificador remoto inválido."); }
        public string ToJson()
        {
            Concepts=Concepts.OrderBy(c=>c.Id,StringComparer.Ordinal).ToList();Plan=Plan.OrderBy(p=>p.ConceptId,StringComparer.Ordinal).ThenBy(p=>p.Date,StringComparer.Ordinal).ToList();Progress=Progress.OrderBy(p=>p.Id,StringComparer.Ordinal).ToList();Expenses=Expenses.OrderBy(e=>e.Id,StringComparer.Ordinal).ToList();
            Incomes = Incomes?.OrderBy(i => i.Id, StringComparer.Ordinal).ToList();
            MoneyPlan = MoneyPlan?.OrderBy(a => a.ConceptId, StringComparer.Ordinal).ThenBy(a => a.Date, StringComparer.Ordinal).ToList();
            ProgramChanges = ProgramChanges?.OrderBy(c => c.At, StringComparer.Ordinal).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
            return SyncJson.Write(this);
        }
    }
    public static class SyncJson
    {
        public static string Write<T>(T value){using(var stream=new MemoryStream()){new DataContractJsonSerializer(typeof(T)).WriteObject(stream,value);return Encoding.UTF8.GetString(stream.ToArray());}}
        public static T Read<T>(string json){using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(json))){return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);}}
        public static string Hash(string json){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(json))).Replace("-","").ToLowerInvariant();}
    }
}
