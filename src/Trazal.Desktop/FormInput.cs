using System;
using System.Globalization;
using System.Windows.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Trazal.Desktop
{
    public enum PeriodDay { Outside, Interior, Endpoint }

    public sealed class CalendarRangeConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(values[0] is DateTime day) || !(values[1] is DateTime first) || !(values[2] is DateTime last))
                return PeriodDay.Outside;
            if (day.Date == first.Date || day.Date == last.Date) return PeriodDay.Endpoint;
            return day.Date > first.Date && day.Date < last.Date ? PeriodDay.Interior : PeriodDay.Outside;
        }

        public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public enum InputFilterMode
    {
        None,
        Decimal,
        Integer,
        Phone
    }

    /// <summary>
    /// Comportamientos reutilizables de entrada para formularios WPF:
    /// bloqueo de caracteres no permitidos en tiempo real con aviso inmediato y placeholder nativo.
    /// </summary>
    public static class FormInput
    {
        public static readonly DependencyProperty PeriodStartProperty = DependencyProperty.RegisterAttached(
            "PeriodStart", typeof(DateTime?), typeof(FormInput));
        public static DateTime? GetPeriodStart(DependencyObject obj) => (DateTime?)obj.GetValue(PeriodStartProperty);
        public static void SetPeriodStart(DependencyObject obj, DateTime? value) => obj.SetValue(PeriodStartProperty, value);

        public static readonly DependencyProperty PeriodEndProperty = DependencyProperty.RegisterAttached(
            "PeriodEnd", typeof(DateTime?), typeof(FormInput));
        public static DateTime? GetPeriodEnd(DependencyObject obj) => (DateTime?)obj.GetValue(PeriodEndProperty);
        public static void SetPeriodEnd(DependencyObject obj, DateTime? value) => obj.SetValue(PeriodEndProperty, value);

        public static readonly DependencyProperty ModeProperty = DependencyProperty.RegisterAttached(
            "Mode",
            typeof(InputFilterMode),
            typeof(FormInput),
            new PropertyMetadata(InputFilterMode.None, OnModeChanged));

        public static InputFilterMode GetMode(DependencyObject obj) => (InputFilterMode)obj.GetValue(ModeProperty);
        public static void SetMode(DependencyObject obj, InputFilterMode value) => obj.SetValue(ModeProperty, value);

        public static readonly DependencyProperty WarningProperty = DependencyProperty.RegisterAttached(
            "Warning",
            typeof(string),
            typeof(FormInput),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnWarningChanged));

        public static string GetWarning(DependencyObject obj) => (string)obj.GetValue(WarningProperty);
        public static void SetWarning(DependencyObject obj, string value) => obj.SetValue(WarningProperty, value ?? "");

        public static readonly DependencyProperty HasWarningProperty = DependencyProperty.RegisterAttached(
            "HasWarning",
            typeof(bool),
            typeof(FormInput),
            new PropertyMetadata(false));

        public static bool GetHasWarning(DependencyObject obj) => (bool)obj.GetValue(HasWarningProperty);
        private static void SetHasWarning(DependencyObject obj, bool value) => obj.SetValue(HasWarningProperty, value);

        public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
            "Placeholder",
            typeof(string),
            typeof(FormInput),
            new PropertyMetadata(""));

        public static string GetPlaceholder(DependencyObject obj) => (string)obj.GetValue(PlaceholderProperty);
        public static void SetPlaceholder(DependencyObject obj, string value) => obj.SetValue(PlaceholderProperty, value ?? "");

        public static readonly DependencyProperty ClearTargetProperty = DependencyProperty.RegisterAttached(
            "ClearTarget",
            typeof(TextBox),
            typeof(FormInput),
            new PropertyMetadata(null, OnClearTargetChanged));

        public static TextBox GetClearTarget(DependencyObject obj) => (TextBox)obj.GetValue(ClearTargetProperty);
        public static void SetClearTarget(DependencyObject obj, TextBox value) => obj.SetValue(ClearTargetProperty, value);

        private static void OnClearTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var button = d as Button;
            if (button == null) return;
            button.Click -= OnClearButtonClick;
            if (e.NewValue is TextBox)
                button.Click += OnClearButtonClick;
        }

        private static void OnClearButtonClick(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            var target = button != null ? GetClearTarget(button) : null;
            if (target == null) return;
            target.Clear();
            target.Focus();
        }

        private static void OnWarningChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
            => SetHasWarning(d, !string.IsNullOrEmpty(e.NewValue as string));

        private static void OnModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var box = d as TextBox;
            if (box == null) return;

            box.PreviewTextInput -= OnPreviewTextInput;
            box.PreviewKeyDown -= OnPreviewKeyDown;
            box.LostFocus -= OnLostFocus;
            DataObject.RemovePastingHandler(box, OnPasting);

            if ((InputFilterMode)e.NewValue != InputFilterMode.None)
            {
                InputMethod.SetIsInputMethodEnabled(box, false);
                box.PreviewTextInput += OnPreviewTextInput;
                box.PreviewKeyDown += OnPreviewKeyDown;
                box.LostFocus += OnLostFocus;
                DataObject.AddPastingHandler(box, OnPasting);
            }
        }

        private static void OnLostFocus(object sender, RoutedEventArgs e)
        {
            var box = sender as TextBox;
            if (box != null && !string.IsNullOrEmpty(GetWarning(box)))
                SetWarning(box, "");
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var box = sender as TextBox;
            if (box == null) return;
            var mode = GetMode(box);
            if (e.Key == Key.Space && (mode == InputFilterMode.Decimal || mode == InputFilterMode.Integer))
            {
                e.Handled = true;
                SetWarning(box, mode == InputFilterMode.Integer
                    ? "Solo números enteros (sin espacios)."
                    : "Solo números (sin espacios).");
            }
            else if ((e.Key == Key.Back || e.Key == Key.Delete) && !string.IsNullOrEmpty(GetWarning(box)))
            {
                SetWarning(box, "");
            }
        }

        private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            var box = sender as TextBox;
            if (box == null || string.IsNullOrEmpty(e.Text)) return;
            var mode = GetMode(box);
            var proposed = ProposedText(box, e.Text);
            string reason;
            if (!ValidateInput(proposed, e.Text, mode, out reason))
            {
                e.Handled = true;
                SetWarning(box, reason);
            }
            else
            {
                SetWarning(box, "");
            }
        }

        private static void OnPasting(object sender, DataObjectPastingEventArgs e)
        {
            var box = sender as TextBox;
            if (box == null) return;
            var mode = GetMode(box);
            if (!e.DataObject.GetDataPresent(typeof(string)))
            {
                e.CancelCommand();
                return;
            }
            var pasted = (string)e.DataObject.GetData(typeof(string)) ?? "";
            var proposed = ProposedText(box, pasted);
            string reason;
            if (!ValidateInput(proposed, pasted, mode, out reason))
            {
                e.CancelCommand();
                SetWarning(box, reason);
            }
            else
            {
                SetWarning(box, "");
            }
        }

        private static string ProposedText(TextBox box, string incoming)
        {
            var current = box.Text ?? "";
            var start = box.SelectionStart;
            var length = box.SelectionLength;
            if (start < 0 || start > current.Length) start = current.Length;
            if (length < 0 || start + length > current.Length) length = current.Length - start;
            return current.Substring(0, start) + incoming + current.Substring(start + length);
        }

        private static bool ValidateInput(string proposed, string incoming, InputFilterMode mode, out string warning)
        {
            warning = "";
            switch (mode)
            {
                case InputFilterMode.Integer:
                    if (proposed.All(c => c >= '0' && c <= '9')) return true;
                    warning = "Solo números enteros.";
                    return false;

                case InputFilterMode.Decimal:
                    if (incoming.Contains(","))
                    {
                        warning = "Solo números con punto decimal (sin comas).";
                        return false;
                    }
                    if (!proposed.All(c => (c >= '0' && c <= '9') || c == '.'))
                    {
                        warning = "Solo números (usa punto para decimales).";
                        return false;
                    }
                    if (proposed.Count(c => c == '.') > 1)
                    {
                        warning = "Solo se permite un punto decimal.";
                        return false;
                    }
                    return true;

                case InputFilterMode.Phone:
                    if (proposed.All(c => (c >= '0' && c <= '9') || c == ' ' || c == '+' || c == '-' || c == '(' || c == ')'))
                        return true;
                    warning = "Solo números y signos telefónicos (+ - paréntesis).";
                    return false;

                default:
                    return true;
            }
        }
    }
}
