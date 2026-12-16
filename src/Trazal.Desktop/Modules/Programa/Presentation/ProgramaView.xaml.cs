using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Trazal.Desktop;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop.Modules.Programa.Presentation
{
    public partial class ProgramaView : UserControl
    {
        private ProgramViewModel viewModel;

        public ProgramaView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
            => SetViewModel(e.NewValue as ProgramViewModel);

        private void OnLoaded(object sender, RoutedEventArgs e)
            => SetViewModel(DataContext as ProgramViewModel);

        private void OnUnloaded(object sender, RoutedEventArgs e)
            => SetViewModel(null);

        private void SetViewModel(ProgramViewModel next)
        {
            if (viewModel != null)
                viewModel.PropertyChanged -= OnViewModelPropertyChanged;

            viewModel = next;
            if (viewModel != null)
                viewModel.PropertyChanged += OnViewModelPropertyChanged;

            RebuildTimelineColumns();
        }

        private void OnViewModelPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ProgramViewModel.TimelineDays))
                RebuildTimelineColumns();
        }

        private void RebuildTimelineColumns()
        {
            RemoveDynamicColumns(PlanGrid, 6);
            RemoveDynamicColumns(ProgressGrid, 7);
            if (viewModel == null) return;

            foreach (var day in viewModel.TimelineDays)
            {
                PlanGrid.Columns.Add(BuildDayColumn(day.Date, false));
                ProgressGrid.Columns.Add(BuildDayColumn(day.Date, true));
            }
        }

        private static void RemoveDynamicColumns(DataGrid grid, int fixedColumnCount)
        {
            while (grid.Columns.Count > fixedColumnCount)
                grid.Columns.RemoveAt(fixedColumnCount);
        }

        private static readonly Brush DayTextBrush = FreezeBrush(Color.FromRgb(40, 40, 32));

        private static Brush FreezeBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static DataGridTemplateColumn BuildDayColumn(DateTime date, bool progress)
        {
            var column = new DataGridTemplateColumn
            {
                Header = date.ToString("dd-MMM", CultureInfo.GetCultureInfo("es-MX")),
                HeaderStyle = Application.Current?.TryFindResource("TimelineColumnHeader") as Style,
                Width = new DataGridLength(68),
                MinWidth = 68,
                CanUserSort = false
            };
            var cell = new FrameworkElementFactory(typeof(Border));
            cell.SetValue(Border.HeightProperty, 22.0);
            cell.SetValue(Border.MarginProperty, new Thickness(2, 1, 2, 1));
            cell.SetValue(Border.PaddingProperty, new Thickness(3, 0, 3, 0));
            cell.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            cell.SetBinding(Border.BackgroundProperty, new Binding(".") { Converter = new ProgramDayBrushConverter(date, progress) });
            cell.SetBinding(ToolTipService.ToolTipProperty, new Binding(".") { Converter = new ProgramDayToolTipConverter(date, progress) });

            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.FontSizeProperty, 10.5);
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            text.SetValue(TextBlock.ForegroundProperty, DayTextBrush);
            text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.NoWrap);
            text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetBinding(TextBlock.TextProperty, new Binding(".") { Converter = new PlannedQuantityTextConverter(date, progress) });
            cell.AppendChild(text);

            column.CellTemplate = new DataTemplate { VisualTree = cell };
            return column;
        }

        private void Help_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button == null) return;
            var tip = button.ToolTip as ToolTip;
            if (tip == null)
            {
                tip = new ToolTip { Content = button.ToolTip is string text ? new TextBlock { Text = text } : button.ToolTip };
                button.ToolTip = tip;
            }
            tip.PlacementTarget = button;
            tip.StaysOpen = false;
            tip.IsOpen = true;
        }
    }

    public sealed class ProgramDayBrushConverter : IValueConverter
    {
        private static readonly Brush PlannedBrush = CreateBrush(255, 193, 7);
        private static readonly Brush MoneyOnlyBrush = CreateBrush(181, 224, 247);
        private static readonly Brush ProgressBrush = CreateBrush(220, 53, 69);
        private readonly DateTime date;
        private readonly bool progress;

        public ProgramDayBrushConverter(DateTime date, bool progress) { this.date = date.Date; this.progress = progress; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var row = value as ProgramRow;
            if (row == null) return Brushes.Transparent;
            if (!progress)
            {
                if (row.PlannedQuantityOn(date) > 0) return PlannedBrush;
                if (row.HasIndependentMoney && row.PlannedAmountOn(date) > 0) return MoneyOnlyBrush;
                return Brushes.Transparent;
            }

            switch (row.ProgressStateOn(date))
            {
                case TimelineCellState.NoProgress: return PlannedBrush;
                case TimelineCellState.ProgressRecorded: return ProgressBrush;
                default: return Brushes.Transparent;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;

        private static Brush CreateBrush(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }
    }

    public sealed class PlannedQuantityTextConverter : IValueConverter
    {
        private readonly DateTime date;
        private readonly bool progress;

        public PlannedQuantityTextConverter(DateTime date, bool progress) { this.date = date.Date; this.progress = progress; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (progress) return "";
            var row = value as ProgramRow;
            if (row == null) return "";
            var quantity = row.PlannedQuantityOn(date);
            if (quantity > 0) return quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX"));
            if (row.HasIndependentMoney && row.PlannedAmountOn(date) > 0) return "$";
            return "";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    public sealed class ProgramDayToolTipConverter : IValueConverter
    {
        private readonly DateTime date;
        private readonly bool progress;

        public ProgramDayToolTipConverter(DateTime date, bool progress) { this.date = date.Date; this.progress = progress; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var row = value as ProgramRow;
            if (row == null) return null;
            var label = date.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("es-MX"));
            if (progress)
            {
                switch (row.ProgressStateOn(date))
                {
                    case TimelineCellState.NoProgress: return label + " · sin registro de avance";
                    case TimelineCellState.ProgressRecorded: return label + " · avance registrado";
                    default: return label + " · fuera del periodo planeado de la obra";
                }
            }

            var quantity = row.PlannedQuantityOn(date);
            var amount = row.PlannedAmountOn(date);
            if (quantity > 0 && amount > 0)
                return label + " · " + quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + row.Unit + " · " + ShellViewModel.Money(amount) + " sin IVA";
            if (quantity > 0)
                return label + " · " + quantity.ToString("0.####", CultureInfo.GetCultureInfo("es-MX")) + " " + row.Unit + " planeados";
            if (amount > 0)
                return label + " · Importe programado: " + ShellViewModel.Money(amount) + " sin IVA";
            return label + " · sin cantidad ni importe planeado";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
