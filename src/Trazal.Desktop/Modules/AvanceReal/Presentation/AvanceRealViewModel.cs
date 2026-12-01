using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public sealed class AvanceConceptRow
    {
        public Concept Concept { get; set; }
        public Work Work { get; set; }
        public decimal ExecutedQuantity { get; set; }
        public ActualDates ActualDates { get; set; } = new ActualDates();

        public string Code => Concept.Code;
        public string Description => Concept.Description;
        public string Unit => Concept.Unit;
        public decimal TotalQuantity => Concept.Quantity;

        public string ActualDatesDisplay
        {
            get
            {
                var mx = CultureInfo.GetCultureInfo("es-MX");
                if (!ActualDates.StartDate.HasValue) return "Sin inicio real";
                var start = ActualDates.StartDate.Value.ToString("dd/MM/yyyy", mx);
                return ActualDates.EndDate.HasValue
                    ? start + " – " + ActualDates.EndDate.Value.ToString("dd/MM/yyyy", mx)
                    : start + " · En proceso";
            }
        }

        public decimal Percent => TotalQuantity > 0 
            ? Math.Min(100m, Math.Round(ExecutedQuantity / TotalQuantity * 100m, 1)) 
            : 0m;

        public string PercentDisplay => Percent.ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " %";

        public string QuantityDisplay => 
            ExecutedQuantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " / " +
            TotalQuantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + Unit;

        public double ProgressBarWidth => TotalQuantity > 0 
            ? (double)Math.Min(1m, Math.Max(0m, ExecutedQuantity / TotalQuantity)) * 100.0 
            : 0.0;

        public decimal ExecutedAmount => Budget.Round(ExecutedQuantity * Concept.UnitPrice);
        public string ExecutedAmountDisplay => ShellViewModel.Money(ExecutedAmount);

        public ICommand Capture { get; set; }
    }

    public sealed class AvanceHistoryRow
    {
        public ProgressEntry Entry { get; set; }
        public Concept Concept { get; set; }

        public string ConceptDescription => Concept != null ? Concept.Description : "Concepto";

        public string DateDisplay => 
            Entry.Date.ToString("dd MMM yyyy", CultureInfo.GetCultureInfo("es-MX")) +
            (!string.IsNullOrWhiteSpace(Entry.Note) ? " — " + Entry.Note : "");

        public string PercentDisplay => Concept != null && Concept.Quantity > 0
            ? Math.Min(100m, Math.Round(Entry.Quantity / Concept.Quantity * 100m, 1)).ToString("0.#", CultureInfo.GetCultureInfo("es-MX")) + " % acumulado"
            : Entry.Quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " acumulado";
    }

    public sealed class AvanceRealViewModel : Observable
    {
        private readonly ShellViewModel shell;
        private readonly LocalStore store;

        private List<Work> works = new List<Work>();
        private Work selectedWork;
        private string workFilter = "";
        private DateTime? cutDate = DateTime.Today;

        public ObservableCollection<AvanceConceptRow> ConceptRows { get; } = new ObservableCollection<AvanceConceptRow>();
        public ObservableCollection<AvanceHistoryRow> HistoryEntries { get; } = new ObservableCollection<AvanceHistoryRow>();

        public string[] WorkTitles { get; private set; } = new string[0];

        public string WorkFilter
        {
            get => workFilter;
            set
            {
                if (Set(ref workFilter, value))
                {
                    selectedWork = works.FirstOrDefault(w => w.Title == value);
                    RefreshData();
                }
            }
        }

        public Work SelectedWork => selectedWork;

        public DateTime? CutDate
        {
            get => cutDate;
            set
            {
                if (Set(ref cutDate, value))
                {
                    RefreshData();
                }
            }
        }

        public string ScopeHeader => selectedWork != null
            ? (((selectedWork.Type ?? "") + (!string.IsNullOrWhiteSpace(selectedWork.Scope) ? " / " + selectedWork.Scope : "")).ToUpperInvariant())
            : "AVANCE REAL";

        public bool IsFrozen => selectedWork != null && store.IsFrozen(selectedWork.Id);

        public string FreezeStatus => IsFrozen ? "🔒 Programa fijo" : "Borrador · sin fijar";

        public bool HasWork => selectedWork != null;
        public bool HasConcepts => ConceptRows.Count > 0;
        public bool Empty => ConceptRows.Count == 0;
        public bool HasHistory => HistoryEntries.Count > 0;
        public bool EmptyHistory => HistoryEntries.Count == 0;
        public bool HasMultipleWorks => works.Count > 1;

        public ICommand CaptureCommand { get; }
        public ICommand EditWorkCommand { get; }
        public ICommand RefreshCommand { get; }

        public AvanceRealViewModel(ShellViewModel shell, LocalStore store)
        {
            this.shell = shell;
            this.store = store;

            CaptureCommand = new ActionCommand(_ => shell.CaptureAvance(this, null));
            EditWorkCommand = new ActionCommand(_ => { if (selectedWork != null) shell.EditWork(selectedWork); }, _ => selectedWork != null);
            RefreshCommand = new ActionCommand(_ => Reload());

            Reload();
        }

        public void Reload()
        {
            works = store.GetWorks();
            WorkTitles = works.Select(w => w.Title).ToArray();
            Notify(nameof(WorkTitles));
            Notify(nameof(HasMultipleWorks));

            if (selectedWork == null || !works.Any(w => w.Id == selectedWork.Id))
            {
                selectedWork = works.FirstOrDefault();
                workFilter = selectedWork?.Title ?? "";
                Notify(nameof(WorkFilter));
            }

            RefreshData();
        }

        public void RefreshData()
        {
            ConceptRows.Clear();
            HistoryEntries.Clear();

            Notify(nameof(SelectedWork));
            Notify(nameof(ScopeHeader));
            Notify(nameof(IsFrozen));
            Notify(nameof(FreezeStatus));
            Notify(nameof(HasWork));

            if (selectedWork == null)
            {
                Notify(nameof(HasConcepts));
                Notify(nameof(Empty));
                Notify(nameof(HasHistory));
                Notify(nameof(EmptyHistory));
                return;
            }

            var concepts = store.GetConcepts(selectedWork.Id);
            var progress = store.GetProgress(selectedWork.Id);
            var effectiveCut = cutDate ?? DateTime.Today;

            foreach (var c in concepts)
            {
                var conceptProgress = progress.Where(p => p.ConceptId == c.Id).ToList();
                var actualQty = Scheduling.ActualAt(conceptProgress, effectiveCut);
                var actualDates = Scheduling.ActualDatesFor(c, conceptProgress);
                ConceptRows.Add(new AvanceConceptRow
                {
                    Concept = c,
                    Work = selectedWork,
                    ExecutedQuantity = actualQty,
                    ActualDates = actualDates,
                    Capture = new ActionCommand(_ => shell.CaptureAvance(this, c))
                });
            }

            foreach (var p in progress.OrderByDescending(entry => entry.Date))
            {
                var c = concepts.FirstOrDefault(item => item.Id == p.ConceptId);
                HistoryEntries.Add(new AvanceHistoryRow
                {
                    Entry = p,
                    Concept = c
                });
            }

            Notify(nameof(HasConcepts));
            Notify(nameof(Empty));
            Notify(nameof(HasHistory));
            Notify(nameof(EmptyHistory));
        }
    }
}
