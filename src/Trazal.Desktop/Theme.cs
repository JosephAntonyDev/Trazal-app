using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Trazal.Desktop
{
    public static class Theme
    {
        private static string preference = "Sistema";
        private static bool attached;
        public static void Apply(string value)
        {
            preference = value;
            if (!attached) { SystemEvents.UserPreferenceChanged += OnPreferenceChanged; attached = true; }
            bool dark = value == "Oscuro";
            if (value == "Sistema")
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    dark = key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0;
            }
            Set("Canvas", dark ? "#171B17" : "#FAFAF6");
            Set("Surface", dark ? "#20251F" : "#FFFFFF");
            Set("Tint", dark ? "#2A3025" : "#F2F4E9");
            Set("Ink", dark ? "#EDF0E7" : "#30342B");
            Set("Muted", dark ? "#B5BEAA" : "#69725D");
            Set("Line", dark ? "#444E3E" : "#DDE2D2");
            Set("Hover", dark ? "#343B30" : "#F4F5EC");
            Set("AccentSoft", dark ? "#423B20" : "#FBEDAA");
            Set("Danger", dark ? "#F0B198" : "#A23B29");
            Set("DangerSoft", dark ? "#3B241E" : "#FAEAE6");
            Set("Success", dark ? "#A6D48F" : "#3B6929");
            Set("SuccessSoft", dark ? "#243621" : "#E5F0DF");
            Set("Disabled", dark ? "#383D35" : "#E5E6E1");
            // Curvas: se distinguen entre sí en ambos temas, también con daltonismo.
            Set("SeriesPlanned", dark ? "#4A90E2" : "#2A78D6");
            Set("SeriesEarned", dark ? "#25B583" : "#19A974");
            // Colores que pide Google para su botón de acceso.
            Set("GoogleFill", dark ? "#131314" : "#FFFFFF");
            Set("GoogleStroke", dark ? "#8E918F" : "#747775");
            Set("GoogleInk", dark ? "#E3E3E3" : "#1F1F1F");
            // Días de los calendarios: programado sin medir y sin nada que mostrar.
            Set("DayPlanned", dark ? "#2C4B6E" : "#CFE1F7");
            Set("DayEmpty", dark ? "#262C23" : "#F5F6EF");
            Set("SeriesSpent", dark ? "#DD5220" : "#D2430C");
        }
        private static void Set(string key, string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            // Cambiar un recurso obliga a revisar toda la ventana: se omite si el color es el mismo.
            if ((Application.Current.Resources[key] as SolidColorBrush)?.Color == color) return;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
        private static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        { if (preference == "Sistema") Application.Current?.Dispatcher.BeginInvoke(new Action(() => Apply(preference))); }
        public static void Detach() { if (attached) SystemEvents.UserPreferenceChanged -= OnPreferenceChanged; }
    }
}
