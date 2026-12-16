using System;
using System.Collections.Generic;
using System.Linq;

namespace Trazal.Core
{
    public sealed class CurvePoint
    {
        public DateTime Date { get; set; }
        public decimal Planned { get; set; }
        public decimal? Earned { get; set; }
        public decimal? Spent { get; set; }
    }
    public sealed class PerformanceSnapshot
    {
        public DateTime Cut { get; set; }
        public decimal Budget { get; set; }
        public decimal Planned { get; set; }
        public decimal Earned { get; set; }
        public decimal Spent { get; set; }
        public bool HasProgram { get; set; }
        public bool HasProgress { get; set; }
        public bool HasExpenses { get; set; }
        public decimal? Spi => Planned == 0 ? (decimal?)null : Earned / Planned;
        public decimal? Cpi => Spent == 0 ? (decimal?)null : Earned / Spent;
        public decimal? Percent => Budget == 0 ? (decimal?)null : Earned / Budget * 100;
        public List<CurvePoint> Points { get; set; }
    }
    public static class Performance
    {
        // Values are swept by event date; a work range adds a daily carry-forward point without daily money-rounding drift.
        public static PerformanceSnapshot Calculate(IList<Concept> concepts, IList<PlannedDay> plan,
            IList<ProgressEntry> progress, IList<Expense> expenses, DateTime cut, DateTime? workStart = null, DateTime? workEnd = null, IList<PlannedAmount> money = null)
        {
            cut = cut.Date;
            var catalog = concepts.ToDictionary(c => c.Id);
            var actual = concepts.ToDictionary(c => c.Id, _ => 0m);
            var days = Scheduling.EffectiveAmounts(concepts, plan, money ?? new PlannedAmount[0]).ToLookup(p => p.Date.Date);
            var measurements = progress.Where(p => p.Date.Date <= cut).ToLookup(p => p.Date.Date);
            var costs = expenses.Where(e => e.Date.Date <= cut).ToLookup(e => e.Date.Date);
            var eventDates = days.Select(g => g.Key).Concat(measurements.Select(g => g.Key)).Concat(costs.Select(g => g.Key));
            var dates = new SortedSet<DateTime>();
            if (workStart.HasValue != workEnd.HasValue)
                throw new ArgumentException("Indica ambas fechas del periodo de la obra.");
            if (workStart.HasValue)
            {
                var start = workStart.Value.Date;
                var end = workEnd.Value.Date;
                if (end < start) throw new ArgumentException("El término de la obra no puede ser anterior a su inicio.");
                for (var date = start; date <= end; date = date.AddDays(1))
                    dates.Add(date);
                foreach (var date in eventDates)
                    dates.Add(date);
                dates.Add(cut);
                if (dates.Min < start && start > DateTime.MinValue)
                    dates.Add(start.AddDays(-1));
                if (dates.Max > end && (dates.Max - end).Days <= 3660)
                    for (var date = end.AddDays(1); date <= dates.Max; date = date.AddDays(1))
                        dates.Add(date);
            }
            else
            {
                foreach (var date in eventDates) dates.Add(date);
                if (dates.Count > 0 && dates.Min > DateTime.MinValue) dates.Add(dates.Min.AddDays(-1));
                dates.Add(cut);
            }
            decimal pv = 0, ev = 0, ac = 0;
            var result = new PerformanceSnapshot
            {
                Cut = cut,
                Budget = concepts.Sum(c => c.Amount),
                HasProgram = days.Any(),
                HasProgress = measurements.Any(),
                HasExpenses = costs.Any(),
                Points = new List<CurvePoint>()
            };
            foreach (var date in dates)
            {
                pv += days[date].Sum(day => day.Amount);
                foreach (var entry in measurements[date])
                {
                    var c = catalog[entry.ConceptId];
                    ev -= Scheduling.ValueAt(c, actual[c.Id]);
                    actual[c.Id] = entry.Quantity;
                    ev += Scheduling.ValueAt(c, actual[c.Id]);
                }
                ac += costs[date].Sum(e => e.Amount);
                result.Points.Add(new CurvePoint
                {
                    Date = date,
                    Planned = pv,
                    Earned = result.HasProgress && date <= cut ? ev : (decimal?)null,
                    Spent = result.HasExpenses && date <= cut ? ac : (decimal?)null
                });
                if (date == cut) { result.Planned = pv; result.Earned = ev; result.Spent = ac; }
            }
            return result;
        }
    }
}
