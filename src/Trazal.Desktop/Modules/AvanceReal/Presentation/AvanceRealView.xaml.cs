using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Trazal.Desktop.Modules.AvanceReal.Presentation
{
    public partial class AvanceRealView : UserControl
    {
        private AvanceRealViewModel viewModel;

        public AvanceRealView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
            => SetViewModel(e.NewValue as AvanceRealViewModel);

        private void OnLoaded(object sender, RoutedEventArgs e)
            => SetViewModel(DataContext as AvanceRealViewModel);

        private void OnUnloaded(object sender, RoutedEventArgs e)
            => SetViewModel(null);

        private void SetViewModel(AvanceRealViewModel next)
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
            if (e.PropertyName == nameof(AvanceRealViewModel.TimelineDays))
                RebuildTimelineColumns();
        }

        private void RebuildTimelineColumns()
        {
            const int fixedColumnCount = 5;
            while (TimelineGrid.Columns.Count > fixedColumnCount)
                TimelineGrid.Columns.RemoveAt(fixedColumnCount);

            if (viewModel == null) return;
            var headerStyle = Application.Current?.TryFindResource("TimelineColumnHeader") as Style;
            foreach (var day in viewModel.TimelineDays)
            {
                var column = new DataGridTemplateColumn
                {
                    Header = day.Header,
                    HeaderStyle = headerStyle,
                    Width = new DataGridLength(76),
                    MinWidth = 76,
                    CanUserSort = false
                };
                var cell = new FrameworkElementFactory(typeof(Border));
                cell.SetValue(Border.HeightProperty, 20.0);
                cell.SetValue(Border.MarginProperty, new Thickness(2, 1, 2, 1));
                cell.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
                cell.SetBinding(Border.BackgroundProperty, new Binding(".") { Converter = new TimelineCellBrushConverter(day.Date) });
                cell.SetBinding(ToolTipService.ToolTipProperty, new Binding(".") { Converter = new TimelineCellToolTipConverter(day.Date) });
                column.CellTemplate = new DataTemplate { VisualTree = cell };
                TimelineGrid.Columns.Add(column);
            }
        }

        private void Help_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button == null) return;
            var tip = button.ToolTip as ToolTip;
            if (tip == null)
            {
                tip = new ToolTip
                {
                    Content = button.ToolTip is string text ? new TextBlock { Text = text } : button.ToolTip
                };
                button.ToolTip = tip;
            }
            tip.PlacementTarget = button;
            tip.StaysOpen = false;
            tip.IsOpen = true;
        }
    }

    public sealed class TimelineCellBrushConverter : IValueConverter
    {
        private static readonly Brush NoProgressBrush = CreateBrush(255, 193, 7);
        private static readonly Brush ProgressBrush = CreateBrush(220, 53, 69);
        private readonly DateTime date;

        public TimelineCellBrushConverter(DateTime date) { this.date = date.Date; }

        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            var row = value as AvanceConceptRow;
            if (row == null) return Brushes.Transparent;
            switch (row.TimelineState(date))
            {
                case TimelineCellState.NoProgress: return NoProgressBrush;
                case TimelineCellState.ProgressRecorded: return ProgressBrush;
                default: return Brushes.Transparent;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;

        private static Brush CreateBrush(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }
    }

    public sealed class TimelineCellToolTipConverter : IValueConverter
    {
        private readonly DateTime date;

        public TimelineCellToolTipConverter(DateTime date) { this.date = date.Date; }

        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            var row = value as AvanceConceptRow;
            if (row == null) return null;
            var label = date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-MX"));
            switch (row.TimelineState(date))
            {
                case TimelineCellState.NoProgress: return label + " · sin registro de avance";
                case TimelineCellState.ProgressRecorded: return label + " · avance registrado";
                default: return label + " · fuera del periodo de la obra";
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;
    }
}
