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
        public bool BlocksImport => Include && Error.Length > 0;
        public int Priority => !Include ? 3 : BlocksImport ? 0 : Warning.Length > 0 ? 1 : 2;
        public string Review => !Include ? "Omitida" : BlocksImport ? Error : Warning;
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
        public CatalogSheet Sheet{get=>sheet;set{if(Set(ref sheet,value)){Notify(nameof(SheetRangeHelp));Notify(nameof(HasSheetRangeHelp));Detect();NotifyBlocking();}}}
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
                Notify(nameof(PreviewSource));
            }
        }
        public bool SettingsClosed => !SettingsOpen;
        public bool HasPreview => Rows.Count > 0;
        public string PreviewSource => SettingsOpen || Sheet == null ? SheetRangeHelp : $"{Sheet.Name}  ·  Filas {First}–{Last}";
        public string ValidSubtotal => Mx.Money(validSubtotal);
        public string Summary => !HasPreview ? "Prepara la vista previa para revisar las filas." :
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
                if(includedCount==0)return "Marca al menos una fila en la columna «Incluir» para habilitar «Importar selección».";
                if(existingConceptCount + includedCount > 2000)return "La selección supera el límite máximo de 2,000 conceptos por obra.";
                if(errorCount>0)return "Revisa las filas resaltadas al inicio de la tabla antes de importar.";
                return Reviewed?"":"Marca la casilla de confirmación para habilitar «Importar selección».";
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
            ToggleSettings = new ActionCommand(_ => SettingsOpen = !SettingsOpen, _ => HasPreview && Ready);
            Choose=new ActionCommand(async _=>await ChooseFile(),_=>!busy);
            Preview=new ActionCommand(_=>BuildPreview(),_=>!busy&&string.IsNullOrEmpty(PreviewValidationError()));
            Import=new ActionCommand(_=>Save(),_=>!busy&&Reviewed&&includedCount>0&&errorCount==0&&existingConceptCount+includedCount<=2000);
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
            InvalidatePreview();
            busy=true;Notify(nameof(Ready));NotifyBlocking();CommandManager.InvalidateRequerySuggested();Error="Leyendo archivo…";
            try{var loaded=await Task.Run(()=>ExcelCatalog.Read(picker.FileName));sheets=loaded;Notify(nameof(Sheets));FileName=Path.GetFileName(picker.FileName);Sheet=sheets.FirstOrDefault();Error="";}
            catch(Exception ex){Error="No se pudo leer el archivo: "+ex.Message;}
            finally{busy=false;Notify(nameof(Ready));NotifyBlocking();CommandManager.InvalidateRequerySuggested();}
        }
        // Also used by integration tests: same workflow as the file picker.
        public void LoadSheets(List<CatalogSheet> source){sheets=source;Notify(nameof(Sheets));Sheet=sheets.FirstOrDefault();}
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
            var selected = Rows.Where(r => r.Include).Select(r => r.Concept).ToList();
            Action<ProgramEdit> commit = edit =>
            {
                try
                {
                    store.ImportConcepts(work.Id, selected, edit);
                    shell.OpenWork(work);
                    shell.SetStatus("Catálogo importado. Revisa el presupuesto y prepara el programa de obra." + (edit == null ? "" : " El cambio quedó en el historial."));
                }
                catch (Exception ex) { Error = ex.Message; }
            };
            // Solo pregunta si el programa está fijado.
            shell.ConfirmProgramEdit(work, commit);
        }
    }
}
