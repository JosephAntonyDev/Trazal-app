using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Trazal.Core;

namespace Trazal.Desktop
{
    /// <summary>Divisiones de los ejes en números y fechas que se leen de un vistazo.</summary>
    public static class ChartScale
    {
        /// <summary>De cuatro a seis divisiones iguales y redondas; la última cubre el valor más alto.</summary>
        public static decimal[] Money(decimal max)
        {
            if (max <= 0) return new[] { 0m, 1m };
            var power = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)max / 5d)));
            foreach (var step in new[] { 1m, 2m, 2.5m, 5m, 10m, 20m }.Select(s => s * power))
            {
                var count = (int)decimal.Ceiling(max / step);
                if (count <= 5) return Enumerable.Range(0, count + 1).Select(i => i * step).ToArray();
            }
            return new[] { 0m, max };
        }

        /// <summary>«$2.5 M», «$500 mil» o «$80», con la misma unidad en todo el eje.</summary>
        public static string Label(decimal value, decimal max)
            => value == 0 ? "$0" : max >= 1000000m ? "$" + (value / 1000000m).ToString("#,##0.##", Mx.Culture) + " M"
                : max >= 10000m ? "$" + (value / 1000m).ToString("#,##0.##", Mx.Culture) + " mil" : "$" + value.ToString("#,##0.##", Mx.Culture);

        /// <summary>Fechas a marcar: días en obras cortas e inicios de mes en las largas, según las que quepan.</summary>
        public static List<DateTime> Dates(DateTime first, DateTime last, int limit)
        {
            limit = Math.Max(1, limit);
            var days = (last - first).Days;
            foreach (var step in new[] { 1, 2, 5, 7, 14 })
                if (days / step + 1 <= limit && days <= 62) return Enumerable.Range(0, days / step + 1).Select(i => first.AddDays(i * step)).ToList();
            foreach (var step in new[] { 1, 2, 3, 6, 12, 24, 60 })
            {
                var result = new List<DateTime>();
                var month = new DateTime(first.Year, first.Month, 1);
                if (month < first) month = month.AddMonths(1);
                if (step >= 12) while (month.Month != 1) month = month.AddMonths(1);
                for (; month <= last; month = month.AddMonths(step)) result.Add(month);
                if (result.Count > 0 && result.Count <= limit) return result;
            }
            return new List<DateTime> { first };
        }
        public static string Label(DateTime date, bool byMonth)
            => byMonth ? date.ToString("MMM", Mx.Culture).TrimEnd('.') + " " + date.ToString("yyyy", Mx.Culture) : date.ToString("dd", Mx.Culture) + " " + date.ToString("MMM", Mx.Culture).TrimEnd('.');
    }

    /// <summary>
    /// Gráfica dibujada con WPF, sin componentes externos. Las curvas pasan por los valores medidos sin rebasarlos. Con el
    /// mouse o las flechas del teclado se consulta cualquier día.
    /// </summary>
    public sealed class CurveChart : FrameworkElement
    {
        private static DependencyProperty Register(string name, Type type, object value)
            => DependencyProperty.Register(name, type, typeof(CurveChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((CurveChart)d).points = null));
        public static readonly DependencyProperty SnapshotProperty = Register(nameof(Snapshot), typeof(PerformanceSnapshot), null);
        public static readonly DependencyProperty PeriodEndProperty = Register(nameof(PeriodEnd), typeof(DateTime), DateTime.MinValue);
        public static readonly DependencyProperty InkProperty = Register(nameof(Ink), typeof(Brush), Brushes.Black);
        public static readonly DependencyProperty MutedProperty = Register(nameof(Muted), typeof(Brush), Brushes.Gray);
        public static readonly DependencyProperty LineProperty = Register(nameof(Line), typeof(Brush), Brushes.LightGray);
        public static readonly DependencyProperty SurfaceProperty = Register(nameof(Surface), typeof(Brush), Brushes.White);
        public static readonly DependencyProperty PlannedBrushProperty = Register(nameof(PlannedBrush), typeof(Brush), Brushes.Blue);
        public static readonly DependencyProperty EarnedBrushProperty = Register(nameof(EarnedBrush), typeof(Brush), Brushes.Green);
        public static readonly DependencyProperty SpentBrushProperty = Register(nameof(SpentBrush), typeof(Brush), Brushes.Red);
        public static readonly DependencyProperty ShowPlannedProperty = Register(nameof(ShowPlanned), typeof(bool), false);
        public static readonly DependencyProperty ShowEarnedProperty = Register(nameof(ShowEarned), typeof(bool), false);
        public static readonly DependencyProperty ShowSpentProperty = Register(nameof(ShowSpent), typeof(bool), false);
        public PerformanceSnapshot Snapshot { get => (PerformanceSnapshot)GetValue(SnapshotProperty); set => SetValue(SnapshotProperty, value); }
        /// <summary>Término de la obra; un corte muy posterior no debe aplastar la curva.</summary>
        public DateTime PeriodEnd { get => (DateTime)GetValue(PeriodEndProperty); set => SetValue(PeriodEndProperty, value); }
        public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
        public Brush Muted { get => (Brush)GetValue(MutedProperty); set => SetValue(MutedProperty, value); }
        public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }
        public Brush Surface { get => (Brush)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }
        public Brush PlannedBrush { get => (Brush)GetValue(PlannedBrushProperty); set => SetValue(PlannedBrushProperty, value); }
        public Brush EarnedBrush { get => (Brush)GetValue(EarnedBrushProperty); set => SetValue(EarnedBrushProperty, value); }
        public Brush SpentBrush { get => (Brush)GetValue(SpentBrushProperty); set => SetValue(SpentBrushProperty, value); }
        public bool ShowPlanned { get => (bool)GetValue(ShowPlannedProperty); set => SetValue(ShowPlannedProperty, value); }
        public bool ShowEarned { get => (bool)GetValue(ShowEarnedProperty); set => SetValue(ShowEarnedProperty, value); }
        public bool ShowSpent { get => (bool)GetValue(ShowSpentProperty); set => SetValue(ShowSpentProperty, value); }

        private sealed class Series { public string Name; public Brush Brush; public Func<CurvePoint, decimal?> Value; public bool Area; }
        private static readonly Typeface Face = new Typeface("Segoe UI");
        private static readonly Typeface Strong = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        private const double Top = 30, Bottom = 30, Right = 22;
        // La guía del mouse vive en su propia capa: moverla no vuelve a dibujar las curvas.
        private readonly DrawingVisual guide = new DrawingVisual();
        private List<CurvePoint> points;
        private double left = 70;
        private decimal max = 1m;
        private int active = -1;

        public CurveChart()
        {
            AddVisualChild(guide);
            Focusable = true;
            FocusVisualStyle = null;
        }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => guide;
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        private sealed class Peer : FrameworkElementAutomationPeer
        {
            public Peer(CurveChart owner) : base(owner) { }
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
            protected override string GetClassNameCore() => nameof(CurveChart);
        }

        private IEnumerable<Series> Visible()
        {
            if (ShowPlanned) yield return new Series { Name = "Programado", Brush = PlannedBrush, Value = p => p.Planned, Area = true };
            if (ShowEarned) yield return new Series { Name = "Ejecutado", Brush = EarnedBrush, Value = p => p.Earned };
            if (ShowSpent) yield return new Series { Name = "Gastado", Brush = SpentBrush, Value = p => p.Spent };
        }
        private bool Ready => points != null && points.Count > 0 && ActualWidth >= 200 && ActualHeight >= 120;
        private double PlotWidth => Math.Max(1, ActualWidth - left - Right);
        private double PlotHeight => Math.Max(1, ActualHeight - Top - Bottom);
        // Un corte posterior al término se dibuja un poco después de la curva, no a cientos de días.
        private DateTime Last { get { var last = points[points.Count - 1].Date; return CutIsFar ? points[points.Count - 2].Date.AddDays(FarGap) : last; } }
        private double FarGap => Math.Max(1, (points[points.Count - 2].Date - points[0].Date).TotalDays * 0.05);
        private bool CutIsFar => points.Count > 2 && (points[points.Count - 1].Date - points[points.Count - 2].Date).TotalDays > Math.Max(1, FarGap);
        private double X(DateTime date)
        {
            if (date > Last) date = Last;
            return left + (date - points[0].Date).TotalDays / Math.Max(1, (Last - points[0].Date).TotalDays) * PlotWidth;
        }
        private double Y(decimal value) => Top + PlotHeight * (1 - (double)(value / max));

        private FormattedText Format(string value, double size, Brush brush, Typeface face = null)
            => new FormattedText(value, Mx.Culture, FlowDirection.LeftToRight, face ?? Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        private static Pen Stroke(Brush brush, double width, DashStyle dash = null)
        {
            var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if (dash != null) { pen.DashStyle = dash; pen.DashCap = PenLineCap.Flat; }
            if (pen.CanFreeze) pen.Freeze();
            return pen;
        }
        // Media unidad de desfase para que una línea de un punto no se vea borrosa.
        private static double Crisp(double value) => Math.Floor(value) + 0.5;

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            points = Snapshot?.Points == null ? null : Snapshot.RelevantPoints(PeriodEnd);
            active = -1;
            var series = Visible().ToList();
            // Sin series, la pantalla muestra qué falta en lugar de la gráfica.
            if (!Ready || series.Count == 0) { points = null; DrawGuide(); return; }

            var ticks = ChartScale.Money(points.Max(p => series.Max(s => s.Value(p) ?? 0m)));
            max = ticks[ticks.Length - 1];
            var labels = ticks.Select(t => Format(ChartScale.Label(t, max), 13, Muted)).ToList();
            left = Math.Ceiling(labels.Max(l => l.Width)) + 16;
            var grid = Stroke(Line, 1);
            for (int i = 0; i < ticks.Length; i++)
            {
                var y = Crisp(Y(ticks[i]));
                dc.DrawLine(grid, new Point(left, y), new Point(left + PlotWidth, y));
                dc.DrawText(labels[i], new Point(left - 10 - labels[i].Width, y - labels[i].Height / 2));
            }
            var curveEnd = CutIsFar ? points[points.Count - 2].Date : Last;
            var dates = ChartScale.Dates(points[0].Date, curveEnd, (int)(PlotWidth / 84));
            var byMonth = (curveEnd - points[0].Date).Days > 62;
            double free = 0;
            foreach (var date in dates)
            {
                var label = Format(ChartScale.Label(date, byMonth), 13, Muted);
                var x = Math.Max(0, Math.Min(ActualWidth - label.Width, X(date) - label.Width / 2));
                if (x < free) continue;
                dc.DrawLine(grid, new Point(Crisp(X(date)), Top + PlotHeight), new Point(Crisp(X(date)), Top + PlotHeight + 5));
                dc.DrawText(label, new Point(x, Top + PlotHeight + 9));
                free = x + label.Width + 12;
            }

            var cut = Crisp(X(Snapshot.Cut));
            var dash = new DashStyle(new double[] { 4, 3 }, 0); dash.Freeze();
            dc.DrawLine(Stroke(Muted, 1.5, dash), new Point(cut, Top - 4), new Point(cut, Top + PlotHeight));
            var tag = Format("Corte " + Mx.Day(Snapshot.Cut), 13, Ink, Strong);
            dc.DrawText(tag, new Point(Math.Max(left, Math.Min(ActualWidth - tag.Width, cut - tag.Width / 2)), Top - 8 - tag.Height));

            foreach (var item in series) Draw(dc, item);
            // Los puntos del corte van al final para que ninguna curva los tape.
            var row = points.FirstOrDefault(p => p.Date == Snapshot.Cut);
            if (row != null) foreach (var item in series) if (item.Value(row).HasValue) Dot(dc, item.Brush, X(row.Date), Y(item.Value(row).Value));
            DrawGuide();
        }

        private void Dot(DrawingContext dc, Brush brush, double x, double y) => dc.DrawEllipse(brush, Stroke(Surface, 2), new Point(x, y), 5.5, 5.5);

        private void Draw(DrawingContext dc, Series series)
        {
            var pts = points.TakeWhile(p => series.Value(p).HasValue).Select(p => new Point(X(p.Date), Y(series.Value(p).Value))).ToList();
            if (pts.Count < 2) return;
            var tangents = ComputeMonotoneTangents(pts);
            if (series.Area)
            {
                var area = new StreamGeometry();
                using (var ctx = area.Open())
                {
                    ctx.BeginFigure(new Point(pts[0].X, Top + PlotHeight), true, true);
                    ctx.LineTo(pts[0], false, false);
                    AppendSmoothSegments(ctx, pts, tangents, false);
                    ctx.LineTo(new Point(pts[pts.Count - 1].X, Top + PlotHeight), false, false);
                }
                area.Freeze();
                dc.PushOpacity(0.10);
                dc.DrawGeometry(series.Brush, null, area);
                dc.Pop();
            }
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(pts[0], false, false);
                AppendSmoothSegments(ctx, pts, tangents, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, Stroke(series.Brush, 2.5), geometry);
        }

        private static double[] ComputeMonotoneTangents(List<Point> pts)
        {
            int n = pts.Count;
            var dx = new double[n - 1];
            var m = new double[n - 1];
            for (int i = 0; i < n - 1; i++)
            {
                dx[i] = pts[i + 1].X - pts[i].X;
                m[i] = Math.Abs(dx[i]) < 1e-9 ? 0 : (pts[i + 1].Y - pts[i].Y) / dx[i];
            }

            var t = new double[n];
            t[0] = m[0];
            t[n - 1] = m[n - 2];
            for (int i = 1; i < n - 1; i++)
            {
                if (m[i - 1] * m[i] <= 0)
                    t[i] = 0;
                else
                    t[i] = 2.0 / (1.0 / m[i - 1] + 1.0 / m[i]);
            }

            for (int i = 0; i < n - 1; i++)
            {
                if (Math.Abs(m[i]) < 1e-9)
                {
                    t[i] = 0;
                    t[i + 1] = 0;
                }
                else
                {
                    double a = t[i] / m[i];
                    double b = t[i + 1] / m[i];
                    double h = a * a + b * b;
                    if (h > 9.0)
                    {
                        double s = 3.0 / Math.Sqrt(h);
                        t[i] = s * a * m[i];
                        t[i + 1] = s * b * m[i];
                    }
                }
            }
            return t;
        }

        private static void AppendSmoothSegments(StreamGeometryContext ctx, List<Point> pts, double[] tangents, bool isStroked)
        {
            for (int i = 0; i < pts.Count - 1; i++)
            {
                // Alargar las tangentes redondea las transiciones sin rebasar los extremos.
                double step = (pts[i + 1].X - pts[i].X) * 0.42;
                var cp1 = new Point(pts[i].X + step, pts[i].Y + tangents[i] * step);
                var cp2 = new Point(pts[i + 1].X - step, pts[i + 1].Y - tangents[i + 1] * step);
                ctx.BezierTo(cp1, cp2, pts[i + 1], isStroked, true);
            }
        }

        // ---- Consulta de un día ----
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Ready) return;
            var ratio = Math.Max(0, Math.Min(1, (e.GetPosition(this).X - left) / PlotWidth));
            Select(Nearest(points[0].Date.AddDays((Last - points[0].Date).TotalDays * ratio)));
        }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); Select(-1); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { base.OnMouseLeftButtonDown(e); Focus(); }
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            if (Ready && active < 0 && !IsMouseOver) Select(Nearest(Snapshot.Cut));
        }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); if (!IsMouseOver) Select(-1); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Ready) return;
            var from = active < 0 ? Nearest(Snapshot.Cut) : active;
            var next = e.Key == Key.Left ? from - 1 : e.Key == Key.Right ? from + 1 : e.Key == Key.PageUp ? from - 30 : e.Key == Key.PageDown ? from + 30
                : e.Key == Key.Home ? 0 : e.Key == Key.End ? points.Count - 1 : -1;
            if (next < 0 && e.Key != Key.Left && e.Key != Key.PageUp) return;
            e.Handled = true;
            Select(Math.Max(0, Math.Min(points.Count - 1, next)));
        }

        private int Nearest(DateTime target)
        {
            int low = 0, high = points.Count - 1;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (points[middle].Date < target) low = middle + 1;
                else high = middle;
            }
            return low > 0 && target - points[low - 1].Date <= points[low].Date - target ? low - 1 : low;
        }
        private void Select(int index)
        {
            if (index == active) return;
            active = index;
            DrawGuide();
        }

        private void DrawGuide()
        {
            using (var dc = guide.RenderOpen())
            {
                if (active < 0 || !Ready) return;
                var point = points[active];
                var x = Crisp(X(point.Date));
                dc.DrawLine(Stroke(Muted, 1), new Point(x, Top), new Point(x, Top + PlotHeight));
                var rows = Visible().Select(s => new { Series = s, Value = s.Value(point) }).ToList();
                foreach (var row in rows) if (row.Value.HasValue) Dot(dc, row.Series.Brush, X(point.Date), Y(row.Value.Value));

                // Una sola ficha con todas las series: no hay que atinarle a cada línea.
                var title = Format(Mx.Day(point.Date) + (point.Date == Snapshot.Cut ? " · corte" : ""), 13, Muted);
                var values = rows.Select(r => Format(r.Value.HasValue ? Mx.Money(r.Value.Value) : "Después del corte", 14, Ink, r.Value.HasValue ? Strong : Face)).ToList();
                var names = rows.Select(r => Format(r.Series.Name, 13, Muted)).ToList();
                double nameWidth = names.Max(n => n.Width), width = Math.Max(title.Width, 22 + nameWidth + 18 + values.Max(v => v.Width)) + 28, height = 20 + title.Height + 6 + rows.Count * 23;
                var card = new Rect(x + 14 + width > ActualWidth ? Math.Max(0, x - 14 - width) : x + 14, Math.Max(0, Math.Min(ActualHeight - height, Top + 8)), width, height);
                dc.DrawRoundedRectangle(Surface, Stroke(Line, 1), card, 8, 8);
                dc.DrawText(title, new Point(card.X + 14, card.Y + 10));
                for (int i = 0; i < rows.Count; i++)
                {
                    var y = card.Y + 10 + title.Height + 8 + i * 23;
                    dc.DrawLine(Stroke(rows[i].Series.Brush, 3), new Point(card.X + 15, y + 10), new Point(card.X + 27, y + 10));
                    dc.DrawText(names[i], new Point(card.X + 36, y + 1));
                    dc.DrawText(values[i], new Point(card.Right - 14 - values[i].Width, y));
                }
            }
        }
    }
}
