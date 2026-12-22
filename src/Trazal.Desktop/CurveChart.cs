using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Trazal.Core;

namespace Trazal.Desktop
{
    // Native retained drawing, with no browser/chart runtime. Uses monotonicity-preserving cubic curves through measured points.
    public sealed class CurveChart : FrameworkElement
    {
        public static readonly DependencyProperty SnapshotProperty = DependencyProperty.Register(nameof(Snapshot), typeof(PerformanceSnapshot), typeof(CurveChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public PerformanceSnapshot Snapshot { get => (PerformanceSnapshot)GetValue(SnapshotProperty); set => SetValue(SnapshotProperty, value); }
        public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(CurveChart), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
        public static readonly DependencyProperty ShowPlannedProperty = DependencyProperty.Register(nameof(ShowPlanned), typeof(bool), typeof(CurveChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public bool ShowPlanned { get => (bool)GetValue(ShowPlannedProperty); set => SetValue(ShowPlannedProperty, value); }
        public static readonly DependencyProperty ShowEarnedProperty = DependencyProperty.Register(nameof(ShowEarned), typeof(bool), typeof(CurveChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public bool ShowEarned { get => (bool)GetValue(ShowEarnedProperty); set => SetValue(ShowEarnedProperty, value); }
        public static readonly DependencyProperty ShowSpentProperty = DependencyProperty.Register(nameof(ShowSpent), typeof(bool), typeof(CurveChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public bool ShowSpent { get => (bool)GetValue(ShowSpentProperty); set => SetValue(ShowSpentProperty, value); }
        private static readonly Typeface LabelFace = new Typeface("Segoe UI");
        private double WidthPlot => Math.Max(1, ActualWidth - 142);
        private double HeightPlot => Math.Max(1, ActualHeight - 82);
        private double X(DateTime date) => 100 + (date - Snapshot.Points[0].Date).TotalDays / Math.Max(1, (Snapshot.Points.Last().Date - Snapshot.Points[0].Date).TotalDays) * WidthPlot;
        private decimal Max = 1m;
        private double Y(decimal value) => 34 + HeightPlot * (1 - (double)(value / Max));
        private void Label(DrawingContext dc, string value, double x, double y, double size = 15)
        { dc.DrawText(new FormattedText(value, Mx.Culture, FlowDirection.LeftToRight, LabelFace, size, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y)); }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc); dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (Snapshot == null || Snapshot.Points == null || Snapshot.Points.Count == 0)
            {
                Label(dc, "Selecciona una obra para ver su Curva S.", 16, 20);
                return;
            }
            if (ActualWidth < 200) return;
            if (!ShowPlanned && !ShowEarned && !ShowSpent)
            {
                Label(dc, "Aún no hay series disponibles al corte seleccionado.", 16, 20);
                return;
            }
            Max = Math.Max(1m, Snapshot.Points.Max(p => Math.Max(
                ShowPlanned ? p.Planned : 0,
                Math.Max(ShowEarned ? p.Earned ?? 0 : 0, ShowSpent ? p.Spent ?? 0 : 0))) * 1.1m);
            var gridPen = new Pen(Ink, 0.3); gridPen.Freeze();
            for (int i = 0; i <= 4; i++)
            {
                var value = Max * i / 4; var y = Y(value);
                dc.DrawLine(gridPen, new Point(100, y), new Point(100 + WidthPlot, y));
                Label(dc, value >= 1000000 ? (value / 1000000).ToString("0.##") + " M" : value >= 1000 ? (value / 1000).ToString("0.#") + " mil" : value.ToString("0.##"), 8, y - 10);
            }
            Label(dc, "MXN sin IVA", 8, 0);
            var totalDays = (Snapshot.Points.Last().Date - Snapshot.Points[0].Date).TotalDays;
            var maxTicksByWidth = Math.Max(1, (int)(WidthPlot / 95.0));
            var ticks = Math.Min(3, Math.Min(maxTicksByWidth, Math.Max(1, (int)Math.Round(totalDays))));
            for (int i = 0; i <= ticks; i++)
            {
                var date = Snapshot.Points[0].Date.AddDays(totalDays * i / ticks);
                Label(dc, date.ToString("dd/MM/yy"), X(date) - 32, 43 + HeightPlot);
            }
            if (ShowPlanned) Line(dc, p => p.Planned, Color.FromRgb(65, 151, 201), false, true);
            if (ShowEarned) Line(dc, p => p.Earned, Color.FromRgb(140, 147, 153), true, false);
            if (ShowSpent) Line(dc, p => p.Spent, Color.FromRgb(222, 99, 84), true, false);
            dc.DrawLine(new Pen(Ink, 1) { DashStyle = DashStyles.Dash }, new Point(X(Snapshot.Cut), 32), new Point(X(Snapshot.Cut), 34 + HeightPlot));
        }

        private void Line(DrawingContext dc, Func<CurvePoint, decimal?> value, Color color, bool dashed, bool fillArea)
        {
            var pts = new List<Point>();
            foreach (var row in Snapshot.Points)
            {
                var v = value(row);
                if (!v.HasValue) break;
                pts.Add(new Point(X(row.Date), Y(v.Value)));
            }
            if (pts.Count == 0) return;

            var brush = new SolidColorBrush(color);
            brush.Freeze();

            if (pts.Count == 1)
            {
                dc.DrawEllipse(brush, null, pts[0], 3.5, 3.5);
                return;
            }

            var tangents = ComputeMonotoneTangents(pts);

            if (fillArea)
            {
                var baselineY = 34 + HeightPlot;
                var area = new StreamGeometry();
                using (var ctx = area.Open())
                {
                    ctx.BeginFigure(new Point(pts[0].X, baselineY), true, true);
                    ctx.LineTo(pts[0], false, false);
                    AppendSmoothSegments(ctx, pts, tangents, false);
                    ctx.LineTo(new Point(pts[pts.Count - 1].X, baselineY), false, false);
                }
                area.Freeze();
                var fillBrush = new SolidColorBrush(Color.FromArgb(24, color.R, color.G, color.B));
                fillBrush.Freeze();
                dc.DrawGeometry(fillBrush, null, area);
            }

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(pts[0], false, false);
                AppendSmoothSegments(ctx, pts, tangents, true);
            }
            geometry.Freeze();

            var pen = new Pen(brush, dashed ? 2.4 : 2.8)
            {
                DashStyle = dashed ? (color.R == 140 ? DashStyles.Dash : DashStyles.Dot) : DashStyles.Solid,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            dc.DrawGeometry(null, pen, geometry);
            dc.DrawEllipse(brush, null, pts[pts.Count - 1], 3.5, 3.5);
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

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (Snapshot == null || Snapshot.Points == null || Snapshot.Points.Count == 0) return;
            var points = Snapshot.Points;
            var ratio = Math.Max(0, Math.Min(1, (e.GetPosition(this).X - 100) / WidthPlot));
            var target = points[0].Date.AddDays((points[points.Count - 1].Date - points[0].Date).TotalDays * ratio);
            var low = 0;
            var high = points.Count - 1;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (points[middle].Date < target) low = middle + 1;
                else high = middle;
            }
            if (low > 0 && target - points[low - 1].Date <= points[low].Date - target) low--;
            var p = points[low];
            var details = new System.Collections.Generic.List<string> { p.Date.ToString("dd MMM yyyy") };
            if (ShowPlanned) details.Add("Programa: " + Mx.Money(p.Planned));
            if (ShowEarned) details.Add("Ejecutado: " + (p.Earned.HasValue ? Mx.Money(p.Earned.Value) : "Después del corte"));
            if (ShowSpent) details.Add("Gastos: " + (p.Spent.HasValue ? Mx.Money(p.Spent.Value) : "Después del corte"));
            ToolTip = string.Join("\n", details);
        }
    }
}
