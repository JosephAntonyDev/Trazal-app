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
        /// <summary>Sin avance registrado no hay con qué comparar: no es lo mismo que un índice de cero.</summary>
        public decimal? Spi => Planned == 0 || !HasProgress ? (decimal?)null : Earned / Planned;
        public decimal? Cpi => Spent == 0 || !HasProgress ? (decimal?)null : Earned / Spent;
        public decimal? Percent => Budget == 0 ? (decimal?)null : Earned / Budget * 100;
        public List<CurvePoint> Points { get; set; }

        /// <summary>Costo total si el resto de la obra se ejecuta con la misma eficiencia que hasta el corte.</summary>
        public decimal? EstimateAtCompletion => Cpi > 0 ? Budget / Cpi : null;
        public decimal? EstimateToComplete => EstimateAtCompletion - Spent;
        public string ScheduleLabel => Label(Spi, "Atrasado", "En tiempo", "Adelantado");
        public string CostLabel => Label(Cpi, "Gasto supera avance", "Conforme a costo", "Dentro de costo");
        private static string Label(decimal? index, string low, string even, string high)
            => !index.HasValue ? "Pendiente" : IsLow(index) ? low : index > 1.005m ? high : even;
        /// <summary>Medio punto porcentual de tolerancia: un redondeo no debe leerse como atraso.</summary>
        public static bool IsLow(decimal? index) => index < 0.995m;

        /// <summary>
        /// Puntos que aportan algo: después del término y del último movimiento la curva ya es plana, así que un corte
        /// muy posterior solo agrega su propio punto.
        /// </summary>
        public List<CurvePoint> RelevantPoints(DateTime workEnd)
        {
            if (Points.Count < 2) return Points;
            var last = workEnd.Date;
            for (int i = Points.Count - 1; i > 0; i--)
            {
                CurvePoint a = Points[i - 1], b = Points[i];
                if (a.Planned == b.Planned && (!b.Earned.HasValue || a.Earned == b.Earned) && (!b.Spent.HasValue || a.Spent == b.Spent)) continue;
                if (b.Date > last) last = b.Date;
                break;
            }
            return Points.Where(p => p.Date <= last || p.Date == Cut).ToList();
        }
    }
    public static class Performance
    {
        /// <summary>Término proyectado al ritmo actual; si todo está ejecutado, el día en que se completó.</summary>
        public static DateTime? EstimateFinish(Work work, IList<Concept> concepts, IList<ProgressEntry> progress, PerformanceSnapshot snapshot)
        {
            if (!snapshot.HasProgram || !snapshot.HasProgress) return null;
            var done = Scheduling.WorkActualDatesFor(concepts, progress.Where(p => p.Date.Date <= snapshot.Cut).ToList()).EndDate;
            if (done.HasValue) return done;
            if (!(snapshot.Spi > 0)) return null;
            // Scale inclusive calendar duration by current SPI; this is an indicative projection.
            var duration = (decimal)((work.EndDate.Date - work.StartDate.Date).Days + 1);
            var offset = Math.Max(1m, decimal.Ceiling(duration / snapshot.Spi.Value)) - 1m;
            if (offset > (decimal)(DateTime.MaxValue.Date - work.StartDate.Date).TotalDays) return null;
            return work.StartDate.Date.AddDays((double)offset);
        }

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
