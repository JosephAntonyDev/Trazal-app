using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    public sealed class ImportRow : Observable
    {
        private bool include;
        public bool Include
        {
            get => include;
            set { if (Set(ref include, value)) NotifyReview(); }
        }
        public int Row { get; set; }
        public string Code { get; set; }
        public string Description { get; set; }
        public string Unit { get; set; }
        public string Quantity { get; set; }
        public string Price { get; set; }
        private string baseError = "";
        private string error = "";
        public string BaseError { get => baseError; set => baseError = value ?? ""; }
        public string Error
        {
            get => error;
            set { if (Set(ref error, value ?? "")) NotifyReview(); }
        }
        public string Warning { get; set; } = "";
        public string Section { get; set; } = "";
        public bool HasSection => Section.Length > 0;
        public bool HasNote => Note.Length > 0;
        /// <summary>Lo que Trazal resolvió solo en esta fila, o por qué no se puede elegir.</summary>
        public string Note { get; set; } = "";
        public bool Available { get; set; } = true;
        private bool canSelect = true;
        public bool CanSelect { get => canSelect; set => Set(ref canSelect, value); }
        public bool BlocksImport => Include && Error.Length > 0;
        public int Priority => !Include ? 3 : BlocksImport ? 0 : Warning.Length > 0 ? 1 : 2;
        public string Review => !Available ? Note : !Include ? "Omitida" : BlocksImport ? Error : Warning.Length > 0 ? Warning : Note;
        public string Amount => Concept == null ? "" : Mx.Money(Concept.Amount);

        private void NotifyReview()
        {
            Notify(nameof(BlocksImport));
            Notify(nameof(Priority));
            Notify(nameof(Review));
        }
        public Concept Concept { get; set; }
    }
    public sealed class ImportColumn : Observable
    {
        private string label;
        public string Label { get => label; set => Set(ref label, value); }
        public string[] Choices { get; set; }
        private int index=-1;
        public int Index {get=>index;set=>Set(ref index,value);}
    }
    internal sealed class SourceOrder : System.Collections.IComparer
    {
        public int Compare(object x, object y) => ((ImportRow)x).Row.CompareTo(((ImportRow)y).Row);
    }
    internal sealed class ReviewOrder : System.Collections.IComparer
    {
        public int Compare(object x, object y)
        {
            var a = (ImportRow)x; var b = (ImportRow)y;
            var priority = a.Priority.CompareTo(b.Priority);
            return priority != 0 ? priority : a.Row.CompareTo(b.Row);
        }
    }
    public sealed class ImportViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private readonly Work work;
        private List<CatalogSheet> sheets=new List<CatalogSheet>();
        private CatalogSheet sheet;
        private string fileName="Selecciona un archivo .xlsx o .xls",error="",header="1",first="2",last="",rowInputWarning="";
        private bool nextRow,priceIsTotal,busy,reviewed;
        public string Title=>work.Title;
        public Work CurrentWork => work;
        public DateTime? CurrentCut => null;
        public string FileName{get=>fileName;private set=>Set(ref fileName,value);}
        public string Error{get=>error;private set{if(Set(ref error,value)){Notify(nameof(HasError));NotifyBlocking();}}}
        public bool HasError=>!string.IsNullOrEmpty(Error);
        public string RowInputWarning{get=>rowInputWarning;set{if(Set(ref rowInputWarning,value??""))Notify(nameof(HasRowInputWarning));}}
        public bool HasRowInputWarning=>!string.IsNullOrEmpty(RowInputWarning);
        public List<CatalogSheet> Sheets=>sheets;
        public CatalogSheet Sheet{get=>sheet;set{if(Set(ref sheet,value)){Notify(nameof(SheetRangeHelp));Notify(nameof(HasSheetRangeHelp));Detect();BuildAutomatic();NotifyBlocking();}}}
        public string SheetRangeHelp=>Sheet==null?"":"Hoja con "+Sheet.Rows.Count+(Sheet.Rows.Count==1?" fila disponible.":" filas disponibles.");
        public bool HasSheetRangeHelp=>!string.IsNullOrEmpty(SheetRangeHelp);
        public ObservableCollection<ImportColumn> Columns{get;}=new ObservableCollection<ImportColumn>();
        public BulkCollection<ImportRow> Rows{get;}=new BulkCollection<ImportRow>();
        public ListCollectionView PreviewRows { get; }
        public string Header{get=>header;set{if(Set(ref header,value)){SetColumns();InvalidatePreview();}}}
        public string First{get=>first;set{if(Set(ref first,value))InvalidatePreview();}}
        public string Last{get=>last;set{if(Set(ref last,value))InvalidatePreview();}}
        public bool PriceNextRow{get=>nextRow;set{if(Set(ref nextRow,value))InvalidatePreview();}}
        public bool PriceIsTotal
        {
            get => priceIsTotal;
            set
            {
                if (!Set(ref priceIsTotal, value)) return;
                if (Columns.Count == 5) Columns[4].Label = PriceLabel;
                InvalidatePreview();
            }
        }
        private string PriceLabel => PriceIsTotal ? "Importe del concepto *" : "Precio unitario sin IVA *";
        public string RoundingNotice
        {
            get
            {
                var rows = roundedRows;
                if (rows.Count == 0) return "";
                return "El redondeo del precio unitario cambia el importe de " +
                    (rows.Count == 1 ? "la fila " : "las filas ") + string.Join(", ", rows.Take(5)) +
                    (rows.Count > 5 ? "…" : "") + ". Revisa la diferencia antes de confirmar.";
            }
        }
        public bool HasRoundingNotice => RoundingNotice != "";
        public bool Reviewed{get=>reviewed;set{if(Set(ref reviewed,value)){NotifyBlocking();CommandManager.InvalidateRequerySuggested();}}}
        public bool Ready=>!busy;
        private bool settingsOpen = true;
        public bool SettingsOpen
        {
            get => settingsOpen;
            private set
            {
                if (!Set(ref settingsOpen, value)) return;
                Notify(nameof(SettingsClosed));
                Notify(nameof(ShowSettings));
                Notify(nameof(PreviewSource));
            }
        }
        public bool SettingsClosed => !SettingsOpen;
        public bool HasFile => Sheet != null;
        public bool NoFile => !HasFile;
        public bool ShowSettings => SettingsOpen && HasFile;
        public bool HasPreview => Rows.Count > 0;
        public string PreviewSource => SettingsOpen || Sheet == null ? SheetRangeHelp : Automatic ? "Conceptos encontrados en la hoja «" + Sheet.Name + "»" : $"{Sheet.Name}  ·  Filas {First}–{Last}";
        public string ValidSubtotal => Mx.Money(validSubtotal);
        public string Summary => Automatic ? AutomaticSummary : NoFile ? "" : !HasPreview ? "Prepara la vista previa para revisar las filas." :
            $"{includedCount} seleccionadas  ·  {Rows.Count - includedCount} omitidas  ·  {errorCount} con errores";
        // Un catálogo puede traer miles de filas: se cuentan una vez por cambio, no cada vez que la pantalla pregunta.
        private int includedCount, errorCount;
        private decimal validSubtotal;
        private List<int> roundedRows = new List<int>();
        private void CountRows()
        {
            includedCount = errorCount = 0;
            validSubtotal = 0m;
            roundedRows = new List<int>();
            foreach (var row in Rows)
            {
                if (!row.Include) continue;
                includedCount++;
                if (row.Error != "") { errorCount++; continue; }
                validSubtotal += row.Concept.Amount;
                if (row.Warning != "") roundedRows.Add(row.Row);
            }
        }
        private bool clearingErrors;
        public bool HasSelectedErrors => errorCount > 0;
        // ---- Detección automática ----
        private Dictionary<CatalogSheet, DetectedCatalog> catalogs = new Dictionary<CatalogSheet, DetectedCatalog>();
        private Dictionary<ImportRow, DetectedConcept> detected = new Dictionary<ImportRow, DetectedConcept>();
        private bool automatic, importAll = true, withProgram, canBringProgram;
        private string dateNotice = "";
        /// <summary>Trazal encontró los conceptos sin que el usuario indicara filas ni columnas.</summary>
        public bool Automatic
        {
            get => automatic;
            private set { if (Set(ref automatic, value)) { Notify(nameof(NeedsReview)); Notify(nameof(ShowsCheckboxes)); Notify(nameof(ImportLabel)); } }
        }
        public bool NeedsReview => !Automatic;
        /// <summary>Verdadero: se importan todos los detectados. Falso: el usuario elige en la tabla.</summary>
        public bool ImportAll
        {
            get => importAll;
            set
            {
                if (!Set(ref importAll, value)) return;
                Notify(nameof(ChooseSome));
                Notify(nameof(ShowsCheckboxes));
                if (value) SelectRows(true);
                foreach (var row in Rows) row.CanSelect = row.Available && !value;
                NotifyPreview();
            }
        }
        public bool ChooseSome => !ImportAll;
        /// <summary>Con «Importar todo» los cuadritos sobran: ya están todos elegidos.</summary>
        public bool ShowsCheckboxes => !Automatic || ChooseSome;
        public bool WithProgram { get => withProgram; set => Set(ref withProgram, value); }
        public bool CanBringProgram { get => canBringProgram; private set => Set(ref canBringProgram, value); }
        public string DateNotice { get => dateNotice; private set { if (Set(ref dateNotice, value)) Notify(nameof(HasDateNotice)); } }
        public bool HasDateNotice => DateNotice != "";
        public ICommand UseAll { get; }
        public ICommand UseSome { get; }
        public ICommand SelectAll { get; }
        public ICommand SelectNone { get; }
        public string AllLabel => "Importar todo (" + Rows.Count(r => r.Available) + ")";
        public string ImportLabel => !Automatic ? "Importar selección" : !ImportAll ? "Importar " + includedCount + (includedCount == 1 ? " seleccionado" : " seleccionados")
            : includedCount == 1 ? "Importar 1 concepto" : "Importar los " + includedCount + " conceptos";
        private string AutomaticSummary
        {
            get
            {
                var repeated = Rows.Count(r => !r.Available && r.Concept != null);
                var invalid = Rows.Count(r => !r.Available && r.Concept == null);
                return Rows.Count + (Rows.Count == 1 ? " concepto detectado  ·  " : " conceptos detectados  ·  ") + includedCount + (includedCount == 1 ? " seleccionado" : " seleccionados")
                    + (repeated == 0 ? "" : "  ·  " + repeated + " ya en la obra") + (invalid == 0 ? "" : "  ·  " + invalid + " sin cantidad válida");
            }
        }
        private void SelectRows(bool include)
        {
            clearingErrors = true;
            try { foreach (var row in Rows) row.Include = include && row.Available; }
            finally { clearingErrors = false; }
        }
        private void BuildAutomatic()
        {
            DetectedCatalog catalog;
            if (Sheet == null || !catalogs.TryGetValue(Sheet, out catalog)) return;
            var data = store.ReadWorkData(work.Id, WorkParts.Concepts);
            existingConceptCount = data.Concepts.Count;
            var saved = ExcelConcepts.Match(catalog.Concepts, data.Concepts, c => c.Code, c => c.Description, c => c.Quantity);
            ExcelConcepts.AssignCodes(catalog.Concepts.Where(c => !saved.ContainsKey(c)), data.Concepts.Select(c => c.Code));

            // Las fechas del Excel se respetan solo si toda la planeación cabe en el periodo de la obra.
            var periods = catalog.Valid.Where(c => c.Start.HasValue && c.End.HasValue).ToList();
            var dates = periods.SelectMany(c => new[] { c.Start.Value, c.End.Value }).Concat(catalog.Valid.SelectMany(c => c.Daily.Keys)).ToList();
            var fits = dates.Count > 0 && dates.Min() >= work.StartDate.Date && dates.Max() <= work.EndDate.Date;
            DateNotice = dates.Count == 0 || fits ? "" : "El programa de este Excel va del " + Mx.Day(dates.Min()) + " al " + Mx.Day(dates.Max()) + (work.StartDate.Date == work.EndDate.Date ? " y la obra dura solo el " + Mx.Day(work.StartDate) : " y la obra, del " + Mx.Day(work.StartDate) + " al " + Mx.Day(work.EndDate))
                + ". Los conceptos usarán las fechas de la obra; para conservar las del Excel, amplía primero la obra en «Editar obra».";
            CanBringProgram = fits && !data.Frozen && catalog.Valid.Any(c => c.Daily.Count > 0);
            WithProgram = false;

            detected = new Dictionary<ImportRow, DetectedConcept>();
            var next = new List<ImportRow>();
            foreach (var item in catalog.Concepts)
            {
                var row = new ImportRow
                {
                    Row = item.Row, Section = item.Section, Code = item.Error == "" ? item.Code : item.SourceCode, Description = item.Description, Unit = item.Unit,
                    Quantity = item.Quantity == 0 ? "" : item.Quantity.ToString("#,##0.####", Mx.Culture), Price = item.Error == "" ? item.UnitPrice.ToString("#,##0.00##", Mx.Culture) : ""
                };
                if (item.Error != "") { row.Available = false; row.Note = item.Error; }
                else
                {
                    var useDates = fits && item.Start.HasValue && item.End.HasValue;
                    row.Concept = item.ToConcept(work.Id, useDates ? item.Start.Value : work.StartDate, useDates ? item.End.Value : work.EndDate);
                    row.Note = string.Join(" ", item.Notes);
                    if (saved.ContainsKey(item)) { row.Available = false; row.Code = saved[item].Code; row.Note = "Ya está en esta obra."; }
                }
                row.Include = row.Available;
                row.CanSelect = row.Available && !ImportAll;
                row.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(ImportRow.Include) && !clearingErrors) NotifyPreview(); };
                detected.Add(row, item);
                next.Add(row);
            }
            Automatic = true;
            PreviewRows.CustomSort = new SourceOrder();
            Rows.Replace(next);
            SettingsOpen = false;
            NotifyPreview();
        }

        public ICommand DeselectErrors { get; }
        public ICommand ToggleSettings { get; }
        public string PreviewBlockingReason=>busy?"":PreviewValidationError();
        public bool HasPreviewBlockingReason=>!string.IsNullOrEmpty(PreviewBlockingReason);
        private int existingConceptCount;
        public string ImportBlockingReason
        {
            get
            {
                if(busy||HasError)return "";
                if(Rows.Count==0)return Sheet!=null&&!HasPreviewBlockingReason?"Pulsa «Preparar vista previa» para revisar las filas antes de importar.":"";
                if(Automatic&&includedCount==0)return Rows.Any(r=>r.Available)?"Selecciona al menos un concepto para importar.":"Todos los conceptos de este Excel ya están en la obra.";
                if(includedCount==0)return "Marca al menos una fila en la columna «Incluir» para habilitar «Importar selección».";
                if(existingConceptCount + includedCount > 2000)return "La selección supera el límite máximo de 2,000 conceptos por obra.";
                if(errorCount>0)return "Revisa las filas resaltadas al inicio de la tabla antes de importar.";
                return Reviewed||Automatic?"":"Marca la casilla de confirmación para habilitar «Importar selección».";
            }
        }
        public bool HasImportBlockingReason=>!string.IsNullOrEmpty(ImportBlockingReason);
        public ICommand Choose{get;}
        public ICommand Preview{get;}
        public ICommand Import{get;}
        public ICommand Back{get;}
        public ImportViewModel(ShellViewModel shell,LocalStore store,Work work)
        {
            this.shell=shell;this.store=store;this.work=work;
            // Keep the source order for saving. Only the preview groups rows by review priority.
            PreviewRows = new ListCollectionView(Rows);
            PreviewRows.CustomSort = new ReviewOrder();
            DeselectErrors = new ActionCommand(_ => DeselectInvalidRows(), _ => Ready && HasSelectedErrors);
            UseAll = new ActionCommand(_ => ImportAll = true, _ => Ready);
            UseSome = new ActionCommand(_ => ImportAll = false, _ => Ready);
            SelectAll = new ActionCommand(_ => { SelectRows(true); NotifyPreview(); }, _ => Ready && includedCount < Rows.Count(r => r.Available));
            SelectNone = new ActionCommand(_ => { SelectRows(false); NotifyPreview(); }, _ => Ready && includedCount > 0);
            ToggleSettings = new ActionCommand(_ => SettingsOpen = !SettingsOpen, _ => HasPreview && Ready);
            Choose=new ActionCommand(async _=>await ChooseFile(),_=>!busy);
            Preview=new ActionCommand(_=>BuildPreview(),_=>!busy&&string.IsNullOrEmpty(PreviewValidationError()));
            Import=new ActionCommand(_=>Save(),_=>!busy&&(Reviewed||Automatic)&&includedCount>0&&errorCount==0&&existingConceptCount+includedCount<=2000);
            Back=new ActionCommand(_=>shell.OpenWork(work),_=>!busy);
        }
        private string PreviewValidationError()
        {
            if(Sheet==null)return "Elige un archivo Excel (.xlsx o .xls) para habilitar «Preparar vista previa».";
            if(Sheet.Rows.Count==0)return "La hoja seleccionada no contiene filas para importar.";
            int h,from,to;
            if(!int.TryParse(Header,out h)||h<1||h>Sheet.Rows.Count)return "La fila del encabezado debe estar entre 1 y "+Sheet.Rows.Count+".";
            if(!int.TryParse(First,out from)||from<1||from>Sheet.Rows.Count)return "La primera fila de datos debe estar entre 1 y "+Sheet.Rows.Count+".";
            if(!int.TryParse(Last,out to)||to<from||to>Sheet.Rows.Count)return "La última fila debe estar entre "+from+" y "+Sheet.Rows.Count+".";
            var cols=Columns.Select(c=>c.Index).ToArray();
            if(cols.Length!=5||cols.Any(c=>c<0))return "Asigna las cinco columnas obligatorias del catálogo.";
            if(cols.Distinct().Count()!=5)return "Cada campo obligatorio debe usar una columna distinta de Excel.";
            return "";
        }
        private void NotifyBlocking()
        {
            Notify(nameof(PreviewBlockingReason));
            Notify(nameof(HasPreviewBlockingReason));
            Notify(nameof(RoundingNotice));
            Notify(nameof(HasRoundingNotice));
            Notify(nameof(ImportBlockingReason));
            Notify(nameof(HasImportBlockingReason));
        }
        private async Task ChooseFile()
        {
            var picker=new OpenFileDialog{Title="Seleccionar catálogo de conceptos",Filter="Libro de Excel (*.xlsx;*.xls)|*.xlsx;*.xls",CheckFileExists=true};
            if(picker.ShowDialog()!=true)return;
            await LoadFile(picker.FileName);
        }
        /// <summary>Lee el libro, busca los conceptos en todas sus hojas y muestra la que tenga más.</summary>
        public async Task LoadFile(string path)
        {
            InvalidatePreview();
            busy=true;Notify(nameof(Ready));NotifyBlocking();CommandManager.InvalidateRequerySuggested();Error="Leyendo archivo…";
            try
            {
                var loaded=await Task.Run(()=>{var read=ExcelCatalog.Read(path);return Tuple.Create(read,FindCatalogs(read));});
                FileName=Path.GetFileName(path);
                ShowDetected(loaded.Item1,loaded.Item2);
            }
            catch(Exception ex){Error="No se pudo leer el archivo: "+ex.Message;}
            finally{busy=false;Notify(nameof(Ready));NotifyBlocking();CommandManager.InvalidateRequerySuggested();}
        }
        private static Dictionary<CatalogSheet,DetectedCatalog> FindCatalogs(List<CatalogSheet> read)
            =>read.Select(ExcelConcepts.Find).Where(c=>c!=null&&c.Valid.Any()).ToDictionary(c=>c.Sheet);
        /// <summary>Mismo camino que LoadFile, con un libro ya leído.</summary>
        public void LoadAutomatic(List<CatalogSheet> read)=>ShowDetected(read,FindCatalogs(read));
        private void ShowDetected(List<CatalogSheet> read,Dictionary<CatalogSheet,DetectedCatalog> found)
        {
            sheets=read;catalogs=found;Notify(nameof(Sheets));
            var best=found.Values.OrderByDescending(c=>c.HasPrices).ThenByDescending(c=>c.Valid.Count()).FirstOrDefault();
            importAll=true;Notify(nameof(ImportAll));Notify(nameof(ChooseSome));Notify(nameof(ShowsCheckboxes));
            Sheet=best?.Sheet??sheets.FirstOrDefault();NotifyFile();
            Error=best!=null?"":sheets.Any(s=>ExcelMovements.Find(s)!=null)?"Este archivo trae cobros y gastos, no conceptos. Impórtalo desde Flujo de efectivo."
                :"No encontramos conceptos en este archivo. Indica la hoja, las filas y las columnas para prepararlos manualmente.";
        }
        // Also used by integration tests: same workflow as the file picker.
        public void LoadSheets(List<CatalogSheet> source){sheets=source;Notify(nameof(Sheets));Sheet=sheets.FirstOrDefault();NotifyFile();}
        private void NotifyFile(){Notify(nameof(HasFile));Notify(nameof(NoFile));Notify(nameof(ShowSettings));Notify(nameof(Summary));}
        private void Detect()
        {
            if(Sheet==null)return;
            int row=Sheet.Rows.FindIndex(r=>
            {
                bool code=false,quantity=false;
                foreach(var value in r)
                {
                    if(string.IsNullOrWhiteSpace(value))continue;
                    var name=ExcelCatalog.Normalize(value);
                    code|=name=="CODIGO"||name=="CLAVE";
                    quantity|=name.Contains("CANTIDAD");
                }
                return code&&quantity;
            });
            Header=(Math.Max(0,row)+1).ToString();First=(Math.Max(0,row)+2).ToString();Last=Sheet.Rows.Count.ToString();
            SetColumns();
            InvalidatePreview();
        }
        private void SetColumns()
        {
            if(Sheet==null)return;
            int h;if(!int.TryParse(Header,out h)||h<1||h>Sheet.Rows.Count)return;
            string[] aliases={"CLAVE|CODIGO","DESCRIPCION|CONCEPTO","UNIDAD","CANTIDAD|VOLUMEN","PRECIOUNITARIO|PUNITARIO|PU"};
            // The execution schedule places the full amount directly below the end date.
            var headers = Enumerable.Range(0, Sheet.Width)
                .Select(i => ExcelCatalog.Normalize(Sheet.Cell(h-1, i))).ToArray();
            var matches = aliases.Select(group =>
            {
                var names = group.Split('|');
                return Array.FindIndex(headers, name => names.Any(a => name.StartsWith(a, StringComparison.Ordinal)));
            }).ToArray();
            var schedule = headers.Length >= 7 && headers[6] == "TERMINO" && headers[5] == "INICIO"
                && matches[0] == 1 && matches[1] == 2 && matches[2] == 4 && matches[3] == 3 && matches[4] < 0
                && Sheet.Rows.Take(h-1).Any(r => r.Length > 0 &&
                    ExcelCatalog.Normalize(r[0]).StartsWith("PROGRAMADEMONTOS", StringComparison.Ordinal));
            PriceNextRow = schedule;
            PriceIsTotal = schedule;
            string[] labels={"Clave *","Descripción *","Unidad *","Cantidad *",PriceLabel};
            var choices=Enumerable.Range(0,Sheet.Width).Select(i=>Letter(i)+" · "+Sheet.Cell(h-1,i)).ToArray();
            Columns.Clear();
            for(int i=0;i<5;i++)
            {
                int found = matches[i];
                if (i == 4 && schedule) found = 6;
                var column=new ImportColumn{Label=labels[i],Choices=choices,Index=found};
                column.PropertyChanged+=(_,__)=>InvalidatePreview();Columns.Add(column);
            }
        }
        private static string Letter(int i){var s="";for(i++;i>0;i=(i-1)/26)s=(char)('A'+(i-1)%26)+s;return s;}
        private void InvalidatePreview()
        {
            Rows.Replace(new ImportRow[0]);
            Automatic = false;
            CanBringProgram = false;
            DateNotice = "";
            PreviewRows.CustomSort = new ReviewOrder();
            Reviewed = false;
            Error = "";
            SettingsOpen = true;
            NotifyPreview();
        }

        private void NotifyPreview()
        {
            CountRows();
            Notify(nameof(HasPreview));
            Notify(nameof(PreviewSource));
            Notify(nameof(Summary));
            Notify(nameof(ValidSubtotal));
            Notify(nameof(HasSelectedErrors));
            Notify(nameof(AllLabel));
            Notify(nameof(ImportLabel));
            NotifyBlocking();
            CommandManager.InvalidateRequerySuggested();
        }
        public void BuildPreview()
        {
            InvalidatePreview();
            try
            {
                int from,to,h;
                if(Sheet==null||!int.TryParse(Header,out h)||h<1||h>Sheet.Rows.Count||!int.TryParse(First,out from)||!int.TryParse(Last,out to)||from<1||to<from||to>Sheet.Rows.Count)throw new ArgumentException("Revisa la fila del encabezado y la primera y última fila de datos.");
                var cols=Columns.Select(c=>c.Index).ToArray();
                if(cols.Length!=5||cols.Any(c=>c<0)||cols.Distinct().Count()!=5)throw new ArgumentException("Selecciona cinco columnas distintas.");
                var existingList=store.GetConcepts(work.Id);
                existingConceptCount=existingList.Count;
                var existing=new HashSet<string>(existingList.Select(c=>c.Code.Trim()),StringComparer.OrdinalIgnoreCase);
                var next=new List<ImportRow>();
                for(int i=from-1;i<to;i++)
                {
                    if(Sheet.Rows[i].All(string.IsNullOrWhiteSpace))continue;
                    var row=new ImportRow{Row=i+1,Code=Sheet.Cell(i,cols[0]),Description=Sheet.Cell(i,cols[1]),Unit=Sheet.Cell(i,cols[2]),Quantity=Sheet.Cell(i,cols[3]),Price=Sheet.Cell(i+(PriceNextRow?1:0),cols[4]),Error=""};
                    row.Include=!string.IsNullOrWhiteSpace(row.Code);
                    try
                    {
                        row.Concept = ExcelCatalog.Parse(Sheet, i, cols, PriceNextRow, work.Id, PriceIsTotal);
                        row.Concept.PlannedStartDate = work.StartDate;
                        row.Concept.PlannedEndDate = work.EndDate;
                        if (PriceIsTotal)
                        {
                            var original = Budget.Round(ExcelCatalog.Number(row.Price));
                            row.Price = row.Concept.UnitPrice.ToString("#,##0.00##", Mx.Culture);
                            if (original != row.Concept.Amount)
                                row.Warning = "Redondeo de " + Mx.Money(original) + " a " + row.Amount + ".";
                        }
                        if (existing.Contains(row.Code.Trim())) row.BaseError = "La clave ya existe en esta obra.";
                    }
                    catch(ArgumentException ex)
                    {
                        row.BaseError = ex.Message;
                        if (PriceIsTotal) row.Price = "";
                    }
                    row.Error=row.BaseError;
                    row.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(ImportRow.Include) && !clearingErrors)
                            SelectionChanged();
                    };
                    next.Add(row);
                }
                MarkDuplicates(next);
                Rows.Replace(next);
                SettingsOpen = !HasPreview;
                NotifyPreview();
            }
            catch(Exception ex)
            {
                InvalidatePreview();
                Error = ex.Message;
            }
        }
        private void DeselectInvalidRows()
        {
            // Freeze the group before revalidating so every occurrence of a duplicate is omitted.
            var invalid = Rows.Where(r => r.BlocksImport).ToList();
            if (!Ready || invalid.Count == 0) return;
            clearingErrors = true;
            try
            {
                foreach (var row in invalid) row.Include = false;
            }
            finally
            {
                clearingErrors = false;
                SelectionChanged();
            }
        }

        private void SelectionChanged()
        {
            Reviewed = false;
            MarkDuplicates(Rows);
            PreviewRows.Refresh();
            NotifyPreview();
        }

        private static void MarkDuplicates(IEnumerable<ImportRow> rows)
        {
            var duplicates = rows.Where(r => r.Include && !string.IsNullOrWhiteSpace(r.Code))
                .GroupBy(r => r.Code.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .ToDictionary(g => g.Key, g => "Clave repetida en filas " +
                    string.Join(", ", g.Take(5).Select(r => r.Row)) + (g.Count() > 5 ? "…" : "") +
                    ".", StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var error = row.BaseError;
                if (error == "" && row.Include && !string.IsNullOrWhiteSpace(row.Code)
                    && duplicates.TryGetValue(row.Code.Trim(), out var duplicate))
                    error = duplicate;
                row.Error = error;
            }
        }
        private void Save()
        {
            if(!Import.CanExecute(null))return;
            var rows = Rows.Where(r => r.Include).ToList();
            var selected = rows.Select(r => r.Concept).ToList();
            List<PlannedDay> days = null;
            List<PlannedAmount> amounts = null;
            if (Automatic && CanBringProgram && WithProgram)
            {
                days = new List<PlannedDay>(); amounts = new List<PlannedAmount>();
                foreach (var row in rows)
                {
                    var item = detected[row];
                    if (item.Daily.Count > 0)
                    {
                        // El calendario puede empezar antes o terminar después que las fechas escritas del concepto.
                        if (item.Daily.Keys.First() < row.Concept.PlannedStartDate) row.Concept.PlannedStartDate = item.Daily.Keys.First();
                        if (item.Daily.Keys.Last() > row.Concept.PlannedEndDate) row.Concept.PlannedEndDate = item.Daily.Keys.Last();
                    }
                    ExcelWork.Schedule(row.Concept, item, true, days, amounts);
                }
            }
            Action<ProgramEdit> commit = edit =>
            {
                try
                {
                    store.ImportConcepts(work.Id, selected, edit, days, amounts);
                    shell.OpenWork(work);
                    shell.SetStatus((selected.Count == 1 ? "1 concepto importado" : selected.Count + " conceptos importados") + ". Revisa el presupuesto y prepara el programa de obra." + (edit == null ? "" : " El cambio quedó en el historial."));
                }
                catch (Exception ex) { Error = ex.Message; }
            };
            // Solo pregunta si el programa está fijado.
            shell.ConfirmProgramEdit(work, commit);
        }
    }
}
