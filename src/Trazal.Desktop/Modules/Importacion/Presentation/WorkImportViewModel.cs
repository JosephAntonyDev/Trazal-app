using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    public enum ImportTarget { NewWork, Program, Progress, Cash }

    /// <summary>Hoja encontrada en los archivos elegidos y para qué se usará.</summary>
    public sealed class ImportSource : Observable
    {
        private static readonly Dictionary<ExcelUse, string> Names = new Dictionary<ExcelUse, string>
        {
            { ExcelUse.Program, "Programa de obra" }, { ExcelUse.Progress, "Avance real" }, { ExcelUse.Concepts, "Solo conceptos" },
            { ExcelUse.Cash, "Cobros y gastos" }, { ExcelUse.Curve, "Comparar Curva S" }, { ExcelUse.Ignore, "No usar" }
        };
        private readonly Action<ExcelPart, ExcelUse> assign;
        private readonly ExcelUse[] uses;
        public ExcelPart Part { get; }
        public string File => Part.File;
        public string Sheet => Part.Sheet == null ? "" : "Hoja «" + Part.Sheet.Name + "»";
        public string Found => Part.Found;
        public string[] Choices { get; }
        public bool CanChoose => Choices.Length > 1;
        public string Use
        {
            get => Names[Part.Use];
            set { var next = uses.FirstOrDefault(u => Names[u] == value); if (value != null && next != Part.Use) assign(Part, next); }
        }
        public void Refresh() => Notify(nameof(Use));
        public ImportSource(ExcelPart part, ExcelUse[] uses, Action<ExcelPart, ExcelUse> assign)
        {
            Part = part; this.uses = uses; this.assign = assign;
            Choices = uses.Select(u => Names[u]).ToArray();
        }
    }

    /// <summary>
    /// Arma una obra completa desde varios Excel o agrega datos a una existente. Nada se guarda hasta confirmar.
    /// </summary>
    public sealed class WorkImportViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private readonly Work work;
        private readonly List<string> paths = new List<string>();
        private readonly Dictionary<string, ExcelUse> chosen = new Dictionary<string, ExcelUse>();
        private readonly List<string> workNotes = new List<string>(), cashNotes = new List<string>(), progressNotes = new List<string>();
        private ExcelWork excel;
        private WorkData saved = new WorkData();
        private bool busy, loading;
        private string error = "", blocking = "";
        private int year;

        public ImportTarget Target { get; }
        public Work CurrentWork => work;
        public DateTime? CurrentCut => null;
        public bool IsNewWork => Target == ImportTarget.NewWork;
        public string Subtitle => work?.Title ?? "TUS ARCHIVOS, YA ORDENADOS";
        public string Title => IsNewWork ? "Crear obra desde Excel" : Target == ImportTarget.Program ? "Importar programa"
            : Target == ImportTarget.Progress ? "Importar avance real" : "Importar cobros y gastos";
        public string Help => IsNewWork
            ? "Elige uno o varios Excel de la misma obra: catálogo o programa, avance real, flujo de efectivo y Curva S. Trazal reconoce qué trae cada hoja y te muestra todo antes de crear la obra. Puedes quitar lo que no quieras. Tus archivos no se modifican y nada se guarda hasta que pulses «Crear obra»."
            : "Trazal busca la información en todas las hojas y te la muestra antes de guardar. Lo que ya está registrado se marca y no se duplica. Tu archivo no se modifica.";
        public string FilesHint => IsNewWork ? "Puedes elegir varios a la vez o arrastrarlos aquí: catálogo o programa, avance real, flujo de efectivo y Curva S."
            : Target == ImportTarget.Program ? "Elige el Excel del programa, con las fechas y los importes por día, semana o mes."
            : Target == ImportTarget.Progress ? "Elige el Excel con lo ejecutado por fecha en cada concepto."
            : "Elige el flujo de efectivo por día o una lista con fecha, descripción e importe.";

        public BulkCollection<ImportSource> Sources { get; } = new BulkCollection<ImportSource>();
        public Editor Form { get; }
        public ImportGroup Concepts { get; }
        public ImportGroup Program { get; }
        public ImportGroup Freeze { get; }
        public ImportGroup Progress { get; }
        public ImportGroup Expenses { get; }
        public ImportGroup Incomes { get; }
        /// <summary>Lo que se ofrece según el destino, en el orden en que se muestra.</summary>
        public List<ImportGroup> Groups { get; }
        public List<ImportGroup> Tables => Groups.Where(g => g.HasRows).ToList();
        private ImportGroup open;
        public ImportGroup OpenGroup { get => open; private set { if (Set(ref open, value)) foreach (var name in new[] { nameof(ShowsConcepts), nameof(ShowsProgress), nameof(ShowsMovements), nameof(HasTable) }) Notify(name); } }
        public bool HasTable => OpenGroup != null;
        public bool ShowsConcepts => OpenGroup != null && (OpenGroup == Concepts || OpenGroup == Program);
        public bool ShowsProgress => OpenGroup != null && OpenGroup == Progress;
        public bool ShowsMovements => OpenGroup != null && (OpenGroup == Expenses || OpenGroup == Incomes);

        public bool Ready => !busy;
        public bool HasFiles => excel != null;
        public bool HasData => Tables.Count > 0;
        public bool ShowsForm => IsNewWork && HasData;
        public string ChooseLabel => HasFiles && IsNewWork ? "Agregar otro archivo" : IsNewWork ? "Elegir archivos" : HasFiles ? "Elegir otro archivo" : "Elegir Excel";
        public string ClearLabel => paths.Count > 1 ? "Quitar todos" : "Quitar";
        public string Error { get => error; private set { if (Set(ref error, value ?? "")) Notify(nameof(HasError)); } }
        public bool HasError => Error != "";
        public string Blocking { get => blocking; private set { if (Set(ref blocking, value)) Notify(nameof(HasBlocking)); } }
        public bool HasBlocking => Blocking != "";
        public List<string> Notices { get; private set; } = new List<string>();
        public bool HasNotices => Notices.Count > 0;
        public List<string> Comparison { get; private set; } = new List<string>();
        public bool HasComparison => Comparison.Count > 0;
        public string Summary { get; private set; } = "";
        public string SaveLabel { get; private set; } = "Crear obra";
        public int[] Years { get; private set; } = new int[0];
        public bool HasYears => Years.Length > 1;
        /// <summary>Año de los movimientos cuando el Excel solo escribe el mes y el día.</summary>
        public int Year
        {
            get => year;
            set { if (value == 0 || !Set(ref year, value)) return; if (!loading) Run(() => { ReadCash(value); Refresh(); }); }
        }

        public ICommand Choose { get; }
        public ICommand Clear { get; }
        public ICommand Save { get; }
        public ICommand Back { get; }

        public WorkImportViewModel(ShellViewModel shell, LocalStore store, ImportTarget target, Work work)
        {
            if (target != ImportTarget.NewWork && work == null) throw new ArgumentException("Selecciona una obra antes de importar.");
            this.shell = shell; this.store = store; this.work = work; Target = target;
            Func<string, ImportGroup> group = title => new ImportGroup(title, Show, Refresh);
            Concepts = group("Conceptos"); Program = group("Programa"); Freeze = group("Fijar el programa");
            Progress = group("Avance real"); Expenses = group("Gastos"); Incomes = group("Cobros");
            Groups = target == ImportTarget.NewWork ? new List<ImportGroup> { Concepts, Program, Freeze, Progress, Expenses, Incomes }
                : target == ImportTarget.Program ? new List<ImportGroup> { Program }
                : target == ImportTarget.Progress ? new List<ImportGroup> { Progress } : new List<ImportGroup> { Expenses, Incomes };
            Form = new Editor();
            ShellViewModel.AddWorkFields(Form, null);
            Form.Configure(() => ShellViewModel.ReadWork(Form, null), () => { }, () => { }, false);
            foreach (var field in Form.Fields)
                field.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) Refresh(); };
            Choose = new ActionCommand(async _ => await ChooseFiles(), _ => Ready);
            Clear = new ActionCommand(_ => Reset(), _ => Ready && HasFiles);
            Save = new ActionCommand(async _ => await SaveAll(), _ => Ready && HasData && Blocking == "");
            Back = new ActionCommand(_ => Leave(), _ => Ready);
            Refresh();
        }

        private void Leave()
        {
            if (IsNewWork) shell.OpenHome();
            else if (Target == ImportTarget.Program) shell.OpenProgram(work);
            else if (Target == ImportTarget.Progress) shell.OpenAvanceReal(work);
            else shell.OpenFlujo(work);
        }

        private void Show(ImportGroup group)
        {
            foreach (var item in Groups) item.IsOpen = item == group;
            OpenGroup = group;
        }

        private void Run(Action action)
        {
            try { action(); Error = ""; }
            catch (Exception ex) { Error = ex.Message; }
        }

        // ---- Archivos ----
        private async Task ChooseFiles()
        {
            var picker = new OpenFileDialog { Title = IsNewWork ? "Seleccionar los Excel de la obra" : Title, Filter = "Libro de Excel (*.xlsx;*.xls)|*.xlsx;*.xls", CheckFileExists = true, Multiselect = IsNewWork };
            if (picker.ShowDialog() == true) await LoadFiles(picker.FileNames);
        }

        /// <summary>Lee los archivos y muestra lo encontrado. En una obra nueva se suman a los ya elegidos.</summary>
        public async Task LoadFiles(IEnumerable<string> files)
        {
            if (busy) return;
            var next = (IsNewWork ? paths : new List<string>()).Concat(files).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var invalid = next.FirstOrDefault(f => !new[] { ".xlsx", ".xls" }.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase));
            if (invalid != null) { Error = "«" + Path.GetFileName(invalid) + "» no es un archivo de Excel (.xlsx o .xls)."; return; }
            if (next.Count == 0) return;
            if (next.Count > 12) { Error = "Elige hasta 12 archivos por obra."; return; }
            SetBusy(true);
            Error = "";
            try
            {
                var read = await Task.Run(() => ExcelWork.Read(next));
                paths.Clear(); paths.AddRange(next);
                Load(read);
            }
            catch (Exception ex) { Error = ex.Message; }
            finally { SetBusy(false); }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            Notify(nameof(Ready));
            CommandManager.InvalidateRequerySuggested();
        }

        private void Reset()
        {
            paths.Clear(); chosen.Clear();
            excel = null;
            Sources.Replace(new ImportSource[0]);
            foreach (var list in new[] { workNotes, cashNotes, progressNotes }) list.Clear();
            foreach (var group in Groups) group.Load(new ImportPick[0]);
            Years = new int[0]; Notify(nameof(Years)); Notify(nameof(HasYears));
            Show(null);
            Error = "";
            Refresh();
        }

        /// <summary>También la usan las pruebas, con libros creados en memoria.</summary>
        public void Load(ExcelWork read)
        {
            excel = read;
            if (!IsNewWork) saved = store.ReadWorkData(work.Id, WorkParts.All & ~WorkParts.Changes);
            var parts = excel.Parts.Where(IsRelevant).ToList();
            foreach (var part in excel.Parts)
            {
                ExcelUse use;
                if (chosen.TryGetValue(part.Name, out use) && part.Uses.Contains(use)) excel.Assign(part, use);
            }
            var wanted = Target == ImportTarget.Program ? ExcelUse.Program : ExcelUse.Progress;
            if ((Target == ImportTarget.Program || Target == ImportTarget.Progress) && parts.Count > 0 && !parts.Any(p => p.Use == wanted))
                excel.Assign(parts.OrderByDescending(p => p.Catalog.Valid.Count(c => c.Daily.Count > 0)).First(), wanted);
            Sources.Replace(parts.Select(p => new ImportSource(p, UsesFor(p), Assign)));
            if (IsNewWork) FillForm();
            Rebuild();
            if (!HasData)
                Error = IsNewWork ? "No encontramos conceptos, avances ni movimientos en estos archivos. Revisa que tengan encabezados como clave, descripción, unidad y cantidad."
                    : Target == ImportTarget.Program ? "No encontramos un programa con importes o cantidades por fecha en este archivo."
                    : Target == ImportTarget.Progress ? "No encontramos avances por fecha en este archivo."
                    : "No encontramos cobros ni gastos con fecha e importe en este archivo.";
        }

        private bool IsRelevant(ExcelPart part) => IsNewWork || (Target == ImportTarget.Cash ? part.Cash != null : part.Catalog != null && part.Catalog.HasDays);
        private ExcelUse[] UsesFor(ExcelPart part) => IsNewWork ? part.Uses
            : new[] { Target == ImportTarget.Program ? ExcelUse.Program : Target == ImportTarget.Progress ? ExcelUse.Progress : ExcelUse.Cash, ExcelUse.Ignore };

        private void Assign(ExcelPart part, ExcelUse use)
        {
            excel.Assign(part, use);
            foreach (var item in excel.Parts) chosen[item.Name] = item.Use;
            foreach (var source in Sources) source.Refresh();
            Run(Rebuild);
        }

        private void FillForm()
        {
            var hints = excel.Hints();
            workNotes.Clear();
            workNotes.AddRange(hints.Notes);
            loading = true;
            try
            {
                Action<string, string> fill = (key, value) =>
                {
                    // Lo que el usuario ya escribió no se reemplaza al agregar otro archivo.
                    var field = Form.Fields.Single(f => f.Key == key);
                    if (value != "" && field.Value.Trim() == "") field.Value = value;
                };
                fill("title", hints.Title); fill("type", hints.Type); fill("scope", hints.Scope);
                if (hints.Vat.HasValue) fill("vat", hints.Vat.Value.ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture));
                var dates = excel.CashParts.SelectMany(p => p.Cash.Movements).Select(m => m.Date).ToList();
                var start = hints.Start ?? (dates.Count > 0 ? dates.Min() : (DateTime?)null);
                var end = hints.End ?? (dates.Count > 0 ? dates.Max() : (DateTime?)null);
                if (start.HasValue && end >= start) Form.SetPeriod(start.Value, end.Value);
            }
            finally { loading = false; }
        }

        // ---- Lo encontrado ----
        private void Rebuild()
        {
            if (IsNewWork)
            {
                Concepts.Load(excel.Base == null ? new ImportPick[0] : excel.Base.Catalog.Concepts.Select(c => ConceptPick(c)));
                Program.Offer(excel.Base?.Use == ExcelUse.Program);
                Freeze.Offer(true);
            }
            if (Target == ImportTarget.Program) LoadProgram();
            if (IsNewWork || Target == ImportTarget.Progress) LoadProgress();
            if (IsNewWork || Target == ImportTarget.Cash) ReadCash(null);
            Notify(nameof(Tables));
            if (OpenGroup == null || !Tables.Contains(OpenGroup)) Show(Tables.FirstOrDefault());
            Refresh();
        }

        private static string Short(DateTime start, DateTime end) => start.ToString("dd/MM/yy", Mx.Culture) + " – " + end.ToString("dd/MM/yy", Mx.Culture);
        private static ImportPick ConceptPick(DetectedConcept c) => new ImportPick
        {
            Source = c, Row = c.Row, Code = c.Error == "" ? c.Code : c.SourceCode, Description = c.Description, Section = c.Section,
            Quantity = c.Quantity == 0 ? "" : Mx.Quantity(c.Quantity) + " " + c.Unit, Price = c.UnitPrice.ToString("#,##0.00##", Mx.Culture), Value = c.Amount,
            Period = c.Start.HasValue && c.End.HasValue ? Short(c.Start.Value, c.End.Value) : "",
            Available = c.Error == "", Note = c.Error == "" ? string.Join(" ", c.Notes) : c.Error
        };

        // Programa para conceptos que ya están en la obra.
        private void LoadProgram()
        {
            var part = excel.Parts.FirstOrDefault(p => p.Use == ExcelUse.Program);
            if (part == null) { Program.Load(new ImportPick[0]); return; }
            var match = ExcelConcepts.Match(part.Catalog.Concepts, saved.Concepts, c => c.Code, c => c.Description, c => c.Quantity);
            Program.Load(part.Catalog.Valid.Where(c => c.Daily.Count > 0).Select(c =>
            {
                var pick = ConceptPick(c);
                var dates = excel.Period(c).ToList();
                Concept concept;
                pick.Period = Short(dates.Min(), dates.Max());
                pick.Note = "";
                if (!match.TryGetValue(c, out concept)) { pick.Available = false; pick.Note = "No está en el presupuesto de esta obra."; return pick; }
                pick.Code = concept.Code;
                pick.Value = concept.Amount;
                pick.Quantity = Mx.Quantity(concept.Quantity) + " " + concept.Unit;
                pick.Price = concept.UnitPrice.ToString("#,##0.00##", Mx.Culture);
                if (dates.Min() < work.StartDate.Date || dates.Max() > work.EndDate.Date) { pick.Available = false; pick.Note = "Sus fechas quedan fuera de la obra; amplíala en «Editar obra»."; }
                pick.Source = Tuple.Create(c, concept);
                return pick;
            }));
        }

        private void LoadProgress()
        {
            progressNotes.Clear();
            var actual = excel.Actual;
            if (actual == null) { Progress.Load(new ImportPick[0]); return; }
            var today = DateTime.Today;
            var future = false;
            var over = false;
            var baseMatch = IsNewWork ? ExcelConcepts.Match(actual.Catalog.Concepts, excel.Base.Catalog.Valid, c => c.SourceCode, c => c.Description, c => c.Quantity) : null;
            var match = IsNewWork ? null : ExcelConcepts.Match(actual.Catalog.Concepts, saved.Concepts, c => c.Code, c => c.Description, c => c.Quantity);
            var history = saved.Progress.ToLookup(p => p.ConceptId);
            var rows = new List<ImportPick>();
            foreach (var item in actual.Catalog.Valid.Where(c => c.Daily.Count > 0))
            {
                future |= item.Daily.Keys.Last() > today;
                over |= item.DailyTotal > 1.0001m;
                DetectedConcept planned = null;
                Concept concept = null;
                var known = IsNewWork ? baseMatch.TryGetValue(item, out planned) : match.TryGetValue(item, out concept);
                if (concept == null) concept = (planned ?? item).ToConcept("importación", today, today);
                var cuts = ExcelWork.Cuts(concept, item, today);
                if (cuts.Count == 0) continue;
                var pick = new ImportPick { Row = item.Row, Code = IsNewWork ? planned?.Code ?? item.SourceCode : known ? concept.Code : item.SourceCode, Description = item.Description, Section = item.Section };
                pick.Source = item;
                if (!known) { pick.Available = false; pick.Note = IsNewWork ? "No está entre los conceptos del programa." : "No está en el presupuesto de esta obra."; }
                else if (!IsNewWork)
                {
                    var previous = history[concept.Id].ToList();
                    var before = cuts.Count;
                    cuts = cuts.Where(c => previous.All(p => p.Date.Date != c.Date.Date)).ToList();
                    if (cuts.Count == 0) { pick.Available = false; pick.Note = "Ya está registrado."; }
                    else
                    {
                        if (cuts.Count < before) pick.Note = (before - cuts.Count) + (before - cuts.Count == 1 ? " corte ya estaba registrado." : " cortes ya estaban registrados.");
                        try { foreach (var cut in cuts) { Scheduling.ValidateProgress(concept, cut, previous); previous.Add(cut); } }
                        catch (ArgumentException ex) { pick.Available = false; pick.Note = ex.Message; }
                    }
                    pick.Source = cuts;
                }
                if (cuts.Count > 0)
                {
                    var last = cuts[cuts.Count - 1];
                    pick.Date = last.Date;
                    pick.Period = cuts.Count == 1 ? last.Date.ToString("dd/MM/yy", Mx.Culture) : Short(cuts[0].Date, last.Date);
                    pick.Quantity = cuts.Count + (cuts.Count == 1 ? " corte" : " cortes");
                    pick.Category = Mx.Percent(last.Quantity / concept.Quantity * 100m);
                    pick.Value = Scheduling.ValueAt(concept, last.Quantity);
                }
                rows.Add(pick);
            }
            Progress.Load(rows);
            if (future) progressNotes.Add("El Excel trae avances con fecha posterior a hoy. Esos no se importan.");
            if (over) progressNotes.Add("Hay conceptos con más del 100 % ejecutado en el Excel. Su avance se limita al 100 %.");
        }

        private void ReadCash(int? forced)
        {
            DateTime? start = work?.StartDate ?? Form.PeriodStart.DateValue, end = work?.EndDate ?? Form.PeriodEnd.DateValue;
            excel.ReadCash(start, end, forced);
            var parts = excel.CashParts.ToList();
            cashNotes.Clear();
            cashNotes.AddRange(parts.SelectMany(p => p.Cash.Notes));
            loading = true;
            try
            {
                var dated = parts.Where(p => p.Cash.Years.Length > 0).ToList();
                Years = dated.SelectMany(p => p.Cash.Years).Distinct().OrderBy(y => y).ToArray();
                Notify(nameof(Years)); Notify(nameof(HasYears));
                Set(ref year, dated.Count == 0 ? 0 : dated[0].Cash.Year, nameof(Year));
            }
            finally { loading = false; }

            // Dos pagos iguales el mismo día son válidos: solo se descartan tantos como ya estén registrados.
            var known = saved.Expenses.Select(m => DetectedMovement.Key(false, m.Date, m.Description, m.Amount))
                .Concat(saved.Incomes.Select(m => DetectedMovement.Key(true, m.Date, m.Description, m.Amount)))
                .GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
            var picks = parts.SelectMany(p => p.Cash.Movements).OrderBy(m => m.Date).ThenBy(m => m.Row).Select(m =>
            {
                int count;
                var key = DetectedMovement.Key(m.IsIncome, m.Date, m.Description, m.Amount);
                var repeated = known.TryGetValue(key, out count) && count > 0;
                if (repeated) known[key] = count - 1;
                return new ImportPick { Source = m, Row = m.Row, Date = m.Date, Category = m.Category, Description = m.Description, Value = m.Amount, Available = !repeated, Note = repeated ? "Ya está registrado." : "" };
            }).ToList();
            Expenses.Load(picks.Where(p => !((DetectedMovement)p.Source).IsIncome));
            Incomes.Load(picks.Where(p => ((DetectedMovement)p.Source).IsIncome));
            Notify(nameof(Tables));
            if (OpenGroup != null && !OpenGroup.HasRows) Show(Tables.FirstOrDefault());
        }

        // ---- Resumen ----
        private static string Count(int n, string one, string many) => n.ToString("#,##0", Mx.Culture) + " " + (n == 1 ? one : many);
        private static string Money(ImportGroup group) => Mx.Money(group.Rows.Where(r => r.Include).Sum(r => r.Value));
        private static bool Registered(ImportGroup group) => group.HasRows && group.Rows.All(r => !r.Available);
        private static int Marked(ImportGroup group) => group.Rows.Count(r => r.Include);

        private void Refresh()
        {
            if (loading) return;
            var hasConcepts = Concepts.Include && Marked(Concepts) > 0;
            Concepts.Describe(Concepts.HasRows, Concepts.HasRows ? Marked(Concepts) + " de " + Count(Concepts.Rows.Count, "concepto", "conceptos") + " · " + Money(Concepts) : "No se encontraron conceptos");
            Progress.Describe(Progress.HasRows && (hasConcepts || !IsNewWork), !Progress.HasRows ? "No se encontraron avances por fecha"
                : !hasConcepts && IsNewWork ? "Necesita los conceptos" : Count(Marked(Progress), "concepto con avance", "conceptos con avance") + " · " + Money(Progress) + " ejecutado");
            if (IsNewWork)
            {
                var planned = excel?.Base?.Use == ExcelUse.Program;
                Program.Describe(planned && hasConcepts, !planned ? "No se encontró un programa por fechas" : !hasConcepts ? "Necesita los conceptos" : "Cuánto se planea ejecutar cada día, según el Excel");
                var forced = Progress.Active && Marked(Progress) > 0;
                if (forced) Freeze.Offer(true);
                Freeze.Describe(!forced && Program.Active, forced ? "Obligatorio para registrar avance real" : Program.Active ? "Necesario para ver la Curva S. Si lo quitas, queda como borrador" : "Necesita el programa");
            }
            else Program.Describe(Program.HasRows, Count(Marked(Program), "concepto", "conceptos") + " · " + Money(Program));
            Expenses.Describe(Expenses.HasRows, Registered(Expenses) ? "Ya están registrados" : Expenses.HasRows ? Count(Marked(Expenses), "gasto", "gastos") + " · " + Money(Expenses) : "No se encontraron gastos");
            Incomes.Describe(Incomes.HasRows, Registered(Incomes) ? "Ya están registrados" : Incomes.HasRows ? Count(Marked(Incomes), "cobro", "cobros") + " · " + Money(Incomes) : "No se encontraron cobros");

            BuildNotices();
            var parts = new List<string>();
            Action<ImportGroup, string, string> add = (group, one, many) => { if (Groups.Contains(group) && group.Selected.Count > 0) parts.Add(Count(group.Selected.Count, one, many)); };
            add(Concepts, Program.Active ? "concepto con su programa" : "concepto", Program.Active ? "conceptos con su programa" : "conceptos");
            if (!IsNewWork) add(Program, "concepto con programa", "conceptos con programa");
            add(Progress, "concepto con avance", "conceptos con avance"); add(Expenses, "gasto", "gastos"); add(Incomes, "cobro", "cobros");
            Summary = parts.Count == 0 ? "" : "Se importarán " + Join(parts) + ".";
            SaveLabel = IsNewWork ? "Crear obra" : parts.Count == 0 ? "Importar" : "Importar " + Count(Groups.Sum(g => g.Selected.Count), "seleccionado", "seleccionados");
            Blocking = HasData ? Validate(parts.Count) : "";
            Compare();
            foreach (var name in new[] { nameof(Summary), nameof(SaveLabel), nameof(Notices), nameof(HasNotices), nameof(HasFiles), nameof(HasData), nameof(ShowsForm), nameof(ChooseLabel), nameof(ClearLabel) }) Notify(name);
            CommandManager.InvalidateRequerySuggested();
        }

        private static string Join(List<string> parts) => parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " y " + parts[parts.Count - 1];

        private void BuildNotices()
        {
            var next = new List<string>();
            if (IsNewWork) next.AddRange(workNotes);
            var renamed = Concepts.Rows.Count(r => r.Available && ((DetectedConcept)r.Source).Code != ((DetectedConcept)r.Source).SourceCode);
            if (renamed > 0) next.Add((renamed == 1 ? "1 clave se repite en el Excel y se guardará" : renamed + " claves se repiten en el Excel y se guardarán") + " con «-2» al final para no perder conceptos.");
            var invalid = Concepts.Rows.Count(r => !r.Available);
            if (invalid > 0) next.Add(Count(invalid, "concepto no se puede importar", "conceptos no se pueden importar") + "; la tabla explica por qué.");
            next.AddRange(progressNotes);
            next.AddRange(cashNotes);
            if (Expenses.Rows.Concat(Incomes.Rows).Any(r => r.Source is DetectedMovement movement && !movement.HasVat)) next.Add("Los cobros y gastos se importan con el importe del Excel y sin IVA agregado. Si alguno lo incluye, edítalo después en Flujo de efectivo.");
            Notices = next;
        }

        private string Validate(int parts)
        {
            if (Target == ImportTarget.Program && saved.Frozen) return "El programa de esta obra ya está fijado. Edítalo desde Programa para que el cambio quede en el historial.";
            if (Target == ImportTarget.Progress && !saved.Frozen) return "Primero fija el programa de obra; el avance real se compara contra él.";
            if (parts == 0) return Groups.All(g => g.Rows.All(r => !r.Available)) ? "No hay nada nuevo que importar." : "Selecciona al menos un dato para importar.";
            if (Marked(Concepts) > 2000) return "Una obra admite hasta 2,000 conceptos.";
            if (saved.Expenses.Count + Expenses.Selected.Count > 5000 || saved.Incomes.Count + Incomes.Selected.Count > 5000) return "Una obra admite hasta 5,000 gastos y 5,000 cobros.";
            if (!IsNewWork) return "";
            if (Form.HasError) return Form.Error;
            var dates = Concepts.Sources<DetectedConcept>().SelectMany(excel.Period).ToList();
            if (dates.Count > 0 && (dates.Min() < Form.PeriodStart.DateValue || dates.Max() > Form.PeriodEnd.DateValue))
                return "Los conceptos van del " + Mx.Day(dates.Min()) + " al " + Mx.Day(dates.Max()) + ". La obra debe incluir esas fechas.";
            return "";
        }

        private WorkImport Build() => excel.Build(ShellViewModel.ReadWork(Form, null), Concepts.Sources<DetectedConcept>(), Progress.Sources<DetectedConcept>(),
            Expenses.Sources<DetectedMovement>().Concat(Incomes.Sources<DetectedMovement>()), Program.Active, Freeze.Include, DateTime.Today);

        // Si el usuario trae su propia Curva S, se le muestra si Trazal llega a los mismos números.
        private void Compare()
        {
            var next = new List<string>();
            if (IsNewWork && excel != null && Blocking == "" && excel.Parts.Any(p => p.Use == ExcelUse.Curve))
                try { next = excel.Compare(Build()); }
                catch (ArgumentException) { }
            Comparison = next;
            Notify(nameof(Comparison)); Notify(nameof(HasComparison));
        }

        // ---- Guardar ----
        public async Task SaveAll()
        {
            if (!Save.CanExecute(null)) return;
            SetBusy(true);
            try
            {
                Error = "";
                var message = Summary.Replace("Se importarán", IsNewWork ? "Obra creada con" : "Se importaron");
                if (IsNewWork)
                {
                    var import = Build();
                    await Task.Run(() => store.ImportWork(import));
                    shell.WorksPlace.Reset();
                    var dates = import.Progress.Select(p => p.Date).Concat(import.Movements.Select(m => m.Date)).Where(d => d <= DateTime.Today).ToList();
                    if (import.Freeze) shell.OpenPerformance(import.Work, dates.Count > 0 ? dates.Max() : (DateTime?)null);
                    else if (import.Concepts.Count > 0) shell.OpenWork(import.Work);
                    else shell.OpenFlujo(import.Work);
                }
                else if (Target == ImportTarget.Cash)
                {
                    var movements = Expenses.Sources<DetectedMovement>().Concat(Incomes.Sources<DetectedMovement>()).Select(m => m.ToMovement(work.Id)).ToList();
                    await Task.Run(() => store.ImportMovements(work.Id, movements));
                    Leave();
                }
                else if (Target == ImportTarget.Progress)
                {
                    var entries = Progress.Sources<List<ProgressEntry>>().SelectMany(e => e).ToList();
                    await Task.Run(() => store.ImportProgress(work.Id, entries));
                    shell.OpenAvanceReal(work, entries.Max(e => e.Date));
                }
                else
                {
                    var concepts = new List<Concept>(); var days = new List<PlannedDay>(); var amounts = new List<PlannedAmount>();
                    foreach (var pair in Program.Sources<Tuple<DetectedConcept, Concept>>())
                    {
                        var dates = excel.Period(pair.Item1).ToList();
                        pair.Item2.PlannedStartDate = dates.Min(); pair.Item2.PlannedEndDate = dates.Max();
                        concepts.Add(pair.Item2);
                        ExcelWork.Schedule(pair.Item2, pair.Item1, true, days, amounts);
                    }
                    await Task.Run(() => store.ImportProgram(work.Id, concepts, days, amounts));
                    Leave();
                }
                shell.SetStatus(message);
                Toast.Show(message);
            }
            catch (Exception ex) { Error = ex.Message; }
            finally { SetBusy(false); }
        }
    }
}
