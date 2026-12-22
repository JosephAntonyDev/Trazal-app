using System.Windows.Threading;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Trazal.Core;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop
{
    /// <summary>Un día de los calendarios de Programa, Avance real y Presupuesto.</summary>
    public sealed class TimelineDay
    {
        public const int MaxDays = 3660;
        public const string TooLong = "El calendario diario admite hasta 10 años por vista. Ajusta el rango de la obra para mostrar sus fechas.";
        public DateTime Date { get; }
        public TimelineDay(DateTime date) { Date = date; }

        /// <summary>Lista vacía si el rango supera diez años.</summary>
        public static List<TimelineDay> Range(DateTime start, DateTime end)
        {
            var count = (end.Date - start.Date).Days + 1;
            return count > MaxDays || count < 1 ? new List<TimelineDay>()
                : Enumerable.Range(0, count).Select(offset => new TimelineDay(start.Date.AddDays(offset))).ToList();
        }

        /// <summary>Periodo de la obra, ampliado para mostrar avances registrados antes o después.</summary>
        public static List<TimelineDay> Range(Work work, IEnumerable<ProgressEntry> progress)
        {
            var start = work.StartDate.Date;
            var end = work.EndDate.Date;
            foreach (var entry in progress)
            {
                if (entry.Date.Date < start) start = entry.Date.Date;
                if (entry.Date.Date > end) end = entry.Date.Date;
            }
            return Range(start, end);
        }
    }

    /// <summary>Fila que sabe qué mostrar en cada día del calendario.</summary>
    public interface ITimelineRow
    {
        TimelineCellState TimelineState(DateTime date);
        string TimelineText(DateTime date);
        string TimelineDescription(DateTime date);
    }

    /// <summary>
    /// Conecta una vista con los avisos de su modelo y se desconecta al salir de pantalla.
    /// No reconstruye nada por sí misma: <c>refresh</c> decide si algo cambió.
    /// </summary>
    internal static class ViewModelWatcher
    {
        public static void Watch<T>(FrameworkElement view, Action<T> refresh, params string[] properties) where T : class, INotifyPropertyChanged
        {
            T current = null;
            PropertyChangedEventHandler changed = (sender, e) => { if (properties.Contains(e.PropertyName)) refresh((T)sender); };
            Action<T> connect = next =>
            {
                if (ReferenceEquals(current, next)) return;
                if (current != null) current.PropertyChanged -= changed;
                current = next;
                if (current == null) return;
                current.PropertyChanged += changed;
                refresh(current);
            };
            view.DataContextChanged += (_, e) => connect(e.NewValue as T);
            view.Loaded += (_, __) => connect(view.DataContext as T);
            view.Unloaded += (_, __) => connect(null);
        }
    }

    /// <summary>Columnas por día de una tabla. Reutiliza las existentes: crear cientos es lo más lento de estas pantallas.</summary>
    internal sealed class TimelineColumns
    {
        private const double WideScreen = 2000;
        private readonly DataGrid grid;
        private readonly int fixedColumns;
        private readonly int frozen;
        private readonly double width;
        private readonly string headerFormat;
        private readonly Dictionary<DataGridColumn, DataGridLength> originalWidths;
        private readonly bool hasFlexibleColumn;
        private bool compact;

        /// <param name="rowHeight">Alto fijo: al deslizar, WPF descarta las celdas que salen de la vista y una fila con alto automático se encogería.</param>
        /// <param name="frozen">Columnas que permanecen visibles al deslizar el calendario, si dejan libre al menos media tabla.</param>
        public TimelineColumns(DataGrid grid, double width, string headerFormat, double rowHeight, int frozen)
        {
            grid.RowHeight = rowHeight;
            grid.SizeChanged += (_, __) => FreezeColumns();
            this.grid = grid;
            this.frozen = frozen;
            this.width = width;
            this.headerFormat = headerFormat;
            fixedColumns = grid.Columns.Count;
            hasFlexibleColumn = grid.Columns.Any(column => column.Width.IsStar);
            originalWidths = grid.Columns.ToDictionary(column => column, column => column.Width);
        }

        private void FreezeColumns()
        {
            var used = grid.Columns.Take(frozen).Where(column => column.Visibility == Visibility.Visible).Sum(column => column.ActualWidth);
            grid.FrozenColumnCount = used <= grid.ActualWidth / 2 ? frozen : 0;
        }

        /// <summary>Oculta una columna que no aporta en la vista actual y vuelve a calcular cuáles se quedan fijas.</summary>
        public void ShowColumn(int index, bool visible)
        {
            var next = visible ? Visibility.Visible : Visibility.Collapsed;
            if (grid.Columns[index].Visibility == next) return;
            grid.Columns[index].Visibility = next;
            grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FreezeColumns));
        }

        public void Show(List<TimelineDay> days)
        {
            // Con una columna de ancho «*», WPF crea las celdas de todos los días aunque no se vean.
            // Si el calendario no cabe en pantalla, WPF reduce todas al mínimo de todos modos: se fijan ahí.
            var overflows = hasFlexibleColumn && days.Count * width > WideScreen;
            if (compact != overflows)
            {
                compact = overflows;
                foreach (var column in originalWidths) column.Key.Width = overflows ? new DataGridLength(column.Key.MinWidth) : column.Value;
            }
            for (int i = grid.Columns.Count - 1; i >= fixedColumns + days.Count; i--) grid.Columns.RemoveAt(i);
            for (int i = 0; i < days.Count; i++)
            {
                var existing = fixedColumns + i < grid.Columns.Count ? (TimelineColumn)grid.Columns[fixedColumns + i] : null;
                if (existing != null) existing.SetDate(days[i].Date, headerFormat);
                else grid.Columns.Add(new TimelineColumn(days[i].Date, headerFormat, width));
            }
        }

        /// <summary>Resalta el encabezado de un día, por ejemplo la fecha de corte.</summary>
        public void Mark(DateTime? date)
        {
            foreach (var column in grid.Columns.OfType<TimelineColumn>()) column.Marked = column.Date == date?.Date;
        }

        /// <summary>Desliza la tabla hasta que el día quede junto a las columnas fijas.</summary>
        public void ScrollTo(DateTime date)
        {
            var target = grid.Columns.OfType<TimelineColumn>().FirstOrDefault(column => column.Date == date.Date);
            var viewer = grid.Template?.FindName("DG_ScrollViewer", grid) as ScrollViewer;
            if (target == null || viewer == null) return;
            viewer.ScrollToHorizontalOffset(grid.Columns.Skip(grid.FrozenColumnCount).TakeWhile(column => column != target).Sum(column => column.ActualWidth));
        }
    }

    internal sealed class TimelineColumn : DataGridColumn
    {
        private DateTime date;

        public TimelineColumn(DateTime date, string headerFormat, double width)
        {
            Width = new DataGridLength(width);
            MinWidth = width;
            CanUserSort = false;
            CanUserReorder = false;
            IsReadOnly = true;
            HeaderStyle = Application.Current?.TryFindResource("TimelineColumnHeader") as Style;
            CellStyle = Application.Current?.TryFindResource("TimelineDayCell") as Style;
            SetDate(date, headerFormat);
        }

        public DateTime Date => date;

        private bool marked;
        public bool Marked
        {
            get => marked;
            set
            {
                if (marked == value) return;
                marked = value;
                HeaderStyle = Application.Current?.TryFindResource(value ? "TimelineCutHeader" : "TimelineColumnHeader") as Style;
            }
        }

        public void SetDate(DateTime value, string headerFormat)
        {
            if (date == value) return;
            date = value;
            Header = value.ToString(headerFormat, Mx.Culture);
            NotifyPropertyChanged(nameof(date));
        }

        protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem) => new TimelineCell { Date = date };
        protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem) => GenerateElement(cell, dataItem);
        protected override void RefreshCellContent(FrameworkElement element, string propertyName)
        {
            if ((element as DataGridCell)?.Content is TimelineCell day) day.Date = date;
        }
    }

    /// <summary>Dibuja un día directamente, sin controles ni enlaces por celda.</summary>
    internal sealed class TimelineCell : FrameworkElement
    {
        private static readonly Brush Yellow = Frozen(255, 193, 7);
        private static readonly Brush Blue = Frozen(181, 224, 247);
        private static readonly Brush TextBrush = Frozen(40, 40, 32);
        // Solo sirve para redibujar el día al cambiar entre claro y oscuro.
        private static readonly DependencyProperty ThemeProperty = DependencyProperty.Register("Theme", typeof(Brush), typeof(TimelineCell),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        private DateTime date;

        public TimelineCell()
        {
            Height = 28;
            Margin = new Thickness(2, 0, 2, 0);
            ToolTip = "";
            SetResourceReference(ThemeProperty, "Ink");
            DataContextChanged += (_, __) => InvalidateVisual();
        }

        public DateTime Date
        {
            get => date;
            set { if (date == value) return; date = value; InvalidateVisual(); }
        }

        private ITimelineRow Row => DataContext as ITimelineRow;
        private string Description => Row?.TimelineDescription(date) ?? "";

        // La descripción se arma solo al pasar el cursor por ese día.
        protected override void OnMouseEnter(MouseEventArgs e)
        {
            ToolTip = Description;
            base.OnMouseEnter(e);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var row = Row;
            if (row == null) return;
            dc.DrawRoundedRectangle(Fill(row.TimelineState(date)), null, new Rect(RenderSize), 3, 3);
            var text = row.TimelineText(date);
            if (string.IsNullOrEmpty(text) || ActualWidth < 6) return;
            var face = new Typeface(System.Windows.Documents.TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var formatted = new FormattedText(text, Mx.Culture, FlowDirection.LeftToRight, face, 13, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = ActualWidth - 2, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
            dc.DrawText(formatted, new Point(1, Math.Max(0, (ActualHeight - formatted.Height) / 2)));
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private static Brush Fill(TimelineCellState state)
        {
            switch (state)
            {
                case TimelineCellState.NoProgress: return Themed("DayEmpty");
                case TimelineCellState.PlannedDay: return Themed("DayPlanned");
                case TimelineCellState.ProgressRecorded: return Themed("SeriesEarned");
                case TimelineCellState.PlannedQuantity: return Yellow;
                case TimelineCellState.PlannedAmount: return Blue;
                default: return Brushes.Transparent;
            }
        }

        private static Brush Themed(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;

        private static Brush Frozen(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }

        // Lectores de pantalla: cada día anuncia su fecha y estado.
        private sealed class Peer : FrameworkElementAutomationPeer
        {
            public Peer(TimelineCell owner) : base(owner) { }
            protected override string GetClassNameCore() => nameof(TimelineCell);
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
            protected override string GetNameCore() => ((TimelineCell)Owner).Description;
        }
    }
}
