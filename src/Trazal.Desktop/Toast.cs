using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Trazal.Desktop
{
    /// <summary>Aviso breve sobre la ventana. Se cierra solo y no quita el foco ni cierra el calendario abierto.</summary>
    internal static class Toast
    {
        private static Popup current;
        private static DispatcherTimer timer;

        public static void Show(string message)
        {
            var window = Application.Current?.MainWindow;
            var content = window?.Content as FrameworkElement;
            if (content == null || !window.IsVisible || string.IsNullOrWhiteSpace(message)) return;
            // Sin desvanecer: dos avisos seguidos no deben encimarse.
            if (current != null) current.PopupAnimation = PopupAnimation.None;
            Close();

            var text = new TextBlock { Text = message, FontSize = 15, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Surface");
            AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Assertive);
            var card = new Border
            {
                Child = text,
                MaxWidth = 460,
                Padding = new Thickness(16, 12, 16, 12),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(5, 0, 0, 0)
            };
            card.SetResourceReference(Border.BackgroundProperty, "Ink");
            card.SetResourceReference(Border.BorderBrushProperty, "Yellow");
            var popup = new Popup
            {
                Child = card,
                PlacementTarget = content,
                Placement = PlacementMode.Custom,
                CustomPopupPlacementCallback = (size, target, offset) => new[]
                {
                    new CustomPopupPlacement(new Point((target.Width - size.Width) / 2, 20), PopupPrimaryAxis.None)
                },
                AllowsTransparency = true,
                Focusable = false,
                StaysOpen = true,
                PopupAnimation = PopupAnimation.Fade
            };
            card.MouseLeftButtonDown += (_, __) => Close();
            EventHandler close = (_, __) => Close();
            window.Deactivated += close;
            window.LocationChanged += close;
            popup.Closed += (_, __) => { window.Deactivated -= close; window.LocationChanged -= close; };

            current = popup;
            popup.IsOpen = true;
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += close;
            timer.Start();
        }

        private static void Close()
        {
            timer?.Stop();
            timer = null;
            if (current != null) current.IsOpen = false;
            current = null;
        }
    }
}
