using System;
using System.Globalization;

namespace Trazal.Desktop
{
    /// <summary>Formatos de México usados en toda la interfaz.</summary>
    public static class Mx
    {
        public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-MX");

        public static string Money(decimal value) => value.ToString("C2", Culture);
        public static string Quantity(decimal value) => value.ToString("#,##0.####", Culture);
        public static string Day(DateTime value) => value.ToString("dd/MM/yyyy", Culture);
        public static string Period(DateTime start, DateTime end) => Day(start) + " – " + Day(end);
        public static string Days(DateTime start, DateTime end)
        {
            var days = (end.Date - start.Date).Days + 1;
            return Quantity(days) + (days == 1 ? " día" : " días");
        }
        public static string Percent(decimal value) => value.ToString("0.#", Culture) + " %";

        /// <summary>Fecha tal como la guardan los formularios.</summary>
        public static string ToFieldDate(this DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>Busca sin distinguir mayúsculas ni acentos. Una búsqueda vacía acepta todo.</summary>
        public static bool Contains(string text, string search)
            => string.IsNullOrEmpty(search) ||
               Culture.CompareInfo.IndexOf(text, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }
}
