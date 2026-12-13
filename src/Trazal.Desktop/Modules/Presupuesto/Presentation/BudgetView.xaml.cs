using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Trazal.Desktop.Modules.AvanceReal.Presentation;

namespace Trazal.Desktop.Modules.Presupuesto.Presentation
{
    public partial class BudgetView : UserControl
    {
        private BudgetViewModel viewModel;

        public BudgetView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
            => SetViewModel(e.NewValue as BudgetViewModel);

        private void OnLoaded(object sender, RoutedEventArgs e)
            => SetViewModel(DataContext as BudgetViewModel);

        private void OnUnloaded(object sender, RoutedEventArgs e)
            => SetViewModel(null);

        private void SetViewModel(BudgetViewModel next)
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
            if (e.PropertyName == nameof(BudgetViewModel.TimelineDays) ||
                e.PropertyName == nameof(BudgetViewModel.ShowTimeline))
                RebuildTimelineColumns();
        }

        private void RebuildTimelineColumns()
        {
            const int fixedColumnCount = 9;
            while (ConceptGrid.Columns.Count > fixedColumnCount)
                ConceptGrid.Columns.RemoveAt(fixedColumnCount);

            if (viewModel == null || !viewModel.ShowTimeline) return;
            var headerStyle = Application.Current?.TryFindResource("TimelineColumnHeader") as Style;
            foreach (var day in viewModel.TimelineDays)
            {
                var column = new DataGridTemplateColumn
                {
                    Header = day.Header,
                    HeaderStyle = headerStyle,
                    Width = new DataGridLength(68),
                    MinWidth = 68,
                    CanUserSort = false
                };
                var cell = new FrameworkElementFactory(typeof(Border));
                cell.SetValue(Border.HeightProperty, 20.0);
                cell.SetValue(Border.MarginProperty, new Thickness(2, 1, 2, 1));
                cell.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
                cell.SetBinding(Border.BackgroundProperty, new Binding(".") { Converter = new BudgetTimelineBrushConverter(day.Date) });
                cell.SetBinding(ToolTipService.ToolTipProperty, new Binding(".") { Converter = new BudgetTimelineToolTipConverter(day.Date) });
                column.CellTemplate = new DataTemplate { VisualTree = cell };
                ConceptGrid.Columns.Add(column);
            }
        }
    }

    public sealed class BudgetTimelineBrushConverter : IValueConverter
    {
        private static readonly Brush NoProgressBrush = CreateBrush(255, 193, 7);
        private static readonly Brush ProgressBrush = CreateBrush(220, 53, 69);
        private readonly DateTime date;

        public BudgetTimelineBrushConverter(DateTime date) { this.date = date.Date; }

        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            var row = value as BudgetConcept;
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

    public sealed class BudgetTimelineToolTipConverter : IValueConverter
    {
        private readonly DateTime date;

        public BudgetTimelineToolTipConverter(DateTime date) { this.date = date.Date; }

        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            var row = value as BudgetConcept;
            if (row == null) return null;

            var label = date.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-MX"));
            switch (row.TimelineState(date))
            {
                case TimelineCellState.NoProgress: return label + " · sin avance registrado";
                case TimelineCellState.ProgressRecorded: return label + " · avance registrado";
                default: return label + " · fuera del periodo de la obra";
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;
    }
}
