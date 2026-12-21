using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Trazal.Desktop
{
    internal static class HelpPopover
    {
        private static Popup activePopup;

        public static void Show(object sender)
        {
            var button = sender as Button;
            if (button == null) return;

            var text = ExtractText(button.ToolTip);
            if (string.IsNullOrWhiteSpace(text)) return;

            if (activePopup != null)
            {
                activePopup.IsOpen = false;
                activePopup = null;
            }

            var bg = Application.Current?.TryFindResource("Surface") as Brush ?? Brushes.White;
            var borderBrush = Application.Current?.TryFindResource("Line") as Brush ?? Brushes.LightGray;
            var ink = Application.Current?.TryFindResource("Ink") as Brush ?? Brushes.Black;

            var popup = new Popup
            {
                PlacementTarget = button,
                Placement = PlacementMode.Bottom,
                VerticalOffset = 6,
                AllowsTransparency = true,
                StaysOpen = false,
                PopupAnimation = PopupAnimation.Fade,
                Child = new Border
                {
                    Background = bg,
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 10, 12, 10),
                    MaxWidth = 340,
                    Child = new TextBlock
                    {
                        Text = text,
                        Foreground = ink,
                        FontSize = 13.5,
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            };
            popup.Closed += (_, __) =>
            {
                if (ReferenceEquals(activePopup, popup))
                    activePopup = null;
            };
            activePopup = popup;
            popup.IsOpen = true;
        }

        private static string ExtractText(object tip)
        {
            if (tip is string s) return s;
            if (tip is TextBlock tb) return tb.Text;
            if (tip is ToolTip tt)
            {
                if (tt.Content is string cs) return cs;
                if (tt.Content is TextBlock ctb) return ctb.Text;
                return tt.Content?.ToString();
            }
            return tip?.ToString();
        }
    }
}
