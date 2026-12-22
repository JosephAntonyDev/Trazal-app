using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    public class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Notify([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        { if (EqualityComparer<T>.Default.Equals(field, value)) return false; field = value; Notify(name); return true; }
    }
    public sealed class ActionCommand : ICommand
    {
        private readonly Action<object> execute;
        private readonly Func<object, bool> canExecute;
        public ActionCommand(Action<object> execute, Func<object, bool> canExecute = null) { this.execute = execute; this.canExecute = canExecute; }
        public bool CanExecute(object parameter) => canExecute == null || canExecute(parameter);
        public void Execute(object parameter) => execute(parameter);
        public event EventHandler CanExecuteChanged { add { CommandManager.RequerySuggested += value; } remove { CommandManager.RequerySuggested -= value; } }
    }
    public sealed class Field : Observable
    {
        public string Key { get; set; }
        private string label;
        public string Label { get => label; set => Set(ref label, value); }
        private string help = "";
        public string Help { get => help; set { if (Set(ref help, value ?? "")) Notify(nameof(HasHelp)); } }
        public bool HasHelp => !string.IsNullOrEmpty(Help);
        private string detailHelp = "";
        public string DetailHelp { get => detailHelp; set { if (Set(ref detailHelp, value ?? "")) Notify(nameof(HasDetailHelp)); } }
        public bool HasDetailHelp => !string.IsNullOrEmpty(DetailHelp);
        private string inputWarning = "";
        public string InputWarning { get => inputWarning; set { if (Set(ref inputWarning, value ?? "")) Notify(nameof(HasInputWarning)); } }
        public bool HasInputWarning => !string.IsNullOrEmpty(InputWarning);
        private string placeholder = "";
        public string Placeholder { get => placeholder; set => Set(ref placeholder, value ?? ""); }
        public int MaxLength { get; set; } = 180;
        private string[] choices;
        public string[] Choices
        {
            get => choices;
            set { if (Set(ref choices, value)) Notify(nameof(IsChoice)); }
        }
        public bool IsChoice => Choices != null;
        public bool IsDate => Key == "date" || Key == "start" || Key == "end";
        public InputFilterMode InputMode { get; set; }
        public bool IsMultiline { get; set; }
        public bool EmptyIsZero { get; set; }
        private bool isVisible = true;
        public bool IsVisible { get => isVisible; set => Set(ref isVisible, value); }
        private DateTime? dateMinimum;
        public DateTime? DateMinimum { get => dateMinimum; set { if (Set(ref dateMinimum, value?.Date)) NotifyFirstDate(); } }
        private DateTime? dateMaximum;
        public DateTime? DateMaximum { get => dateMaximum; set => Set(ref dateMaximum, value?.Date); }
        /// <summary>A qué periodo pertenecen los límites y cómo ampliarlo; se usa para explicar un día no disponible.</summary>
        public string DateScope { get; set; } = "";
        public string DateScopeHint { get; set; } = "";
        /// <summary>Inicio del mismo periodo: esta fecha no puede quedar antes.</summary>
        internal Field StartField { get; set; }
        public DateTime? FirstDate => StartField?.DateValue > (DateMinimum ?? DateTime.MinValue) ? StartField.DateValue : DateMinimum;
        internal void NotifyFirstDate() => Notify(nameof(FirstDate));
        public string ExplainDate(DateTime day)
        {
            var insideLimits = !(day < DateMinimum) && !(day > DateMaximum);
            if (insideLimits && day < StartField?.DateValue)
                return "El término no puede ser antes del inicio (" + StartField.DateValue.Value.ToString("dd/MM/yyyy") + ").";
            if (DateScope.Length > 0 && DateMinimum.HasValue && DateMaximum.HasValue)
                return "El " + day.ToString("dd/MM/yyyy") + " está fuera del periodo " + DateScope + " (" + DateMinimum.Value.ToString("dd/MM/yyyy") + " – " + DateMaximum.Value.ToString("dd/MM/yyyy") + ")."
                    + (DateScopeHint.Length > 0 ? " " + DateScopeHint : "");
            return "El " + day.ToString("dd/MM/yyyy") + " no se puede elegir. " + CalendarLimits.Available(FirstDate, DateMaximum) + ".";
        }
        public DateTime? DateValue
        {
            get { DateTime date; return DateTime.TryParseExact(Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ? date : (DateTime?)null; }
            set => Value = value?.ToFieldDate() ?? "";
        }
        public string CounterText => IsMultiline && MaxLength > 0 && Value.Length > 0 ? Value.Length + " / " + MaxLength : "";
        public bool HasCounter => CounterText.Length > 0;
        public string ComparableValue
        {
            get
            {
                decimal numeric;
                if (EmptyIsZero && string.IsNullOrWhiteSpace(Value)) return "0";
                if (InputMode == InputFilterMode.Decimal &&
                    (decimal.TryParse(Value.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out numeric) ||
                     decimal.TryParse(Value.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, Mx.Culture, out numeric)))
                    return numeric.ToString("G29", CultureInfo.InvariantCulture);
                return Value.Trim();
            }
        }
        private string value = "";
        public string Value
        {
            get => value;
            set
            {
                if (Set(ref this.value, value ?? ""))
                {
                    Notify(nameof(DateValue));
                    Notify(nameof(CounterText));
                    Notify(nameof(HasCounter));
                }
            }
        }
    }
    public sealed class Editor : Observable
    {
        public string Section { get; set; } = "TRAZAL / MI OBRA";
        public string Title { get; set; }
        public string Help { get; set; }
        private string summaryText = "";
        public string SummaryText { get => summaryText; set { if (Set(ref summaryText, value ?? "")) Notify(nameof(HasSummaryText)); } }
        public bool HasSummaryText => !string.IsNullOrEmpty(SummaryText);
        public bool ShowRequiredLegend { get; set; } = true;
        public string SaveLabel { get; set; } = "Guardar";
        public string SecondaryActionLabel { get; set; } = "";
        public bool SecondaryIsDanger { get; set; } = true;
        public Field PeriodStart => Fields.FirstOrDefault(field => field.Key == "start");
        public Field PeriodEnd => Fields.FirstOrDefault(field => field.Key == "end");
        public ObservableCollection<Field> Fields { get; } = new ObservableCollection<Field>();
        public ICommand Save { get; private set; }
        public ICommand Cancel { get; private set; }
        private ICommand secondaryAction;
        public ICommand SecondaryAction
        {
            get => secondaryAction;
            set { if (Set(ref secondaryAction, value)) Notify(nameof(HasSecondaryAction)); }
        }
        public bool HasSecondaryAction => SecondaryAction != null;
        private string error = "";
        private string serverError = "";
        private Action refreshValidation;
        public string Error { get => error; set { if (Set(ref error, value ?? "")) Notify(nameof(HasError)); } }
        public bool HasError => !string.IsNullOrEmpty(Error);
        private bool messageIsHint;
        /// <summary>El mensaje solo indica qué falta para guardar; no hay nada mal en lo escrito.</summary>
        public bool MessageIsHint { get => messageIsHint; private set => Set(ref messageIsHint, value); }
        public void SetServerError(string message) { MessageIsHint = false; serverError = message ?? ""; Error = serverError; }
        public void RefreshValidation() => refreshValidation?.Invoke();
        public string Value(string key) => Fields.Single(f => f.Key == key).Value.Trim();
        private bool settingPeriod;
        /// <summary>Cambia ambas fechas a la vez, por ejemplo al elegir otra obra.</summary>
        public void SetPeriod(DateTime start, DateTime end)
        {
            settingPeriod = true;
            try { PeriodStart.DateValue = start; PeriodEnd.DateValue = end; }
            finally { settingPeriod = false; }
            PeriodEnd.NotifyFirstDate();
        }
        // El término nunca queda antes del inicio: si el inicio lo rebasa, se mueve conservando la duración.
        private void LinkPeriod()
        {
            Field start = PeriodStart, end = PeriodEnd;
            if (start == null || end == null) return;
            end.StartField = start;
            var previous = start.DateValue;
            start.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(Field.DateValue)) return;
                var first = start.DateValue;
                var last = end.DateValue;
                if (!settingPeriod && last < first)
                {
                    var moved = previous <= last ? first.Value + (last.Value - previous.Value) : first.Value;
                    if (moved > end.DateMaximum && end.DateMaximum >= first) moved = end.DateMaximum.Value;
                    end.DateValue = moved;
                    Toast.Show("El término se movió al " + moved.ToString("dd/MM/yyyy") + " para que no quede antes del inicio. Puedes cambiarlo.");
                }
                previous = first;
                end.NotifyFirstDate();
            };
        }
        public void Configure(Action validate, Action save, Action cancel, bool editing)
        {
            LinkPeriod();
            var original = Fields.Select(f => f.IsVisible ? f.ComparableValue : "").ToArray();
            Func<bool> isUnchanged = () => editing && Fields.Select(f => f.IsVisible ? f.ComparableValue : "").SequenceEqual(original);
            var canSave = false;
            // Validar puede consultar la obra: se hace una vez por cambio y los botones solo leen el resultado.
            refreshValidation = () =>
            {
                var message = "";
                try { validate(); }
                catch (Exception ex) { message = ex.Message; }
                var unchanged = message == "" && isUnchanged();
                canSave = message == "" && !unchanged;
                MessageIsHint = unchanged && string.IsNullOrEmpty(serverError);
                Error = !string.IsNullOrEmpty(serverError) ? serverError
                    : unchanged ? "Modifica algún campo para habilitar «" + SaveLabel + "»." : message;
            };
            Save = new ActionCommand(
                _ => { try { validate(); save(); } catch (Exception ex) { SetServerError(ex.Message); } },
                _ => canSave);
            Cancel = new ActionCommand(_ => cancel());
            foreach (var f in Fields)
            {
                f.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(Field.Value) && args.PropertyName != nameof(Field.IsVisible)) return;
                    serverError = "";
                    refreshValidation();
                    CommandManager.InvalidateRequerySuggested();
                };
            }
            refreshValidation();
        }
        public Field Add(string key, string label, string value = "", string help = "", int max = 180, string[] choices = null, string placeholder = "", bool emptyIsZero = false, string detailHelp = "", bool isMultiline = false, InputFilterMode? inputMode = null)
        {
            var mode = inputMode ?? ((key == "vat" || key == "quantity" || key == "price" || key == "amount")
                ? InputFilterMode.Decimal
                : key == "phone" ? InputFilterMode.Phone : InputFilterMode.None);
            var field = new Field
            {
                Key = key,
                Label = label,
                Value = value,
                Help = help,
                DetailHelp = detailHelp,
                MaxLength = max,
                Choices = choices,
                Placeholder = !string.IsNullOrWhiteSpace(placeholder) ? placeholder :
                    choices != null ? "Selecciona una opción" :
                    mode == InputFilterMode.Decimal ? "Ej. 1250.50" :
                    mode == InputFilterMode.Integer ? "Ej. 12" : "",
                EmptyIsZero = emptyIsZero,
                InputMode = mode,
                IsMultiline = isMultiline && choices == null
            };
            Fields.Add(field);
            return field;
        }
    }
    public sealed class WorkCard
    {
        public Work Work { get; set; }
        public bool IsFrozen { get; set; }
        public string Title => Work.Title;
        public string Type => Work.Type;
        public string Scope => string.IsNullOrWhiteSpace(Work.Scope) ? "Alcance por definir" : Work.Scope;
        public string Period => Work.StartDate.ToString("dd MMM yyyy", Mx.Culture) + " – " + Work.EndDate.ToString("dd MMM yyyy", Mx.Culture);
        public string StatusBadge => IsFrozen ? "Programa fijo" : "Borrador";
        public string Amount => Mx.Money(Work.Subtotal);
        public string Count => Work.ConceptCount + (Work.ConceptCount == 1 ? " concepto" : " conceptos");
        public ICommand Open { get; set; }
    }
    public sealed class HomeViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly List<Work> works;
        private readonly List<WorkCard> cards;
        private readonly WorksPlace place;
        private List<WorkCard> found = new List<WorkCard>();
        // Solo las tarjetas de la página actual: con cientos de obras, dibujarlas todas haría lenta la pantalla.
        public List<WorkCard> Items { get; private set; } = new List<WorkCard>();
        public Pager Pager { get; }
        public string[] Types => new[] { WorksPlace.AllTypes }.Concat(Work.Types).ToArray();
        public string Search { get => place.Search; set { if (place.Search == value) return; place.Search = value ?? ""; Notify(nameof(Search)); Filter(true); } }
        public string Type { get => place.Type; set { if (value == null || place.Type == value) return; place.Type = value; Notify(nameof(Type)); Filter(true); } }
        public string Count => found.Count + (found.Count == 1 ? " obra" : " obras");
        public bool Empty => found.Count == 0;
        public bool NoWorks => works.Count == 0;
        public string EmptyTitle => works.Count == 0 ? "Tu próxima obra empieza aquí." : "No encontramos esa obra.";
        public string EmptyDescription => works.Count == 0 ? "Crea una obra y construye su presupuesto concepto por concepto, o impórtala completa desde tus archivos de Excel." : "Prueba con otro nombre, alcance o tipo de obra.";
        public string Total => Mx.Money(works.Sum(w => w.Subtotal));
        public string FilteredTotal => Mx.Money(found.Sum(i => i.Work.Subtotal));
        public string PortfolioSummary => found.Count + (found.Count == 1 ? " obra · " : " obras · ") + FilteredTotal + " sin IVA";
        public ICommand Create => shell.CreateWork;
        public ICommand Import => shell.ImportWork;
        public ICommand ExportAll => shell.ExportAllWorks;
        public ICommand ImportAll => shell.ImportAllWorks;
        public HomeViewModel(ShellViewModel shell, List<Work> works, HashSet<string> frozenWorkIds = null)
        {
            this.shell = shell;
            this.works = works;
            cards = works.Select(w => new WorkCard
            {
                Work = w,
                IsFrozen = frozenWorkIds != null && frozenWorkIds.Contains(w.Id),
                Open = new ActionCommand(_ => shell.OpenWork(w))
            }).ToList();
            place = shell.WorksPlace;
            Pager = new Pager(place.Size, place.Page, () =>
            {
                if (place.Size != Pager.Size) { place.Size = Pager.Size; shell.SaveWorksPerPage(place.Size); }
                ShowPage(false);
            });
            Filter(false);
        }
        private void ShowPage(bool first)
        {
            Items = Pager.Slice(found, first);
            place.Page = Pager.Page;
            Notify(nameof(Items));
        }
        private void Filter(bool first)
        {
            found = cards.Where(c => (Type == WorksPlace.AllTypes || c.Type == Type) && Mx.Contains(c.Work.Title + " " + c.Work.Type + " " + c.Work.Scope, Search)).ToList();
            ShowPage(first);
            Notify(nameof(Empty)); Notify(nameof(Count)); Notify(nameof(FilteredTotal)); Notify(nameof(PortfolioSummary)); Notify(nameof(EmptyTitle)); Notify(nameof(EmptyDescription));
        }
    }
    public sealed class WorkViewModel : IWorkPage
    {
        public Work CurrentWork => Work;
        public DateTime? CurrentCut => null;
        public Work Work { get; }
        public string Title => Work.Title;
        public string Type => Work.Type;
        public string Scope => string.IsNullOrWhiteSpace(Work.Scope) ? "Alcance por definir" : Work.Scope;
        public List<Concept> Concepts { get; }
        public BudgetTotal Totals { get; }
        public string Subtotal => Mx.Money(Totals.Subtotal);
        public string Tax => Totals.Tax.HasValue ? Mx.Money(Totals.Tax.Value) : "Por definir";
        public string Total => Totals.Total.HasValue ? Mx.Money(Totals.Total.Value) : "IVA pendiente";
        public string TaxLabel => Work.Vat.HasValue ? "IVA · " + Work.Vat.Value.ToString("0.##") + " %" : "IVA";
        public string PeriodDisplay => Mx.Period(Work.StartDate, Work.EndDate);
        public string BaselineBadge => Frozen ? "🔒 Programa fijado · editar pide confirmación" : "Borrador · catálogo editable";
        public string ConceptCountDisplay => Concepts.Count + (Concepts.Count == 1 ? " concepto registrado" : " conceptos registrados");
        public bool Empty => Concepts.Count == 0;
        public ICommand Expenses { get; }
        public ICommand CashFlow { get; }
        public ICommand Import { get; }
        public ICommand Program { get; }
        public ICommand Progress { get; }
        public ICommand Performance { get; }
        public bool Frozen { get; }
        public ICommand Add { get; }
        public ICommand Edit { get; }
        public ICommand EditConcept { get; }
        public ICommand ExportBudget { get; }
        public ICommand ExportWork { get; }
        public WorkViewModel(ShellViewModel shell, Work work, List<Concept> concepts, bool frozen = false)
        {
            Frozen = frozen;
            Work = work; Concepts = concepts; Totals = Budget.Calculate(concepts, work.Vat);
            Expenses = new ActionCommand(_ => shell.OpenExpenses(work));
            CashFlow = new ActionCommand(_ => shell.OpenFlujo(work));
            Import = new ActionCommand(_ => shell.OpenImport(work));
            Program = new ActionCommand(_ => shell.OpenProgram(work));
            Progress = new ActionCommand(_ => shell.OpenAvanceReal(work));
            Performance = new ActionCommand(_ => shell.OpenPerformance(work));
            Add = new ActionCommand(_ => shell.EditConcept(work, null));
            Edit = new ActionCommand(_ => shell.EditWork(work));
            ExportBudget = new ActionCommand(async _ => await shell.Export(ExportKind.Budget, work), _ => !Empty && !shell.IsBusy);
            ExportWork = new ActionCommand(async _ => await shell.Export(ExportKind.Work, work), _ => !shell.IsBusy);
            EditConcept = new ActionCommand(c => shell.EditConcept(work, (Concept)c));
        }
    }
    public sealed class ProfileViewModel
    {
        public Profile Profile { get; set; }
        public Editor Editor { get; set; }
    }
    public sealed partial class ShellViewModel : Observable, IDisposable
    {
        private readonly LocalStore store;
        private Profile profile;
        private object page;
        private Editor dialog;
        private string theme, status = "", location = "Mis obras";
        private bool busyValue;
        private bool busy
        {
            get => busyValue;
            set { if (busyValue == value) return; busyValue = value; Notify(nameof(IsBusy)); CommandManager.InvalidateRequerySuggested(); }
        }
        public object Page
        {
            get => page;
            private set
            {
                if (ReferenceEquals(page, value)) return;
                if (statusIsOld && !busy && page?.GetType() != value?.GetType()) Status = "";
                (page as IDisposable)?.Dispose();
                Set(ref page, value);
                Notify(nameof(IsWorksSection));
                Notify(nameof(IsProfileSection));
                Notify(nameof(IsBudgetSection));
                Notify(nameof(IsProgramaSection));
                Notify(nameof(IsAvanceRealSection));
                Notify(nameof(IsPerformanceSection));
                Notify(nameof(IsFlujoRealSection));
                Notify(nameof(IsSyncSection));
                Notify(nameof(IsAccountSection));
            }
        }
        public bool IsWorksSection => Page is LocalWorkCopyViewModel || Page is HomeViewModel || Page is WorkViewModel || Page is ExpensesViewModel || Page is ImportViewModel || Page is WorkPackageViewModel || Page is WorkImportViewModel import && import.Target == ImportTarget.NewWork;
        public bool IsProfileSection => Page is ProfileViewModel;
        public Editor Dialog { get => dialog; private set { Set(ref dialog, value); Notify(nameof(DialogOpen)); } }
        public bool DialogOpen => Dialog != null;
        public string Welcome => string.IsNullOrWhiteSpace(profile.FirstName) ? "Bienvenido" : "Bienvenido, " + profile.FirstName;
        public string Initials => profile.Initials;
        public string Location { get => location; private set => Set(ref location, value); }
        // Un aviso pertenece a la acción que lo produjo: al pasar después a otra sección ya no aplica.
        private bool statusIsOld;
        public string Status
        {
            get => status;
            private set
            {
                Set(ref status, value);
                statusIsOld = false;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => { if (status == value) statusIsOld = true; }));
            }
        }
        public string[] Themes => new[] { "Sistema", "Claro", "Oscuro" };
        public string ThemeName { get => theme; set { if (!Themes.Contains(value)) return; if (Set(ref theme, value)) { Theme.Apply(value); Safe(() => store.SaveSetting("theme", value)); } } }
        public string[] DisplayModes => DisplayMode.Options;
        public string DisplayModeName
        {
            get => DisplayMode.Current;
            set
            {
                if (!DisplayMode.Options.Contains(value) || DisplayMode.Current == value) return;
                Safe(() => DisplayMode.Change(value));
                Notify(nameof(DisplayModeName));
                Notify(nameof(DisplayModeNote));
            }
        }
        public string DisplayModeNote => DisplayMode.IsLight
            ? "En uso: ligero. Gasta menos memoria y no depende de la tarjeta gráfica."
            : "En uso: completo, con aceleración gráfica y sombras.";
        public ICommand Home { get; }
        public ICommand ShowProfile { get; }
        public ICommand CreateWork { get; }
        public ICommand Backup { get; }
        public static string Money(decimal value) => Mx.Money(value);
        public ShellViewModel(LocalStore store)
        {
            this.store = store; profile = store.GetProfile(); theme = store.GetSetting("theme", "Sistema");
            Home = new ActionCommand(_ => Safe(OpenHome));
            ShowProfile = new ActionCommand(_ => Safe(OpenProfile));
            ShowSync = new ActionCommand(_ => Safe(OpenSync));
            ShowAccount = new ActionCommand(_ => Safe(OpenAccount), _ => !busy && !DialogOpen);
            CreateWork = new ActionCommand(_ => EditWork(null));
            Backup = new ActionCommand(async _ => await SaveBackup(), _ => !busy);
            ManageBackups = new ActionCommand(_ => OpenBackupOptions(), _ => !busy && !DialogOpen);
            RestoreBackup = new ActionCommand(async _ => await ChooseRestore(), _ => !busy && !DialogOpen);
            ConfigureImport();
            ConfigurePackages();
            ConfigureBudget();
            ConfigurePrograma();
            ConfigureAvanceReal();
            ConfigureFlujoEfectivo();
            ConfigurePerformance();
            OpenHome();
        }
        private void Safe(Action action) { try { action(); } catch (Exception ex) { Status = "No se completó la operación: " + ex.Message; } }
        public void OpenHome()
        {
            var works = store.GetWorks();
            Page = new HomeViewModel(this, works, store.GetFrozenWorkIds());
            Location = "Mis obras";
        }
        public void OpenWork(Work w) { Safe(() =>
        {
            var data = store.ReadWorkData(w.Id, WorkParts.Concepts);
            Page = new WorkViewModel(this, data.Work ?? w, data.Concepts, data.Frozen);
            Location = "Mi obra / Presupuesto";
        }); }
        internal bool CanDeleteWork(string workId) => store.CanDeleteWork(workId);
        public void DeleteWork(Work work)
        {
            if (!store.CanDeleteWork(work.Id))
            {
                var blockedMessage = "No se puede eliminar: esta obra ya tiene copia en la nube o está por enviarse, y Trazal todavía no puede borrar esa copia.";
                Status = blockedMessage;
                Dialog?.SetServerError(blockedMessage);
                return;
            }

            var confirmation = "Eliminar «" + work.Title + "»";
            var e = new Editor
            {
                Section = "TRAZAL / ELIMINAR OBRA",
                Title = "Eliminar proyecto",
                SaveLabel = "Eliminar proyecto",
                SummaryText = "Se eliminarán permanentemente de este equipo la obra «" + work.Title + "» y sus conceptos, programa, avances y gastos.",
                Help = "Esta acción elimina solo la copia local y no se puede deshacer."
            };
            e.Add("confirm", "Confirmación *", choices: new[] { confirmation }, placeholder: "Selecciona la obra para confirmar");
            e.Configure(
                () =>
                {
                    if (e.Value("confirm") != confirmation)
                        throw new ArgumentException("Selecciona la confirmación para poder eliminar el proyecto.");
                },
                () =>
                {
                    store.DeleteWork(work.Id);
                    Dialog = null;
                    OpenHome();
                    Status = "Obra eliminada de este equipo.";
                },
                () => Dialog = null,
                false);
            Dialog = e;
        }
        private static decimal Parse(string value, string label)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Indica " + label + " para continuar.");
            var trimmed = value.Trim();
            if (trimmed.Contains(",") || trimmed.IndexOfAny(new[] { 'e', 'E', ' ', '\t' }) >= 0)
                throw new ArgumentException("Revisa " + label + ": usa punto decimal, sin comas ni espacios.");
            decimal result;
            if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
                throw new ArgumentException("Revisa " + label + ": escribe un número válido con punto decimal.");
            return result;
        }
        public void EditWork(Work existing, Action<Work> afterSave = null) => Safe(() => OpenWorkEditor(existing, afterSave));

        internal static void AddWorkFields(Editor e, Work existing)
        {
            e.Add("title", "Título de la obra *", existing?.Title ?? "", max: 180, placeholder: "Ej. Rehabilitación de pavimentación sector norte");
            e.Add("type", "Tipo de obra *", existing?.Type ?? "", choices: Work.Types, placeholder: "Selecciona un tipo de obra");
            e.Add("start", "Inicio de la obra *", (existing?.StartDate ?? DateTime.Today).ToFieldDate());
            e.Add("end", "Término de la obra *", (existing?.EndDate ?? DateTime.Today).ToFieldDate());
            e.Add("scope", "Dimensiones / alcance (opcional)", existing?.Scope ?? "", max: 240, placeholder: "Ej. 450 m² de concreto hidráulico y guarniciones", isMultiline: true);
            e.Add("vat", "IVA de la obra (%) · opcional", existing?.Vat?.ToString("0.##########", CultureInfo.InvariantCulture) ?? "",
                help: "0 a 100 % · Vacío: IVA pendiente.",
                max: 8,
                placeholder: "Ej. 16 (vacío = por definir)",
                detailHelp: "Si aún no defines la tasa de IVA de esta obra, déjalo vacío y el presupuesto mostrará «IVA pendiente». Escribe 0 si la obra está exenta de IVA.");
        }

        internal static Work ReadWork(Editor e, Work existing)
        {
            if (string.IsNullOrWhiteSpace(e.Value("title")))
                throw new ArgumentException("Escribe el título de la obra para continuar.");
            var w = new Work
            {
                Id = existing?.Id ?? Guid.NewGuid().ToString("N"),
                Title = e.Value("title"),
                Type = e.Value("type"),
                StartDate = ReadDate(e, "start"),
                EndDate = ReadDate(e, "end"),
                Scope = e.Value("scope"),
                Vat = e.Value("vat") == "" ? (decimal?)null : Parse(e.Value("vat"), "el IVA"),
                CreatedAt = existing?.CreatedAt ?? DateTime.UtcNow
            };
            w.Validate();
            return w;
        }

        private void OpenWorkEditor(Work existing, Action<Work> afterSave)
        {
            var existingConcepts = existing == null ? new List<Concept>() : store.GetConcepts(existing.Id);
            DateTime? minConceptStart = existingConcepts.Count > 0 ? (DateTime?)existingConcepts.Min(c => c.PlannedStartDate.Date) : null;
            DateTime? maxConceptEnd = existingConcepts.Count > 0 ? (DateTime?)existingConcepts.Max(c => c.PlannedEndDate.Date) : null;

            var e = new Editor
            {
                Title = existing == null ? "Crear una obra" : "Editar obra",
                Help = "Título, tipo y rango de fechas son obligatorios. Si ajustas las fechas de la obra, los conceptos y su programa fuera de rango se reacomodan automáticamente." +
                    (existing == null ? "" : " Eliminar proyecto borra solo la copia local y requiere confirmación; las obras sincronizadas o pendientes no se pueden borrar.")
            };
            AddWorkFields(e, existing);
            if (minConceptStart.HasValue)
                e.PeriodEnd.Help = "Conceptos actuales: " + minConceptStart.Value.ToString("dd/MM/yyyy") + " – " + maxConceptEnd.Value.ToString("dd/MM/yyyy") + ".";
            Func<Work> read = () => ReadWork(e, existing);
            e.Configure(() => read(), () =>
            {
                var w = read();
                Action<ProgramEdit> commit = edit =>
                {
                    store.SaveWork(w, edit);
                    if (existing == null) WorksPlace.Reset();
                    Dialog = null;
                    if (afterSave != null) afterSave(w); else OpenWork(w);
                    Status = existing == null ? "Obra creada y guardada en este equipo."
                        : edit == null ? "Datos de la obra guardados y programa actualizado."
                        : "Fechas de la obra y programa fijado actualizados. El cambio quedó en el historial.";
                };
                // El título, el alcance y el IVA no forman parte del programa; las fechas sí.
                if (existing != null && (existing.StartDate.Date != w.StartDate.Date || existing.EndDate.Date != w.EndDate.Date))
                    ConfirmProgramEdit(existing, commit);
                else commit(null);
            }, () => Dialog = null, existing != null);
            if (existing != null)
            {
                e.SecondaryActionLabel = "Eliminar proyecto";
                e.SecondaryAction = new ActionCommand(_ => DeleteWork(existing));
            }
            else
            {
                e.SecondaryActionLabel = "Importar desde Excel";
                e.SecondaryIsDanger = false;
                e.SecondaryAction = new ActionCommand(_ => { Dialog = null; OpenWorkImport(); });
            }
            Dialog = e;
        }
        public void DeleteConcept(Work work, Concept concept, Action<Work> afterDelete = null, ProgramEdit edit = null)
        {
            if (work == null || concept == null) return;
            var e = new Editor
            {
                Section = "TRAZAL / PRESUPUESTO",
                Title = "Eliminar concepto",
                SaveLabel = "Eliminar concepto",
                SummaryText = concept.Code + " · " + concept.Description,
                Help = "Se eliminarán el concepto, su programa diario y cualquier avance registrado para este concepto en esta obra."
            };
            e.Configure(() => { }, () =>
            {
                Action<ProgramEdit> commit = confirmed =>
                {
                    store.DeleteConcept(work.Id, concept.Id, confirmed);
                    Dialog = null;
                    afterDelete?.Invoke(work);
                    Status = "Concepto eliminado. Presupuesto y programa actualizados." + (confirmed == null ? "" : " El cambio quedó en el historial.");
                };
                if (edit == null) ConfirmProgramEdit(work, commit); else commit(edit);
            }, () => Dialog = null, false);
            Dialog = e;
        }
        public void EditConcept(Work work, Concept existing)
            => EditConcept(work, existing, null);

        public void EditConcept(Work work, Concept existing, Action afterSave)
            => OpenConceptModal(work, existing, allowWorkSwitch: false, afterSave: _ =>
            {
                if (afterSave == null) OpenWork(work);
                else afterSave();
            });

        internal void OpenConceptModal(Work initialWork, Concept existing, bool allowWorkSwitch, Action<Work> afterSave)
        {
            // Con la obra ya definida se pregunta antes de abrir; si se elige dentro del formulario, al guardar.
            if (initialWork != null && !allowWorkSwitch)
                ConfirmProgramEdit(initialWork, edit => OpenConceptModal(initialWork, existing, false, afterSave, edit));
            else OpenConceptModal(initialWork, existing, allowWorkSwitch, afterSave, null);
        }

        private void OpenConceptModal(Work initialWork, Concept existing, bool allowWorkSwitch, Action<Work> afterSave, ProgramEdit edit)
        {
            var works = store.GetWorks();
            if (initialWork == null && works.Count == 0)
            {
                Status = "Crea al menos una obra antes de agregar conceptos al presupuesto.";
                return;
            }
            var targetWork = initialWork != null
                ? (works.FirstOrDefault(w => w.Id == initialWork.Id) ?? initialWork)
                : works[0];

            if (existing == null && !allowWorkSwitch && store.GetConcepts(targetWork.Id).Count >= 2000)
            {
                Status = "Esta obra ya alcanzó el límite máximo de 2,000 conceptos.";
                return;
            }

            var labels = WorkLabels.For(works);
            var workByLabel = works.ToDictionary(w => labels[w.Id], StringComparer.Ordinal);

            var e = new Editor
            {
                Section = "TRAZAL / PRESUPUESTO",
                Title = existing == null ? "Agregar concepto" : "Editar concepto",
                Help = "El precio unitario se captura sin IVA y las fechas planeadas deben quedar dentro del rango de la obra (" + targetWork.StartDate.ToString("dd/MM/yyyy") + " – " + targetWork.EndDate.ToString("dd/MM/yyyy") + ")."
            };

            Field obraField = null;
            if (existing == null && allowWorkSwitch && works.Count > 1)
                obraField = e.Add("obra", "Obra *", labels[targetWork.Id], choices: workByLabel.Keys.ToArray(), placeholder: "Selecciona una obra");

            e.Add("code", "Clave *", existing?.Code ?? "", help: "Única dentro de esta obra.", max: 40, placeholder: "Ej. PRE-001");
            e.Add("description", "Trabajo a realizar / descripción *", existing?.Description ?? "", max: 500, placeholder: "Describe el trabajo, materiales y alcances...", isMultiline: true);
            e.Add("unit", "Unidad *", existing?.Unit ?? "", max: 30, placeholder: "Ej. m², m³, ml, pza, kg, lote");
            var qtyField = e.Add("quantity", "Cantidad *", existing?.Quantity.ToString("0.####", CultureInfo.InvariantCulture) ?? "", help: "Mayor a 0 · hasta 4 decimales.", max: 20, placeholder: "Ej. 100");
            var priceField = e.Add("price", "Precio unitario sin IVA (MXN) *", existing?.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture) ?? "",
                help: "Sin IVA · hasta 4 decimales (puede ser 0).",
                max: 20,
                placeholder: "Ej. 250.00",
                detailHelp: "Captura el precio unitario antes de IVA usando punto decimal (hasta 4 decimales). El importe del concepto (Cantidad × Precio) se redondea a centavos.");
            var startField = e.Add("start", "Inicio planeado *", (existing?.PlannedStartDate ?? targetWork.StartDate).ToFieldDate());
            var endField = e.Add("end", "Término planeado *", (existing?.PlannedEndDate ?? targetWork.EndDate).ToFieldDate());
            foreach (var field in new[] { startField, endField })
            {
                field.DateScope = "de la obra";
                field.DateScopeHint = "Para usar más días, amplía sus fechas en «Editar obra».";
            }

            Action<Work> applyWorkBounds = w =>
            {
                startField.DateMinimum = w.StartDate;
                startField.DateMaximum = w.EndDate;
                endField.DateMinimum = w.StartDate;
                endField.DateMaximum = w.EndDate;
                endField.Help = w.StartDate.Date == w.EndDate.Date
                    ? "La obra dura un solo día (" + w.StartDate.ToString("dd/MM/yyyy") + "). Para usar más días, amplía sus fechas en «Editar obra»."
                    : "Periodo de la obra: " + w.StartDate.ToString("dd/MM/yyyy") + " – " + w.EndDate.ToString("dd/MM/yyyy") + ".";
            };
            applyWorkBounds(targetWork);

            Func<Work> getWork = () =>
            {
                if (obraField != null && workByLabel.TryGetValue(e.Value("obra"), out var chosen))
                    return chosen;
                return targetWork;
            };

            if (obraField != null)
            {
                obraField.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(Field.Value)) return;
                    var w = getWork();
                    applyWorkBounds(w);
                    e.SetPeriod(w.StartDate, w.EndDate);
                };
            }

            Action updateCalculatedAmount = () =>
            {
                decimal q, p;
                if (decimal.TryParse(qtyField.Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out q) && q > 0 &&
                    decimal.TryParse(priceField.Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out p) && p >= 0)
                    priceField.Help = "Sin IVA · Importe calculado: " + Money(Budget.Round(q * p));
                else
                    priceField.Help = "Sin IVA · hasta 4 decimales (puede ser 0).";
            };
            qtyField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateCalculatedAmount(); };
            priceField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateCalculatedAmount(); };
            updateCalculatedAmount();

            // Claves y avance de la obra elegida: se leen al abrir y al cambiar de obra, no en cada tecla. Guardar vuelve a comprobarlos en la base.
            string loadedWorkId = null;
            var conceptCount = 0;
            HashSet<string> usedCodes = null;
            decimal? maxProgress = null;
            Action<Work> loadRules = w =>
            {
                if (loadedWorkId == w.Id) return;
                var data = store.ReadWorkData(w.Id, WorkParts.Concepts | (existing == null ? WorkParts.None : WorkParts.Progress));
                conceptCount = data.Concepts.Count;
                usedCodes = new HashSet<string>(data.Concepts.Where(item => item.Id != existing?.Id).Select(item => item.Code.Trim()), StringComparer.OrdinalIgnoreCase);
                maxProgress = data.Progress.Where(p => p.ConceptId == existing?.Id).Max(p => (decimal?)p.Quantity);
                loadedWorkId = w.Id;
            };

            Func<Concept> read = () =>
            {
                var w = getWork();
                loadRules(w);
                if (existing == null && conceptCount >= 2000)
                    throw new ArgumentException("No se pueden registrar más de 2,000 conceptos en esta obra.");

                var code = e.Value("code").Trim();
                if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException("Escribe la clave del concepto para continuar.");
                if (usedCodes.Contains(code))
                    throw new ArgumentException("La clave «" + code + "» ya existe en esta obra.");
                if (string.IsNullOrWhiteSpace(e.Value("description"))) throw new ArgumentException("Escribe la descripción del concepto para continuar.");
                if (string.IsNullOrWhiteSpace(e.Value("unit"))) throw new ArgumentException("Indica la unidad de medida (ej. m², ml, pza).");

                var c = new Concept
                {
                    Id = existing?.Id ?? Guid.NewGuid().ToString("N"),
                    WorkId = w.Id,
                    Code = code,
                    Description = e.Value("description").Trim(),
                    Unit = e.Value("unit").Trim(),
                    Quantity = Parse(e.Value("quantity"), "la cantidad"),
                    UnitPrice = Parse(e.Value("price"), "el precio unitario"),
                    PlannedStartDate = ReadDate(e, "start"),
                    PlannedEndDate = ReadDate(e, "end")
                };
                c.Validate();
                Rules.ValidateConceptRange(w, c);
                Scheduling.ValidateAgainstProgress(c, maxProgress);
                return c;
            };
            e.Configure(() => read(), () =>
            {
                var saved = read();
                var w = getWork();
                Action<ProgramEdit> commit = confirmed =>
                {
                    store.SaveConcept(saved, confirmed);
                    Dialog = null;
                    afterSave?.Invoke(w);
                    Status = (existing == null ? "Concepto guardado. Presupuesto actualizado." : "Concepto actualizado y programa reacomodado.")
                        + (confirmed == null ? "" : " El cambio quedó en el historial.");
                };
                if (edit == null) ConfirmProgramEdit(w, commit); else commit(edit);
            }, () => Dialog = null, existing != null);
            if (existing != null)
            {
                e.SecondaryActionLabel = "Eliminar concepto";
                e.SecondaryAction = new ActionCommand(_ => DeleteConcept(targetWork, existing, afterSave, edit));
            }
            Dialog = e;
        }
        public void OpenExpenses(Work work) => Safe(() =>
        {
            var data = store.ReadWorkData(work.Id, WorkParts.Concepts | WorkParts.Expenses);
            Page = new ExpensesViewModel(this, data.Work ?? work, data.Expenses, data.Concepts.Sum(c => c.Amount));
            Location = "Mi obra / Gastos";
        });
        public void EditExpense(Work work, Expense existing) => EditExpense(work, existing, () => OpenExpenses(work));

        public void EditExpense(Work work, Expense existing, Action refresh, DateTime? defaultDate = null)
            => EditMovement(work, existing, false, refresh, defaultDate);

        public void EditIncome(Work work, Income existing, Action refresh, DateTime? defaultDate = null)
            => EditMovement(work, existing, true, refresh, defaultDate);

        private void EditMovement(Work work, Movement existing, bool income, Action refresh, DateTime? defaultDate = null)
        {
            var expense = existing as Expense;
            var e = new Editor
            {
                Section = income ? "TRAZAL / FLUJO DE EFECTIVO" : "TRAZAL / GASTOS DE OBRA",
                Title = income ? (existing == null ? "Registrar ingreso" : "Editar ingreso") : existing == null ? "Registrar gasto" : "Editar gasto",
                Help = income ? "Indica el cobro recibido sin IVA. En estimaciones descuenta el anticipo amortizado. No se modifica el avance." : "Gastos independientes del presupuesto. Captura el importe sin IVA y su tasa por separado; 0 si no corresponde. Estos registros no modifican los conceptos ni el avance."
            };
            e.Add("date", "Fecha *", (existing?.Date ?? defaultDate ?? DateTime.Today).ToFieldDate(), max: 10);
            Func<string> selectedCategory;
            if (income)
            {
                e.Add("category", "Tipo de cobro *", existing?.Category ?? "", choices: Income.Categories);
                selectedCategory = () => e.Value("category");
            }
            else
            {
                var group = e.Add("group", "Clasificación del gasto *", expense?.Group ?? "", choices: Expense.Classifications,
                    help: "Selecciona la clasificación para ver los rubros disponibles.",
                    detailHelp: "Costo directo incluye materiales, mano de obra, maquinaria, equipo y subcontratos. Para gastos indirectos elige oficina central o de campo. Usa Por clasificar solo si todavía no conoces el destino.");
                var category = e.Add("category", "Rubro *", expense?.BaseRubric ?? "",
                    choices: Expense.RubricsFor(group.Value), placeholder: "Selecciona un rubro");
                var bond = e.Add("bond", "Tipo de seguro o fianza *", expense?.BondType ?? "",
                    choices: Expense.BondTypes, placeholder: "Selecciona el tipo de seguro o fianza",
                    help: "Distingue fianzas de anticipo, cumplimiento, endosos/vicios ocultos o penalizaciones por incumplimiento.");

                Action syncBondVisibility = () =>
                {
                    bool needsBond = (group.Value == Expense.CentralCost || group.Value == Expense.FieldCost) && category.Value == Expense.BondsRubric;
                    bond.IsVisible = needsBond;
                    if (!needsBond && !string.IsNullOrEmpty(bond.Value))
                        bond.Value = "";
                };
                syncBondVisibility();

                group.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(Field.Value)) return;
                    category.Value = "";
                    category.Choices = Expense.RubricsFor(group.Value);
                    syncBondVisibility();
                };
                category.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(Field.Value)) return;
                    syncBondVisibility();
                };
                selectedCategory = () => Expense.ComposeCategory(group.Value, category.Value, bond.Value);
            }
            e.Add("description", income ? "Descripción y referencia del cobro *" : "Descripción del gasto *", existing?.Description ?? "", max: 500, placeholder: income ? "Ej. Estimación 02, transferencia" : "Ej. Compra de cemento gris, factura F-104", isMultiline: true);
            var amountField = e.Add("amount", "Importe sin IVA (MXN) *", existing?.Amount.ToString("0.00", CultureInfo.InvariantCulture) ?? "",
                help: "Mayor a 0 · hasta 2 decimales.",
                max: 18,
                placeholder: "Ej. 1500.00");
            var vatField = e.Add("vat", "IVA (%) · opcional", existing?.Vat.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                help: "Vacío se guarda como 0 % · hasta 2 decimales.",
                max: 8,
                placeholder: "0 (vacío = 0 % sin IVA)",
                emptyIsZero: true,
                detailHelp: "En movimientos individuales, dejar este campo vacío equivale a 0 % (sin IVA adicional). Admite valores entre 0 y 100 % con hasta 2 decimales.");

            Action updateCalculatedExpense = () =>
            {
                decimal amt, v = 0m;
                bool vatOk = string.IsNullOrWhiteSpace(vatField.Value) || decimal.TryParse(vatField.Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v);
                if (vatOk && v >= 0 && v <= 100 && decimal.TryParse(amountField.Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amt) && amt > 0)
                {
                    var tax = Budget.Round(amt * v / 100m);
                    vatField.Help = "IVA: " + Money(tax) + " · Total con IVA: " + Money(amt + tax);
                }
                else
                {
                    vatField.Help = "Vacío se guarda como 0 % · hasta 2 decimales.";
                }
            };
            amountField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateCalculatedExpense(); };
            vatField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateCalculatedExpense(); };
            updateCalculatedExpense();

            Func<Movement> read = () =>
            {
                DateTime date;
                if (!DateTime.TryParseExact(e.Value("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw new ArgumentException("Selecciona una fecha válida para el movimiento.");
                var category = selectedCategory();
                if (string.IsNullOrWhiteSpace(e.Value("description")))
                    throw new ArgumentException("Escribe la descripción del movimiento para continuar.");
                Movement movement = income ? (Movement)new Income() : new Expense();
                if (existing != null) movement.Id = existing.Id;
                movement.WorkId = work.Id;
                movement.Date = date;
                movement.Category = category;
                movement.Description = e.Value("description");
                movement.Amount = Parse(e.Value("amount"), "el importe sin IVA");
                movement.Vat = e.Value("vat") == "" ? 0 : Parse(e.Value("vat"), "el IVA");
                movement.Validate();
                return movement;
            };
            e.Configure(() => read(), () =>
            {
                var entry = read();
                if (entry is Income receipt) store.SaveIncome(receipt);
                else store.SaveExpense((Expense)entry);
                Dialog = null;
                refresh();
                Status = income ? "Ingreso guardado en esta obra." : "Gasto guardado en esta obra.";
            }, () => Dialog = null, existing != null);
            Dialog = e;
        }
        private void OpenProfile()
        {
            var e = new Editor { Title = "Datos personales", SaveLabel = "Guardar cambios" };
            e.Add("first", "Nombre *", profile.FirstName, max: 80, placeholder: "Ej. Alejandro");
            e.Add("last", "Apellido", profile.LastName, max: 100, placeholder: "Ej. Hernández");
            e.Add("company", "Empresa", profile.Company, max: 140, placeholder: "Ej. Constructora del Bajío S.A. de C.V.");
            e.Add("email", "Correo electrónico", profile.Email, help: "Opcional · solo se guarda en este equipo.", max: 180, placeholder: "Ej. nombre@empresa.com");
            e.Add("phone", "Teléfono", profile.Phone, help: "Opcional · números y signos (+ - paréntesis).", max: 30, placeholder: "Ej. +52 477 123 4567");
            Func<Profile> read = () =>
            {
                if (string.IsNullOrWhiteSpace(e.Value("first")))
                    throw new ArgumentException("Escribe tu nombre para guardar el perfil.");
                var p = new Profile { FirstName = e.Value("first"), LastName = e.Value("last"), Company = e.Value("company"), Email = e.Value("email"), Phone = e.Value("phone") };
                p.Validate();
                return p;
            };
            e.Configure(() => read(), () => { var p = read(); store.SaveProfile(p); profile = p; Notify(nameof(Welcome)); Notify(nameof(Initials)); OpenProfile(); Status = "Perfil guardado en este equipo."; }, OpenHome, true);
            Page = new ProfileViewModel { Profile = profile, Editor = e }; Location = "Mi perfil";
        }
        private async Task SaveBackup()
        {
            var picker = new SaveFileDialog { Title = "Guardar respaldo de Trazal", Filter = "Respaldo Trazal (*.trazal)|*.trazal", FileName = "Trazal-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".trazal", OverwritePrompt = true };
            if (picker.ShowDialog() != true) return;
            busy = true; CommandManager.InvalidateRequerySuggested(); Status = "Preparando respaldo…";
            try { await Task.Run(() => store.Backup(picker.FileName)); Status = "Respaldo completo y verificado. Incluye obras y perfil local."; }
            catch (Exception ex) { Status = "No se pudo guardar el respaldo: " + ex.Message; }
            finally { busy = false; CommandManager.InvalidateRequerySuggested(); }
        }
    }
}
