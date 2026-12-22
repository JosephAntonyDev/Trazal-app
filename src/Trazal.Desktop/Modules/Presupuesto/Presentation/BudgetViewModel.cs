using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop.Modules.Presupuesto.Presentation
{
    public sealed class BudgetConcept : ITimelineRow
    {
        public Concept Concept { get; set; }
        public Work Work { get; set; }
        public HashSet<DateTime> RecordedProgressDates { get; set; } = new HashSet<DateTime>();
        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Quantity => Mx.Quantity(Concept.Quantity);
        public string Unit => Concept.Unit;
        public string QuantityDisplay => Quantity + " " + Unit;
        public decimal WorkSubtotal { get; set; }
        /// <summary>Cuánto pesa el concepto en el presupuesto de su obra.</summary>
        public string Share => WorkSubtotal <= 0 ? "" : (Concept.Amount / WorkSubtotal * 100m).ToString("0.##", Mx.Culture) + " % de la obra";
        public string Duration => Mx.Days(Concept.PlannedStartDate, Concept.PlannedEndDate);
        public string UnitPrice => Concept.UnitPrice == Math.Round(Concept.UnitPrice, 2)
            ? Concept.UnitPrice.ToString("C2", Mx.Culture)
            : Concept.UnitPrice.ToString("C4", Mx.Culture);
        public string Amount => Mx.Money(Concept.Amount);
        public string PlannedPeriod => Mx.Period(Concept.PlannedStartDate, Concept.PlannedEndDate);
        public string WorkTitle => Work.Title;
        public ICommand Edit { get; set; }

        public TimelineCellState TimelineState(DateTime date)
        {
            if (Work == null || date.Date < Work.StartDate.Date || date.Date > Work.EndDate.Date)
                return TimelineCellState.OutsideWork;
            return RecordedProgressDates.Contains(date.Date) ? TimelineCellState.ProgressRecorded : TimelineCellState.NoProgress;
        }

        public string TimelineText(DateTime date) => "";
        public string TimelineDescription(DateTime date)
        {
            var label = Mx.Day(date) + " · ";
            switch (TimelineState(date))
            {
                case TimelineCellState.NoProgress: return label + "sin avance registrado";
                case TimelineCellState.ProgressRecorded: return label + "avance registrado";
                default: return label + "fuera del periodo de la obra";
            }
        }
    }

    public sealed class BudgetWorkOption
    {
        public string WorkId => Work?.Id;
        public Work Work { get; set; }
        public string Label { get; set; }
        public override string ToString() => Label;
    }

    public sealed class BudgetViewModel : Observable, IWorkPage
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;
        private string search = "";
        private BudgetWorkOption selectedWorkOption;
        private List<BudgetConcept> allItems = new List<BudgetConcept>();
        private string timelineMessage = "";
        private bool showTimeline;

        public List<BudgetConcept> Items { get; private set; } = new List<BudgetConcept>();
        public List<TimelineDay> TimelineDays { get; private set; } = new List<TimelineDay>();
        public List<BudgetWorkOption> WorkOptions { get; private set; } = new List<BudgetWorkOption>();
        public Work SelectedWork => selectedWorkOption?.Work;
        public Work CurrentWork => SelectedWork;
        public DateTime? CurrentCut => null;
        public bool CanImport => SelectedWork != null;

        public BudgetWorkOption SelectedWorkOption
        {
            get => selectedWorkOption;
            set
            {
                if (value == null || ReferenceEquals(selectedWorkOption, value) || selectedWorkOption?.WorkId == value.WorkId) return;
                selectedWorkOption = value;
                Notify(nameof(SelectedWorkOption));
                Notify(nameof(SelectedWork));
                Notify(nameof(CanImport));
                RebuildTimelineDays();
                Filter();
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public string Search { get => search; set { if (Set(ref search, value ?? "")) Filter(); } }
        public string Count => Items.Count + (Items.Count == 1 ? " concepto" : " conceptos");
        public bool Empty => Items.Count == 0;
        public bool HasSearch => !string.IsNullOrWhiteSpace(search);
        public string EmptyTitle => HasSearch ? "No encontramos ese concepto." : "Sin conceptos en el presupuesto.";
        public string EmptyDescription => HasSearch ? "Prueba con otra clave o descripción, o revisa la obra elegida." : "Agrega conceptos con cantidad, unidad y precio unitario.";
        public bool CanAddFirst => Empty && !HasSearch;
        public string TotalTitle => HasSearch ? "Importe de la búsqueda, sin IVA" : SelectedWork == null ? "Presupuesto de todas las obras, sin IVA" : "Presupuesto de la obra, sin IVA";
        public string TaxSummary
        {
            get
            {
                var works = Items.GroupBy(item => item.Work).ToList();
                if (works.Count == 0) return "";
                var pending = works.Count(work => !work.Key.Vat.HasValue);
                if (pending > 0) return works.Count == 1 ? "IVA por definir en «Editar obra»" : "IVA por definir en " + pending + (pending == 1 ? " obra" : " obras");
                var tax = works.Sum(work => Budget.Round(work.Sum(item => item.Concept.Amount) * work.Key.Vat.Value / 100m));
                return "IVA " + Mx.Money(tax) + " · Total " + Mx.Money(Items.Sum(item => item.Concept.Amount) + tax);
            }
        }
        public bool ShowTimeline
        {
            get => showTimeline;
            set
            {
                if (Set(ref showTimeline, value))
                    Notify(nameof(ShowTimelineUnavailable));
            }
        }
        public bool CalendarUnavailable => Items.Count > 0 && TimelineDays.Count == 0;
        public bool ShowTimelineUnavailable => ShowTimeline && CalendarUnavailable;
        public string TimelineMessage { get => timelineMessage; private set => Set(ref timelineMessage, value); }
        public string TotalImporte => Mx.Money(Items.Sum(c => c.Concept.Amount));
        public ICommand Add { get; }
        public ICommand Import { get; }
        public ICommand Export { get; }

        public BudgetViewModel(ShellViewModel shell, LocalStore store)
        {
            this.shell = shell;
            this.store = store;
            Add = new ActionCommand(_ => shell.BudgetAddConcept(this));
            Import = new ActionCommand(_ => { if (SelectedWork != null) shell.OpenImport(SelectedWork); }, _ => CanImport);
            Export = new ActionCommand(async _ => await shell.Export(ExportKind.Budget, SelectedWork), _ => allItems.Count > 0 && !shell.IsBusy);
            Reload();
        }

        public void Reload()
        {
            var previousWorkId = selectedWorkOption?.WorkId;
            var works = store.ReadAllWorkData(WorkParts.Concepts | WorkParts.Progress);
            var labels = WorkLabels.For(works.Select(w => w.Work));
            var options = new List<BudgetWorkOption> { new BudgetWorkOption { Work = null, Label = "Todas las obras" } };
            options.AddRange(works.Select(w => new BudgetWorkOption { Work = w.Work, Label = labels[w.Work.Id] }));
            WorkOptions = options;
            selectedWorkOption = previousWorkId == null
                ? options[0]
                : options.FirstOrDefault(o => o.WorkId == previousWorkId) ?? options[0];
            Notify(nameof(WorkOptions));
            Notify(nameof(SelectedWorkOption));
            Notify(nameof(SelectedWork));
            Notify(nameof(CanImport));

            allItems = works.SelectMany(data =>
            {
                var dates = data.Progress.ToLookup(entry => entry.ConceptId, entry => entry.Date.Date);
                var subtotal = data.Concepts.Sum(c => c.Amount);
                return data.Concepts.Select(c => new BudgetConcept
                {
                    Concept = c,
                    Work = data.Work,
                    WorkSubtotal = subtotal,
                    RecordedProgressDates = new HashSet<DateTime>(dates[c.Id]),
                    Edit = new ActionCommand(_ => shell.BudgetEditConcept(this, data.Work, c))
                });
            }).ToList();
            RebuildTimelineDays();
            Filter();
            CommandManager.InvalidateRequerySuggested();
        }

        private void RebuildTimelineDays()
        {
            var works = allItems.Select(item => item.Work).Distinct()
                .Where(work => SelectedWork == null || work.Id == SelectedWork.Id).ToList();
            TimelineDays = works.Count == 0 ? new List<TimelineDay>()
                : TimelineDay.Range(works.Min(work => work.StartDate), works.Max(work => work.EndDate));
            TimelineMessage = works.Count == 0 ? "Agrega conceptos para mostrar el calendario de avance."
                : TimelineDays.Count == 0 ? "El calendario combinado supera 10 años. Filtra por una sola obra para ver sus fechas." : "";
            Notify(nameof(TimelineDays));
        }

        private void Filter()
        {
            var workId = SelectedWork?.Id;
            var next = allItems.Where(item => (workId == null || item.Work.Id == workId) &&
                Mx.Contains(item.Code + " " + item.Description, search)).ToList();
            // Si la búsqueda deja las mismas filas, la tabla no tiene que redibujarse.
            if (!next.SequenceEqual(Items))
            {
                Items = next;
                Notify(nameof(Items));
                Notify(nameof(Count));
                Notify(nameof(Empty));
                Notify(nameof(TotalImporte));
                Notify(nameof(TaxSummary));
            }
            Notify(nameof(TotalTitle));
            Notify(nameof(EmptyTitle));
            Notify(nameof(EmptyDescription));
            Notify(nameof(CanAddFirst));
            Notify(nameof(CalendarUnavailable));
            Notify(nameof(ShowTimelineUnavailable));
        }
    }
}
