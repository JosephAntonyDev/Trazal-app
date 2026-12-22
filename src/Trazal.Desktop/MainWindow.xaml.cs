using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Trazal.Desktop
{
    public partial class MainWindow : Window
    {
        private IInputElement previousFocus;
        private System.Type currentPage;
        static MainWindow()
        {
            ScrollChaining.Register();
        }
        public MainWindow()
        {
            InitializeComponent();
            PageViewport.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(PageButton_Click));
            SourceInitialized += (_, __) => ScrollChaining.EnableHorizontalWheel(this);
            // WorkArea is expressed in WPF device-independent units at the system DPI.
            var area = SystemParameters.WorkArea;
            MinWidth = System.Math.Min(MinWidth, area.Width);
            MinHeight = System.Math.Min(MinHeight, area.Height);
            Width = System.Math.Min(Width, area.Width);
            Height = System.Math.Min(Height, area.Height);
            SizeChanged += (_, __) => UpdateAdaptiveLayout(ActualWidth);
            Loaded += (_, __) => UpdateAdaptiveLayout(ActualWidth);
            DataContextChanged += (_, e) => { if (e.OldValue is ShellViewModel old) { old.PropertyChanged -= OnChanged; old.Dispose(); } if (e.NewValue is ShellViewModel next) next.PropertyChanged += OnChanged; };
            Closed += (_, __) => (DataContext as ShellViewModel)?.Dispose();
            Closing += (_, e) => { if (DataContext is ShellViewModel shell && shell.IsBusy) { e.Cancel = true; shell.SetStatus("Espera a que termine la operación en curso para cerrar Trazal sin perder datos."); } };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && DataContext is ShellViewModel s && s.Dialog != null) { s.Dialog.Cancel.Execute(null); e.Handled = true; } };
        }
        private void UpdateAdaptiveLayout(double width)
        {
            if (width <= 0) return;
            bool compact = width < 940;
            NavColumn.Width = new GridLength(compact ? 0 : 218);
            NavigationPane.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            CompactNavigation.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            WelcomeText.Visibility = width < 1040 ? Visibility.Collapsed : Visibility.Visible;
            if (TopHeaderBorder != null) TopHeaderBorder.Padding = new Thickness(compact ? 18 : 28, 0, compact ? 18 : 28, 0);
            if (StatusBarBorder != null) StatusBarBorder.Padding = new Thickness(compact ? 16 : 24, 0, compact ? 16 : 24, 0);
            if (LocalModeText != null) LocalModeText.Visibility = width < 640 ? Visibility.Collapsed : Visibility.Visible;
        }
        private void Navigation_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            if (button.ContextMenu == null) return;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.DataContext = button.DataContext;
            button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.ContextMenu.HorizontalOffset = -6;
            button.ContextMenu.VerticalOffset = 4;
            button.ContextMenu.IsOpen = true;
        }
        private void OnChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ShellViewModel.Page))
            {
                // Otra sección empieza desde arriba; al guardar en la misma se conserva la posición.
                var next = ((ShellViewModel)sender).Page?.GetType();
                if (next != currentPage) PageViewport.ScrollToTop();
                currentPage = next;
            }
            if (e.PropertyName != "DialogOpen") return;
            if (((ShellViewModel)sender).DialogOpen)
            {
                previousFocus = Keyboard.FocusedElement;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new System.Action(() => { var input = FindTextBox(ModalLayer); input?.Focus(); }));
            }
            else if (previousFocus != null) Dispatcher.BeginInvoke(DispatcherPriority.Input, new System.Action(() => Keyboard.Focus(previousFocus)));
        }
        private static TextBox FindTextBox(DependencyObject node)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is TextBox input && input.IsVisible) return input;
                var found = FindTextBox(child); if (found != null) return found;
            }
            return null;
        }
        // Al cambiar de página, la lista nueva se lee desde su primera obra y no desde el final.
        private void PageButton_Click(object sender, RoutedEventArgs e)
        {
            var node = e.OriginalSource as Visual;
            while (node != null && node != PageViewport && (node as FrameworkElement)?.Name != "WorksPager") node = VisualTreeHelper.GetParent(node) as Visual;
            var panel = node == null || node == PageViewport ? null : VisualTreeHelper.GetParent(node) as Panel;
            if (panel == null) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new System.Action(() =>
            {
                foreach (UIElement child in panel.Children)
                    if (child is FrameworkElement bar && bar.Name == "WorksBar" && bar.IsDescendantOf(PageViewport))
                        PageViewport.ScrollToVerticalOffset(PageViewport.VerticalOffset + bar.TranslatePoint(new Point(), PageViewport).Y - 12);
            }));
        }
        private void Help_Click(object sender, RoutedEventArgs e)
            => HelpPopover.Show(sender);
    }
}
