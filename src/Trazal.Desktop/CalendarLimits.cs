using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Calendar = System.Windows.Controls.Calendar;

namespace Trazal.Desktop
{
    /// <summary>
    /// WPF oculta los días que no se pueden elegir y el calendario parece roto. Aquí se ven atenuados
    /// y al tocarlos un aviso explica por qué no están disponibles.
    /// </summary>
    public static class CalendarLimits
    {
        private static bool registered;

        public static void Register()
        {
            if (registered) return;
            registered = true;
            UIElement.VisibilityProperty.OverrideMetadata(typeof(CalendarDayButton), new PropertyMetadata(
                Visibility.Visible, null, (_, value) => Equals(value, Visibility.Hidden) ? Visibility.Visible : value));
            EventManager.RegisterClassHandler(typeof(Calendar), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnMouseDown));
        }

        private static void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            var calendar = (Calendar)sender;
            var day = DisabledDayAt(calendar, e.GetPosition(calendar));
            if (!day.HasValue) return;
            e.Handled = true;
            Toast.Show(Explain(calendar, day.Value));
        }

        // Un botón deshabilitado no recibe el clic: se busca por posición.
        private static DateTime? DisabledDayAt(Calendar calendar, Point position)
        {
            for (var node = VisualTreeHelper.HitTest(calendar, position)?.VisualHit; node != null && node != calendar; node = VisualTreeHelper.GetParent(node))
                if (node is CalendarDayButton button)
                    return button.IsEnabled ? null : button.DataContext as DateTime?;
            return null;
        }

        private static string Explain(Calendar calendar, DateTime day)
        {
            var picker = (calendar.Parent as Popup)?.PlacementTarget as DatePicker;
            return picker?.DataContext is Field field
                ? field.ExplainDate(day)
                : "El " + day.ToString("dd/MM/yyyy") + " no se puede elegir. " + Available(calendar.DisplayDateStart, calendar.DisplayDateEnd) + ".";
        }

        public static string Available(DateTime? first, DateTime? last)
        {
            if (first.HasValue && last.HasValue)
                return first.Value.Date == last.Value.Date
                    ? "Solo disponible: " + first.Value.ToString("dd/MM/yyyy")
                    : "Disponible: " + first.Value.ToString("dd/MM/yyyy") + " – " + last.Value.ToString("dd/MM/yyyy");
            return first.HasValue ? "Disponible desde el " + first.Value.ToString("dd/MM/yyyy")
                : last.HasValue ? "Disponible hasta el " + last.Value.ToString("dd/MM/yyyy") : "";
        }
    }

    public sealed class CalendarNoteConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
            => CalendarLimits.Available(values[0] as DateTime?, values[1] as DateTime?);

        public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
