using System;
using System.Windows.Interop;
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

        // Windows envía el gesto horizontal por separado de MouseWheel de WPF.
        public static void EnableHorizontalWheel(Window window)
        {
            var source = (HwndSource)PresentationSource.FromVisual(window);
            source.AddHook((IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                const int WM_MOUSEHWHEEL = 0x020E;
                if (message == WM_MOUSEHWHEEL)
                {
                    long coords = lParam.ToInt64();
                    var screen = new Point((short)coords, (short)(coords >> 16));
                    var target = window.InputHitTest(window.PointFromScreen(screen)) as DependencyObject;
                    handled = ScrollHorizontal(target, (short)(wParam.ToInt64() >> 16));
                }
                return IntPtr.Zero;
            });
        }

        private static double Distance(int delta) => delta * 36.0 / Mouse.MouseWheelDeltaForOneLine;

        public static bool ScrollHorizontal(DependencyObject target, int delta)
        {
            for (var node = target; node != null; node = GetParentWithinVisualRoot(node))
            {
                if (!(node is ScrollViewer viewer) || !viewer.IsEnabled ||
                    viewer.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled ||
                    viewer.TemplatedParent is TextBoxBase || viewer.TemplatedParent is PasswordBox)
                    continue;
                if (delta > 0 ? viewer.HorizontalOffset < viewer.ScrollableWidth : viewer.HorizontalOffset > 0)
                {
                    viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + Distance(delta));
                    return true;
                }
            }
            return false;
        }

        private static void OnScrollViewerPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled || e.Delta == 0) return;
            var target = e.OriginalSource as DependencyObject;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && ScrollHorizontal(target, -e.Delta))
            {
                e.Handled = true;
                return;
            }

            // El visor más interno con espacio recibe el gesto, incluso sobre una celda.
            for (var node = target; node != null; node = GetParentWithinVisualRoot(node))
            {
                var viewer = node is TextBoxBase textBox ? FindContentHost(textBox) : node as ScrollViewer;
                if (CanScrollVertically(viewer, e.Delta))
                {
                    viewer.ScrollToVerticalOffset(viewer.VerticalOffset - Distance(e.Delta));
                    e.Handled = true;
                    return;
                }
            }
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
