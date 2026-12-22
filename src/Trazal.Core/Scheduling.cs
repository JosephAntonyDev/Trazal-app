using System;
using System.Collections.Generic;
using System.Linq;

namespace Trazal.Core
{
    public sealed class PlannedAmount
    {
        public string ConceptId { get; set; }
        public DateTime Date { get; set; }
        public decimal Amount { get; set; }
    }

    public sealed class PlannedDay
    {
        public string ConceptId { get; set; }
        public DateTime Date { get; set; }
        public decimal Quantity { get; set; }
    }

    public sealed class ProgressEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string ConceptId { get; set; }
        public DateTime Date { get; set; }
        public decimal Quantity { get; set; }
        public string Note { get; set; } = "";
    }

    public sealed class ActualDates
    {
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
    }

    public static class Scheduling
    {
        public static decimal ValueAt(Concept c, decimal quantity)
            => c.Quantity == 0 ? 0m : Budget.Round(c.Amount * quantity / c.Quantity);

        public static void ValidateAmounts(Concept c, IList<PlannedAmount> amounts, bool complete)
        {
            if (amounts.Count == 0) return;
            if (amounts.Count > 3660
                || amounts.Any(a => a.ConceptId != c.Id || a.Date.Date < c.PlannedStartDate.Date ||
                a.Date.Date > c.PlannedEndDate.Date || a.Amount <= 0 || a.Amount > c.Amount || Budget.Round(a.Amount) != a.Amount)
                || amounts.Select(a => a.Date.Date).Distinct().Count() != amounts.Count)
                throw new ArgumentException("Usa fechas únicas del concepto e importes positivos con hasta dos decimales.");
            var sum = amounts.Sum(a => a.Amount);
            if (sum > c.Amount || (complete && sum != c.Amount))
                throw new ArgumentException("Revisa el reparto monetario de " + c.Code + ". Debe completar " + c.Amount.ToString("C2") + " al fijar.");
        }

        public static List<PlannedAmount> DistributeMoney(Concept c, DateTime start, DateTime end)
        {
            int count = (end.Date - start.Date).Days + 1;
            if (start.Year < 1900 || end.Year > 2100 || count < 1 || count > 3660 || start.Date < c.PlannedStartDate.Date || end.Date > c.PlannedEndDate.Date || c.Amount <= 0)
                throw new ArgumentException("Revisa el periodo del concepto y su importe.");
            decimal cents = c.Amount * 100m;
            decimal each = decimal.Floor(cents / count);
            decimal remainder = cents % count;
            var result = new List<PlannedAmount>();
            for (int i = 0; i < count; i++)
            {
                var amount = (each + (i >= count - remainder ? 1 : 0)) / 100m;
                if (amount > 0) result.Add(new PlannedAmount { ConceptId = c.Id, Date = start.Date.AddDays(i), Amount = amount });
            }
            return result;
        }

        public static List<PlannedAmount> EffectiveAmounts(IEnumerable<Concept> concepts, IEnumerable<PlannedDay> plan, IEnumerable<PlannedAmount> money)
        {
            var result = money.ToList();
            var independent = new HashSet<string>(result.Select(a => a.ConceptId));
            var days = plan.ToLookup(d => d.ConceptId);
            foreach (var c in concepts.Where(c => !independent.Contains(c.Id)))
            {
                decimal quantity = 0m;
                foreach (var day in days[c.Id].OrderBy(d => d.Date))
                {
                    var previous = ValueAt(c, quantity);
                    quantity += day.Quantity;
                    result.Add(new PlannedAmount { ConceptId = c.Id, Date = day.Date, Amount = ValueAt(c, quantity) - previous });
                }
            }
            return result;
        }

        // Explicit calendar-day distribution, never an inferred contractual schedule.
        public static List<PlannedDay> Distribute(Concept concept, DateTime start, DateTime end)
        {
            concept.Validate();
            var days = (end.Date - start.Date).Days + 1;
            if (start.Year < 1900 || end.Year > 2100 || days < 1 || days > 3660)
                throw new ArgumentException("Elige un período válido de hasta 10 años (1900–2100).");
            if (start.Date < concept.PlannedStartDate.Date || end.Date > concept.PlannedEndDate.Date)
                throw new ArgumentException("Las fechas del programa de " + concept.Code + " deben quedar dentro de su rango planeado ("
                    + concept.PlannedStartDate.ToString("dd/MM/yyyy") + " – " + concept.PlannedEndDate.ToString("dd/MM/yyyy") + ").");
            var quantity = decimal.Floor(concept.Quantity / days * 10000m) / 10000m;
            return Enumerable.Range(0, days).Select(i => new PlannedDay {
                ConceptId = concept.Id, Date = start.Date.AddDays(i),
                Quantity = i == days - 1 ? concept.Quantity - quantity * (days - 1) : quantity
            }).Where(d => d.Quantity > 0).ToList();
        }

        public static void ValidateDays(Concept concept, IList<PlannedDay> days, bool complete)
        {
            if (days.Count > 3660 || days.Any(d => d.ConceptId != concept.Id || d.Date.Year < 1900 || d.Date.Year > 2100 || d.Quantity <= 0 || decimal.Round(d.Quantity,4) != d.Quantity))
                throw new ArgumentException("Revisa fechas y cantidades del programa: usa cantidades positivas con hasta cuatro decimales.");
            if (days.Any(d => d.Date.Date < concept.PlannedStartDate.Date || d.Date.Date > concept.PlannedEndDate.Date))
                throw new ArgumentException("Las fechas del programa de " + concept.Code + " deben quedar dentro de su rango planeado ("
                    + concept.PlannedStartDate.ToString("dd/MM/yyyy") + " – " + concept.PlannedEndDate.ToString("dd/MM/yyyy") + ").");
            if (days.Select(d => d.Date.Date).Distinct().Count() != days.Count)
                throw new ArgumentException("Hay fechas repetidas en el programa del concepto.");
            var total = days.Sum(d => d.Quantity);
            if (total > concept.Quantity || (complete && total != concept.Quantity))
                throw new ArgumentException("La cantidad programada de " + concept.Code + " debe completar exactamente " + concept.Quantity + " " + concept.Unit + ".");
        }

        public static void ValidateProgress(Concept concept, ProgressEntry entry, IEnumerable<ProgressEntry> history)
            => ValidateProgress(concept, entry, history, DateTime.Today);

        public static void ValidateProgress(Concept concept, ProgressEntry entry, IEnumerable<ProgressEntry> history, DateTime maxDate)
        {
            if (entry.ConceptId != concept.Id || entry.Date.Year < 1900 || entry.Date.Year > 2100)
                throw new ArgumentException("Selecciona una fecha válida entre 1900 y 2100.");
            if (entry.Date.Date > maxDate.Date)
                throw new ArgumentException("No se pueden registrar avances con fecha futura (posterior a " + maxDate.ToString("dd/MM/yyyy") + ").");
            if (entry.Quantity <= 0 || entry.Quantity > concept.Quantity || decimal.Round(entry.Quantity,10) != entry.Quantity)
                throw new ArgumentException("El acumulado debe ser mayor a cero y no superar la cantidad contratada (100 %). Usa hasta diez decimales.");
            if ((entry.Note ?? "").Length > 500) throw new ArgumentException("La nota admite hasta 500 caracteres.");
            var items = history.ToList();
            if (items.Any(p => p.Date.Date == entry.Date.Date)) throw new ArgumentException("Ya existe un corte para este concepto en esa fecha.");
            var previous = items.Where(p => p.Date.Date < entry.Date.Date).OrderByDescending(p => p.Date).FirstOrDefault();
            var next = items.Where(p => p.Date.Date > entry.Date.Date).OrderBy(p => p.Date).FirstOrDefault();
            if ((previous != null && entry.Quantity < previous.Quantity) || (next != null && entry.Quantity > next.Quantity))
                throw new ArgumentException("El acumulado no puede disminuir respecto al corte anterior ni superar el siguiente.");
        }

        public static DateTime SuggestProgressDate(IEnumerable<ProgressEntry> history, DateTime preferred, DateTime today)
            => SuggestProgressDate(history, preferred, new DateTime(1900, 1, 1), today.Date);

        public static DateTime SuggestProgressDate(IEnumerable<ProgressEntry> history, DateTime preferred, DateTime earliest, DateTime latest)
        {
            if (history == null) throw new ArgumentNullException(nameof(history));

            var firstAllowed = earliest.Date;
            var lastAllowed = latest.Date;
            if (firstAllowed.Year < 1900 || lastAllowed.Year > 2100 || lastAllowed < firstAllowed)
                throw new ArgumentOutOfRangeException(nameof(earliest), "El periodo permitido para el avance no es válido.");

            var occupied = new HashSet<DateTime>(history.Select(entry => entry.Date.Date));
            var first = preferred.Date < firstAllowed ? firstAllowed : preferred.Date;
            if (first > lastAllowed) first = lastAllowed;

            for (var date = first; date <= lastAllowed; date = date.AddDays(1))
                if (!occupied.Contains(date)) return date;

            for (var date = first.AddDays(-1); date >= firstAllowed; date = date.AddDays(-1))
                if (!occupied.Contains(date)) return date;

            throw new InvalidOperationException("No hay una fecha disponible para registrar otro corte de avance.");
        }

        public static decimal ActualAt(IEnumerable<ProgressEntry> entries, DateTime cut)
        {
            ProgressEntry latest = null;
            foreach (var entry in entries)
                if (entry.Date.Date <= cut.Date && (latest == null || entry.Date > latest.Date)) latest = entry;
            return latest?.Quantity ?? 0;
        }

        /// <summary>La cantidad contratada no puede quedar por debajo de lo ya ejecutado.</summary>
        public static void ValidateAgainstProgress(Concept c, decimal? maxProgress)
        {
            if (maxProgress.HasValue && c.Quantity < maxProgress.Value)
                throw new ArgumentException("La nueva cantidad (" + c.Quantity.ToString("0.####") + " " + c.Unit
                    + ") no puede ser menor al avance real ya registrado (" + maxProgress.Value.ToString("0.####") + " " + c.Unit + ").");
        }

        public static ActualDates ActualDatesFor(Concept concept, IEnumerable<ProgressEntry> entries)
        {
            var ordered = entries.Where(p => p.ConceptId == concept.Id).OrderBy(p => p.Date.Date).ToList();
            var firstPositive = ordered.FirstOrDefault(p => p.Quantity > 0);
            var firstComplete = ordered.FirstOrDefault(p => p.Quantity >= concept.Quantity);
            return new ActualDates
            {
                StartDate = firstPositive?.Date.Date,
                EndDate = firstComplete?.Date.Date
            };
        }

        public static ActualDates WorkActualDatesFor(IList<Concept> concepts, IList<ProgressEntry> entries)
        {
            if (concepts == null || concepts.Count == 0)
                return new ActualDates();
            var byConcept = entries.ToLookup(p => p.ConceptId);
            var perConcept = concepts.Select(c => ActualDatesFor(c, byConcept[c.Id])).ToList();
            var starts = perConcept.Where(a => a.StartDate.HasValue).Select(a => a.StartDate.Value).ToList();
            return new ActualDates
            {
                StartDate = starts.Count > 0 ? starts.Min() : (DateTime?)null,
                EndDate = perConcept.All(a => a.EndDate.HasValue) ? perConcept.Max(a => a.EndDate.Value) : (DateTime?)null
            };
        }
    }
}
