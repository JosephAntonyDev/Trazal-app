using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Trazal.Data
{
    /// <summary>Interpreta el texto de una celda: números, fechas y meses como se escriben en México.</summary>
    internal static class ExcelReading
    {
        private static readonly string[] MonthNames = { "ENE", "FEB", "MAR", "ABR", "MAY", "JUN", "JUL", "AGO", "SEP", "OCT", "NOV", "DIC" };
        private static readonly string[] FullMonths = { "ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO", "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE" };
        private static readonly string[] TextDates = { "d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "yyyy-M-d", "d/M/yyyy H:mm:ss", "d/M/yy", "d-M-yy" };
        private static readonly Regex Plain = new Regex(@"^[+-]?(?:\d+|\d{1,3}(?:,\d{3})+)(?:\.\d+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex WordDate = new Regex(@"(\d{1,2})\s*(?:/|-|\s|\bde\b)+\s*(\p{L}{3,10})\.?\s*(?:/|-|\s|\bdel?\b)+\s*(\d{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.CultureInvariant);

        public static string Clean(string text) => Spaces.Replace(text ?? "", " ").Trim();

        public static bool TryNumber(string text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrEmpty(text)) return false;
            var s = text.Replace("$", "").Trim();
            if (s.Length == 0 || s.Length > 40) return false;
            if (Plain.IsMatch(s)) return decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);
            // Excel guarda los residuos de fórmulas en notación científica, por ejemplo 1E-09.
            double real;
            if (s.IndexOf('E') > 0 && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out real) && Math.Abs(real) < 1e20)
            { value = (decimal)real; return true; }
            return false;
        }

        public static decimal? NumberOrNull(string text) { decimal n; return TryNumber(text, out n) ? n : (decimal?)null; }

        public static bool TryDate(string text, out DateTime date)
        {
            date = default(DateTime);
            if (string.IsNullOrEmpty(text) || text.Length < 6 || text.Length > 40 || !text.Any(char.IsDigit)) return false;
            // Una celda con formato de fecha llega así desde ExcelCatalog.Read; una fecha escrita como texto usa día/mes/año.
            var ok = DateTime.TryParseExact(text, "MM/dd/yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                || DateTime.TryParseExact(text, TextDates, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
            if (!ok)
            {
                var match = WordDate.Match(text);
                if (!match.Success || match.Length < text.Trim().Length) return false;
                return TryWordDate(match, out date);
            }
            date = date.Date;
            return date.Year >= 1990 && date.Year <= 2100;
        }

        /// <summary>Última fecha escrita dentro de un texto, por ejemplo «24/JULIO/2026 AL 31/JULIO/2026».</summary>
        public static bool TryLastDate(string text, out DateTime date)
        {
            date = default(DateTime);
            var matches = WordDate.Matches(text ?? "");
            return matches.Count > 0 && TryWordDate(matches[matches.Count - 1], out date);
        }

        private static bool TryWordDate(Match match, out DateTime date)
        {
            date = default(DateTime);
            var month = Month(match.Groups[2].Value);
            int day = int.Parse(match.Groups[1].Value), year = int.Parse(match.Groups[3].Value);
            if (month == 0 || year < 1990 || year > 2100 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
            date = new DateTime(year, month, day);
            return true;
        }

        /// <summary>Número de mes si la celda contiene solo su nombre; 0 en otro caso.</summary>
        public static int Month(string text)
        {
            var name = ExcelCatalog.Normalize(text);
            if (name.Length < 3 || name.Length > 10) return 0;
            if (name == "SEPT" || name == "SETIEMBRE") return 9;
var full = Array.IndexOf(FullMonths, name);
            return (full >= 0 ? full : Array.IndexOf(MonthNames, name)) + 1;
        }
    }
}
