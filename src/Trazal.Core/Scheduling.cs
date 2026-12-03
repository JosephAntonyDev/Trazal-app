using System;
using System.Collections.Generic;
using System.Linq;

namespace Trazal.Core
{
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
        {
            if (entry.ConceptId != concept.Id || entry.Date.Year < 1900 || entry.Date.Date > DateTime.Today)
                throw new ArgumentException("Selecciona una fecha válida, no posterior a hoy.");
            if (entry.Quantity <= 0 || entry.Quantity > concept.Quantity || decimal.Round(entry.Quantity,10) != entry.Quantity)
                throw new ArgumentException("El acumulado debe ser mayor a cero y no superar la cantidad contratada (100 %). Usa hasta diez decimales.");
            if ((entry.Note ?? "").Length > 500) throw new ArgumentException("La nota admite hasta 500 caracteres.");
            var items = history.ToList();
            if (items.Any(p => p.Date.Date == entry.Date.Date)) throw new ArgumentException("Ya existe un corte para este concepto en esa fecha.");
            var previous = items.Where(p => p.Date < entry.Date.Date).OrderByDescending(p => p.Date).FirstOrDefault();
            var next = items.Where(p => p.Date > entry.Date.Date).OrderBy(p => p.Date).FirstOrDefault();
            if ((previous != null && entry.Quantity < previous.Quantity) || (next != null && entry.Quantity > next.Quantity))
                throw new ArgumentException("El acumulado no puede disminuir respecto al corte anterior ni superar el siguiente.");
        }

        public static decimal ActualAt(IEnumerable<ProgressEntry> entries, DateTime cut)
            => entries.Where(p => p.Date.Date <= cut.Date).OrderByDescending(p => p.Date).FirstOrDefault()?.Quantity ?? 0;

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
            var perConcept = concepts.Select(c => ActualDatesFor(c, entries)).ToList();
            var starts = perConcept.Where(a => a.StartDate.HasValue).Select(a => a.StartDate.Value).ToList();
            return new ActualDates
            {
                StartDate = starts.Count > 0 ? starts.Min() : (DateTime?)null,
                EndDate = perConcept.All(a => a.EndDate.HasValue) ? perConcept.Max(a => a.EndDate.Value) : (DateTime?)null
            };
        }
    }
}
