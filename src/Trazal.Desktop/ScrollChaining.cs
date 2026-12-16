using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Trazal.Desktop
{
    /// <summary>
    /// Encadenamiento vertical de rueda de ratón (scroll chaining) para contenedores WPF.
    /// Evita que tablas (DataGrid), ScrollViewers anidados, PasswordBox o TextBox multilínea
    /// bloqueen el desplazamiento de la vista o formulario padre cuando no tienen scroll
    /// vertical disponible o cuando ya alcanzaron su límite superior o inferior.
    /// </summary>
    public static class ScrollChaining
    {
        private const double OffsetEpsilon = 0.0005;
        private static bool registered;

        public static void Register()
        {
            if (registered) return;
            registered = true;
            EventManager.RegisterClassHandler(
                typeof(ScrollViewer),
                UIElement.PreviewMouseWheelEvent,
                new MouseWheelEventHandler(OnScrollViewerPreviewMouseWheel));
        }

        private static void OnScrollViewerPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var host = sender as ScrollViewer;
            if (host == null || e.Handled || e.Delta == 0)
                return;

            if (!CanScrollVertically(host, e.Delta))
                return;

            var source = e.OriginalSource as DependencyObject;
            if (source == null || ReferenceEquals(source, host))
                return;

            bool reachedHost = false;
            bool hasWheelConsumerBelow = false;

            for (var current = source; current != null; current = GetParentWithinVisualRoot(current))
            {
                if (ReferenceEquals(current, host))
                {
                    reachedHost = true;
                    break;
                }

                if (current is ScrollViewer innerViewer)
                {
                    if (CanScrollVertically(innerViewer, e.Delta))
                        return;

                    if (WillConsumeMouseWheel(innerViewer))
                        hasWheelConsumerBelow = true;
                }
                else if (current is TextBoxBase textBox)
                {
                    if (CanTextBoxScrollVertically(textBox, e.Delta))
                        return;

                    if (WillTextBoxConsumeMouseWheel(textBox, null))
                        hasWheelConsumerBelow = true;
                }
            }

            if (!reachedHost || !hasWheelConsumerBelow)
                return;

            e.Handled = true;
            var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = host
            };
            host.RaiseEvent(forwarded);
        }

        public static bool CanScrollVertically(ScrollViewer viewer, int delta)
        {
            if (viewer == null || viewer.Visibility != Visibility.Visible || !viewer.IsEnabled)
                return false;

            if (viewer.TemplatedParent is PasswordBox)
                return false;

            if (viewer.TemplatedParent is TextBoxBase templatedTextBox)
                return WillTextBoxConsumeMouseWheel(templatedTextBox, viewer) && HasScrollRoomInDirection(viewer, delta);

            if (viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled)
                return false;

            return HasScrollRoomInDirection(viewer, delta);
        }

        private static bool HasScrollRoomInDirection(ScrollViewer viewer, int delta)
        {
            if (viewer.ScrollableHeight <= OffsetEpsilon)
                return false;

            return delta > 0
                ? viewer.VerticalOffset > OffsetEpsilon
                : viewer.VerticalOffset < viewer.ScrollableHeight - OffsetEpsilon;
        }

        private static bool WillConsumeMouseWheel(ScrollViewer viewer)
            => viewer != null && !(viewer.TemplatedParent is TextBoxBase);

        private static bool CanTextBoxScrollVertically(TextBoxBase textBox, int delta)
        {
            if (textBox == null || textBox.Visibility != Visibility.Visible || !textBox.IsEnabled)
                return false;

            var host = FindContentHost(textBox);
            return host != null && WillTextBoxConsumeMouseWheel(textBox, host) && HasScrollRoomInDirection(host, delta);
        }

        private static bool WillTextBoxConsumeMouseWheel(TextBoxBase textBox, ScrollViewer contentHost)
        {
            if (textBox == null)
                return false;

            var visibility = textBox.VerticalScrollBarVisibility;
            if (visibility == ScrollBarVisibility.Visible)
                return true;

            if (visibility == ScrollBarVisibility.Auto)
            {
                var host = contentHost ?? FindContentHost(textBox);
                return host != null && host.ComputedVerticalScrollBarVisibility == Visibility.Visible;
            }

            return false;
        }

        private static ScrollViewer FindContentHost(TextBoxBase textBox)
        {
            if (textBox.Template == null)
                return null;

            return textBox.Template.FindName("PART_ContentHost", textBox) as ScrollViewer;
        }

        private static DependencyObject GetParentWithinVisualRoot(DependencyObject node)
        {
            if (node == null)
                return null;

            if (node is Visual || node is Visual3D)
                return VisualTreeHelper.GetParent(node);

            if (node is FrameworkContentElement frameworkContent)
                return frameworkContent.Parent;

            if (node is ContentElement content)
                return ContentOperations.GetParent(content);

            return null;
        }
    }
}
