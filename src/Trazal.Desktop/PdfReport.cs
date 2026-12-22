using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    public static class PdfReport
    {
        public static void Write(WorkReport report, string path) => WorkReport.WriteAtomically(path, temp =>
        {
            using (var writer = new Writer(report))
            {
                writer.Create();
                writer.Document.Save(temp);
            }
        });

        private sealed class Writer : IDisposable
        {
            private static readonly CultureInfo EsMx = Mx.Culture;

            // Paleta alineada con Styles.xaml (tema claro de impresión)
            private static readonly XColor ColorCanvas = XColor.FromArgb(250, 250, 246);
            private static readonly XColor ColorSurface = XColor.FromArgb(255, 255, 255);
            private static readonly XColor ColorInk = XColor.FromArgb(48, 52, 43);
            private static readonly XColor ColorMuted = XColor.FromArgb(105, 114, 93);
            private static readonly XColor ColorLine = XColor.FromArgb(221, 226, 210);
            private static readonly XColor ColorRowLine = XColor.FromArgb(234, 237, 226);
            private static readonly XColor ColorTint = XColor.FromArgb(242, 244, 233);
            private static readonly XColor ColorAccentSoft = XColor.FromArgb(251, 237, 170);
            private static readonly XColor ColorYellow = XColor.FromArgb(244, 216, 67);
            private static readonly XColor ColorInkOnYellow = XColor.FromArgb(40, 40, 32);
            private static readonly XColor ColorSuccess = XColor.FromArgb(59, 105, 41);
            private static readonly XColor ColorSuccessSoft = XColor.FromArgb(229, 240, 223);
            private static readonly XColor ColorDanger = XColor.FromArgb(162, 59, 41);
            private static readonly XColor ColorDangerSoft = XColor.FromArgb(250, 234, 230);
            private static readonly XColor ColorPlanned = XColor.FromArgb(42, 120, 214);
            private static readonly XColor ColorEarned = XColor.FromArgb(25, 169, 116);
            private static readonly XColor ColorSpent = XColor.FromArgb(210, 67, 12);

            public PdfDocument Document { get; } = new PdfDocument();

            private readonly WorkReport report;
            private readonly DateTime generatedAt = DateTime.Now;
            private XGraphics g;

            // Tipografía consistente
            private readonly XFont fontBrand = new XFont("Segoe UI", 10, XFontStyleEx.Bold);
            private readonly XFont fontTitle = new XFont("Segoe UI", 18, XFontStyleEx.Bold);
            private readonly XFont fontSectionTitle = new XFont("Segoe UI", 15, XFontStyleEx.Bold);
            private readonly XFont fontCardTitle = new XFont("Segoe UI", 10.5, XFontStyleEx.Bold);
            private readonly XFont fontKpiValue = new XFont("Segoe UI", 17, XFontStyleEx.Bold);
            private readonly XFont fontKpiLabel = new XFont("Segoe UI", 8.5, XFontStyleEx.Bold);
            private readonly XFont fontNormal = new XFont("Segoe UI", 9.5, XFontStyleEx.Regular);
            private readonly XFont fontBold = new XFont("Segoe UI", 9.5, XFontStyleEx.Bold);
            private readonly XFont fontSmall = new XFont("Segoe UI", 8.5, XFontStyleEx.Regular);
            private readonly XFont fontSmallBold = new XFont("Segoe UI", 8.5, XFontStyleEx.Bold);
            private readonly XFont fontMicro = new XFont("Segoe UI", 7.8, XFontStyleEx.Regular);
            private readonly XFont fontMicroBold = new XFont("Segoe UI", 7.8, XFontStyleEx.Bold);

            // Brochas y plumas reutilizables
            private readonly XBrush brushSurface = new XSolidBrush(ColorSurface);
            private readonly XBrush brushCanvas = new XSolidBrush(ColorCanvas);
            private readonly XBrush brushInk = new XSolidBrush(ColorInk);
            private readonly XBrush brushMuted = new XSolidBrush(ColorMuted);
            private readonly XBrush brushTint = new XSolidBrush(ColorTint);
            private readonly XBrush brushAccentSoft = new XSolidBrush(ColorAccentSoft);
            private readonly XBrush brushYellow = new XSolidBrush(ColorYellow);
            private readonly XBrush brushInkOnYellow = new XSolidBrush(ColorInkOnYellow);
            private readonly XBrush brushSuccess = new XSolidBrush(ColorSuccess);
            private readonly XBrush brushSuccessSoft = new XSolidBrush(ColorSuccessSoft);
            private readonly XBrush brushDanger = new XSolidBrush(ColorDanger);
            private readonly XBrush brushDangerSoft = new XSolidBrush(ColorDangerSoft);
            private readonly XBrush brushPlanned = new XSolidBrush(ColorPlanned);
            private readonly XBrush brushEarned = new XSolidBrush(ColorEarned);
            private readonly XBrush brushSpent = new XSolidBrush(ColorSpent);

            private readonly XPen penLine = new XPen(ColorLine, 0.75);
            private readonly XPen penRowLine = new XPen(ColorRowLine, 0.5);
            private readonly XPen penGridLine = new XPen(XColor.FromArgb(232, 236, 224), 0.6);

            private const double MarginX = 34;
            private const double FooterTopOffset = 34;
            private double contentWidth;
            private double pageWidth;
            private double pageHeight;
            private double y;

            public Writer(WorkReport report)
            {
                this.report = report;
                Document.Info.Title = "Trazal · " + report.Work.Title;
                Document.Info.Author = "Trazal";
                Document.Info.Subject = "Reporte de control de obra y Curva S";
            }

            public void Create()
            {
                DrawDashboardPage();
                foreach (var table in report.Tables)
                    DrawTablePage(table);

                StampPageNumbers();
            }

            private void NewPage(string title, bool isDashboard = false)
            {
                g?.Dispose();
                var page = Document.AddPage();
                page.Size = PageSize.A4;
                page.Orientation = PageOrientation.Landscape;
                pageWidth = page.Width.Point;
                pageHeight = page.Height.Point;
                contentWidth = pageWidth - MarginX * 2;
                g = XGraphics.FromPdfPage(page);

                // Banda superior sutil de marca
                g.DrawRectangle(brushYellow, 0, 0, pageWidth, 4);

                double top = 18;
                DrawBrandMark(MarginX, top);
                DrawText("TRAZAL", fontBrand, brushInk, MarginX + 24, top + 1, 80, 14, XStringFormats.CenterLeft);
                DrawText("·  CONTROL DE OBRA", fontMicroBold, brushMuted, MarginX + 68, top + 1.5, 160, 14, XStringFormats.CenterLeft);

                // Insignias de estado y fecha de corte alineadas a la derecha
                string cutLabel = "Corte: " + report.Performance.Cut.ToString("dd/MM/yyyy", EsMx);
                string statusLabel = report.Frozen ? "Programa fijado" : "Borrador";
                double cutPillW = MeasureWidth(cutLabel, fontMicroBold) + 18;
                double statusPillW = MeasureWidth(statusLabel, fontMicroBold) + 18;
                double pillH = 18;
                double cutX = pageWidth - MarginX - cutPillW;
                double statusX = cutX - 8 - statusPillW;

                DrawPill(statusX, top, statusPillW, pillH,
                    report.Frozen ? brushSuccessSoft : brushAccentSoft,
                    report.Frozen ? brushSuccess : brushInkOnYellow,
                    statusLabel);
                DrawPill(cutX, top, cutPillW, pillH, brushTint, brushInk, cutLabel, penLine);

                // Título principal y subtítulo de obra
                double titleY = top + 24;
                var titleFont = isDashboard ? fontTitle : fontSectionTitle;
                DrawText(title, titleFont, brushInk, MarginX, titleY, contentWidth, titleFont.Size + 8, XStringFormats.TopLeft);

                string workMeta = report.Work.Title
                    + "  ·  " + report.Work.Type
                    + "  ·  Periodo: " + report.Work.StartDate.ToString("dd/MM/yyyy", EsMx) + " – " + report.Work.EndDate.ToString("dd/MM/yyyy", EsMx)
                    + "  ·  MXN sin IVA";
                var metaLines = Wrap(workMeta, fontSmall, contentWidth);
                double metaY = titleY + titleFont.Size + 7;
                for (int i = 0; i < Math.Min(2, metaLines.Count); i++)
                {
                    DrawText(metaLines[i], fontSmall, brushMuted, MarginX, metaY, contentWidth, 12, XStringFormats.TopLeft);
                    metaY += 12;
                }

                double dividerY = metaY + 5;
                g.DrawLine(penLine, MarginX, dividerY, pageWidth - MarginX, dividerY);
                y = dividerY + 12;

                // Pie de página (la numeración "Página X de Y" se estampa al final)
                double footerY = pageHeight - FooterTopOffset;
                g.DrawLine(penRowLine, MarginX, footerY, pageWidth - MarginX, footerY);
                DrawText("Trazal · Reporte de control de obra · Generado el " + generatedAt.ToString("dd/MM/yyyy HH:mm", EsMx),
                    fontMicro, brushMuted, MarginX, footerY + 6, contentWidth - 110, 14, XStringFormats.TopLeft);
            }

            private void DrawBrandMark(double x, double top)
            {
                g.DrawRoundedRectangle(brushYellow, x, top, 18, 18, 4, 4);
                // Símbolo geométrico de Trazal
                g.DrawRectangle(brushInkOnYellow, x + 3.5, top + 3.5, 11, 3);
                g.DrawRectangle(brushInkOnYellow, x + 7.2, top + 7.8, 3.3, 6.7);
                g.DrawRectangle(brushInkOnYellow, x + 11.4, top + 7.8, 3.1, 3.1);
            }

            private void DrawPill(double x, double top, double w, double h, XBrush bg, XBrush fg, string text, XPen border = null)
            {
                if (border != null)
                    g.DrawRoundedRectangle(border, bg, x, top, w, h, 5, 5);
                else
                    g.DrawRoundedRectangle(bg, x, top, w, h, 5, 5);
                DrawText(text, fontMicroBold, fg, x, top, w, h, XStringFormats.Center);
            }

            private void DrawDashboardPage()
            {
                NewPage("Curva S y desempeño", isDashboard: true);
                var p = report.Performance;
                var totalBudget = p.Points.Count > 0 ? p.Points.Last().Planned : 0m;

                // 1. Fila de 4 tarjetas KPI
                double gap = 12;
                double cardW = (contentWidth - gap * 3) / 4.0;
                double cardH = 74;

                string pvDisplay = report.Frozen ? Money(p.Planned) : "Sin línea base";
                string pvNote = !report.Frozen
                    ? "Fija el programa para habilitar PV"
                    : totalBudget > 0 ? (p.Planned / totalBudget * 100m).ToString("0.#", EsMx) + " % del presupuesto base" : "Programa base aprobado";

                string evDisplay = report.Frozen && p.HasProgress ? Money(p.Earned) : "Sin avances";
                string evNote = !report.Frozen
                    ? "Requiere línea base aprobada"
                    : p.Percent.HasValue ? "Avance físico global: " + p.Percent.Value.ToString("0.#", EsMx) + " %" : "Sin mediciones al corte";

                string acDisplay = Money(p.Spent);
                string acNote = totalBudget > 0
                    ? (p.Spent / totalBudget * 100m).ToString("0.#", EsMx) + " % del presupuesto base"
                    : "Gastos acumulados sin IVA";

                DrawKpiCard(MarginX, y, cardW, cardH, ColorPlanned, report.Frozen ? "PROGRAMA · PV" : "BORRADOR · PV", pvDisplay, pvNote);
                DrawKpiCard(MarginX + (cardW + gap), y, cardW, cardH, ColorEarned, "EJECUTADO · EV", evDisplay, evNote);
                DrawKpiCard(MarginX + (cardW + gap) * 2, y, cardW, cardH, ColorSpent, "GASTOS · AC", acDisplay, acNote);
                DrawPerformanceIndexCard(MarginX + (cardW + gap) * 3, y, cardW, cardH, p);

                y += cardH + 12;

                // 2. Calcular espacio exacto para nota metodológica al pie y dedicar todo el resto al gráfico
                var methodLines = Wrap(WorkReport.Method, fontMicro, contentWidth - 26);
                double methodBoxH = Math.Max(34, methodLines.Count * 10.5 + 14);
                double footerLimit = pageHeight - FooterTopOffset - 10;
                double chartH = Math.Max(185, footerLimit - y - methodBoxH - 10);

                DrawChartCard(MarginX, y, contentWidth, chartH);
                y += chartH + 10;

                // 3. Nota metodológica en tarjeta sutil
                g.DrawRoundedRectangle(penLine, brushTint, MarginX, y, contentWidth, methodBoxH, 6, 6);
                g.DrawRoundedRectangle(brushYellow, MarginX, y, 4, methodBoxH, 2, 2);
                double my = y + 7;
                foreach (var line in methodLines)
                {
                    DrawText(line, fontMicro, brushMuted, MarginX + 14, my, contentWidth - 24, 11, XStringFormats.TopLeft);
                    my += 10.5;
                }
            }

            private void DrawKpiCard(double x, double top, double w, double h, XColor accent, string label, string value, string note)
            {
                g.DrawRoundedRectangle(penLine, brushSurface, x, top, w, h, 8, 8);
                g.DrawRoundedRectangle(new XSolidBrush(accent), x + 12, top + 10, 22, 3, 1.5, 1.5);
                DrawText(label, fontKpiLabel, brushMuted, x + 12, top + 17, w - 24, 12, XStringFormats.TopLeft);

                var valueFont = MeasureWidth(value, fontKpiValue) > w - 24 ? new XFont("Segoe UI", 13.5, XFontStyleEx.Bold) : fontKpiValue;
                DrawText(value, valueFont, brushInk, x + 12, top + 31, w - 24, 22, XStringFormats.TopLeft);
                DrawText(note, fontMicro, brushMuted, x + 12, top + h - 17, w - 24, 12, XStringFormats.TopLeft);
            }

            private void DrawPerformanceIndexCard(double x, double top, double w, double h, PerformanceSnapshot p)
            {
                g.DrawRoundedRectangle(penLine, brushTint, x, top, w, h, 8, 8);
                DrawText("ÍNDICES AL CORTE", fontKpiLabel, brushMuted, x + 12, top + 10, w - 24, 12, XStringFormats.TopLeft);

                string spiText = report.Frozen ? PerformanceViewModel.Ratio(p.Spi) : "Sin base";
                string cpiText = report.Frozen ? PerformanceViewModel.Ratio(p.Cpi) : "Sin base";

                // Fila SPI
                DrawText("Tiempo (SPI):", fontSmall, brushMuted, x + 12, top + 26, 72, 14, XStringFormats.CenterLeft);
                DrawText(spiText, fontBold, brushInk, x + 80, top + 26, 52, 14, XStringFormats.CenterLeft);
                if (report.Frozen && p.Spi.HasValue)
                {
                    bool alert = PerformanceSnapshot.IsLow(p.Spi);
                    bool positive = p.Spi.Value > 1.005m;
                    string badge = alert ? "Atrasado" : positive ? "Adelantado" : "En plazo";
                    var bg = alert ? brushDangerSoft : positive ? brushSuccessSoft : brushSurface;
                    var fg = alert ? brushDanger : positive ? brushSuccess : brushMuted;
                    DrawPill(x + w - 66, top + 25.5, 56, 15, bg, fg, badge);
                }

                // Fila CPI
                DrawText("Costo (CPI):", fontSmall, brushMuted, x + 12, top + 44, 72, 14, XStringFormats.CenterLeft);
                DrawText(cpiText, fontBold, brushInk, x + 80, top + 44, 52, 14, XStringFormats.CenterLeft);
                if (report.Frozen && p.Cpi.HasValue)
                {
                    bool alert = PerformanceSnapshot.IsLow(p.Cpi);
                    bool positive = p.Cpi.Value > 1.005m;
                    string badge = alert ? "Sobrecosto" : positive ? "Favorable" : "En costo";
                    var bg = alert ? brushDangerSoft : positive ? brushSuccessSoft : brushSurface;
                    var fg = alert ? brushDanger : positive ? brushSuccess : brushMuted;
                    DrawPill(x + w - 66, top + 43.5, 56, 15, bg, fg, badge);
                }

                string varianceNote = report.Frozen && p.HasProgress
                    ? "SV: " + SignedMoney(p.Earned - p.Planned) + "  ·  CV: " + SignedMoney(p.Earned - p.Spent)
                    : "CPI orientativo · importes sin IVA";
                DrawText(varianceNote, fontMicro, brushMuted, x + 12, top + h - 14, w - 24, 11, XStringFormats.TopLeft);
            }

            private void DrawChartCard(double left, double top, double w, double h)
            {
                g.DrawRoundedRectangle(penLine, brushSurface, left, top, w, h, 8, 8);

                // Encabezado dentro de la tarjeta del gráfico
                DrawText("Curva S acumulada por día", fontCardTitle, brushInk, left + 16, top + 11, 240, 16, XStringFormats.TopLeft);

                var p = report.Performance;
                var legendItems = new[]
                {
                    new { Label = report.Frozen ? "Programa · PV" : "Borrador · PV", Color = ColorPlanned, Dash = XDashStyle.Solid, Visible = p.HasProgram },
                    new { Label = "Ejecutado · EV", Color = ColorEarned, Dash = XDashStyle.Dash, Visible = report.Frozen && p.HasProgress },
                    new { Label = "Gastos · AC", Color = ColorSpent, Dash = XDashStyle.Dot, Visible = p.HasExpenses }
                };

                double lx = left + w - 16;
                for (int i = legendItems.Length - 1; i >= 0; i--)
                {
                    var item = legendItems[i];
                    double labelW = MeasureWidth(item.Label, fontMicroBold);
                    lx -= labelW;
                    DrawText(item.Label, fontMicroBold, item.Visible ? brushInk : brushMuted, lx, top + 12, labelW + 2, 14, XStringFormats.CenterLeft);
                    lx -= 22;
                    var swatchPen = new XPen(item.Color, 2.0) { DashStyle = item.Dash, LineCap = XLineCap.Round };
                    g.DrawLine(swatchPen, lx, top + 19, lx + 16, top + 19);
                    lx -= 16;
                }

                if (p.Points == null || p.Points.Count == 0)
                {
                    DrawText("Aún no hay puntos suficientes para trazar la Curva S en este corte.",
                        fontNormal, brushMuted, left + 16, top + h / 2 - 8, w - 32, 20, XStringFormats.Center);
                    return;
                }

                double plotLeft = left + 76;
                double plotTop = top + 38;
                double plotWidth = w - 98;
                double plotHeight = h - 66;
                double baselineY = plotTop + plotHeight;

                var points = p.RelevantPoints(report.Work.EndDate);
                // Si el corte es muy posterior al término, su línea va al borde y la curva conserva su tamaño.
                if (points.Count > 2 && (points[points.Count - 1].Date - points[points.Count - 2].Date).Days > 1) points = points.Take(points.Count - 1).ToList();
                var first = points[0].Date;
                var last = points[points.Count - 1].Date;
                double span = Math.Max(1.0, (last - first).TotalDays);

                bool showPlanned = report.Frozen && p.HasProgram;
                bool showEarned = report.Frozen && p.HasProgress;
                bool showSpent = p.HasExpenses;

                var ticks = ChartScale.Money(points.Max(v => Math.Max(
                    showPlanned ? v.Planned : 0m,
                    Math.Max(showEarned ? (v.Earned ?? 0m) : 0m, showSpent ? (v.Spent ?? 0m) : 0m))));
                decimal maxVal = ticks[ticks.Length - 1];

                Func<DateTime, double> mapX = d => plotLeft + (d - first).TotalDays / span * plotWidth;
                Func<decimal, double> mapY = v => plotTop + plotHeight * (1.0 - (double)(v / maxVal));

                // Rejilla horizontal y etiquetas Y alineadas a la derecha
                for (int i = 0; i < ticks.Length; i++)
                {
                    decimal tickValue = ticks[i];
                    double ty = mapY(tickValue);
                    g.DrawLine(i == 0 ? penLine : penGridLine, plotLeft, ty, plotLeft + plotWidth, ty);
                    DrawText(ChartScale.Label(tickValue, maxVal), fontMicro, brushMuted, left + 8, ty - 6, plotLeft - left - 16, 12, XStringFormats.CenterRight);
                }

                // Etiquetas de fecha en eje X centradas
                int tickCount = Math.Min(6, Math.Max(1, (int)Math.Round(span)));
                for (int i = 0; i <= tickCount; i++)
                {
                    var d = first.AddDays(span * i / tickCount);
                    double tx = mapX(d);
                    g.DrawLine(penLine, tx, baselineY, tx, baselineY + 3);
                    var align = i == 0 ? XStringFormats.TopLeft : i == tickCount ? XStringFormats.TopRight : XStringFormats.TopCenter;
                    double boxX = i == 0 ? tx : i == tickCount ? tx - 56 : tx - 28;
                    DrawText(d.ToString("dd/MM/yy", EsMx), fontMicro, brushMuted, boxX, baselineY + 5, 56, 12, align);
                }

                // Series suaves con interpolación cúbica monótona (igual a CurveChart.cs)
                if (showPlanned) DrawSmoothSeries(points, v => v.Planned, mapX, mapY, baselineY, ColorPlanned, XDashStyle.Solid, fillArea: true);
                if (showEarned) DrawSmoothSeries(points, v => v.Earned, mapX, mapY, baselineY, ColorEarned, XDashStyle.Dash, fillArea: false);
                if (showSpent) DrawSmoothSeries(points, v => v.Spent, mapX, mapY, baselineY, ColorSpent, XDashStyle.Dot, fillArea: false);

                // Línea vertical de fecha de corte + etiqueta
                double cutX = Math.Max(plotLeft, Math.Min(plotLeft + plotWidth, mapX(p.Cut)));
                var cutPen = new XPen(ColorMuted, 1.0) { DashStyle = XDashStyle.Dash };
                g.DrawLine(cutPen, cutX, plotTop, cutX, baselineY);
                string cutTag = "Corte " + p.Cut.ToString("dd/MM/yy", EsMx);
                double tagW = MeasureWidth(cutTag, fontMicroBold) + 12;
                double tagX = Math.Max(plotLeft, Math.Min(plotLeft + plotWidth - tagW, cutX - tagW / 2.0));
                DrawPill(tagX, plotTop - 13, tagW, 14, brushTint, brushInk, cutTag, penLine);
            }

            private void DrawSmoothSeries(
                IList<CurvePoint> points,
                Func<CurvePoint, decimal?> selector,
                Func<DateTime, double> mapX,
                Func<decimal, double> mapY,
                double baselineY,
                XColor color,
                XDashStyle dashStyle,
                bool fillArea)
            {
                var coords = new List<XPoint>();
                foreach (var row in points)
                {
                    var v = selector(row);
                    if (!v.HasValue) break;
                    coords.Add(new XPoint(mapX(row.Date), mapY(v.Value)));
                }
                if (coords.Count == 0) return;

                var dotBrush = new XSolidBrush(color);
                if (coords.Count == 1)
                {
                    g.DrawEllipse(dotBrush, coords[0].X - 3, coords[0].Y - 3, 6, 6);
                    return;
                }

                var tangents = ComputeMonotoneTangents(coords);

                if (fillArea)
                {
                    var areaPath = new XGraphicsPath();
                    areaPath.AddLine(coords[0].X, baselineY, coords[0].X, coords[0].Y);
                    AppendSmoothBeziers(areaPath, coords, tangents);
                    areaPath.AddLine(coords[coords.Count - 1].X, coords[coords.Count - 1].Y, coords[coords.Count - 1].X, baselineY);
                    areaPath.CloseFigure();
                    g.DrawPath(new XSolidBrush(XColor.FromArgb(24, color.R, color.G, color.B)), areaPath);
                }

                var linePath = new XGraphicsPath();
                AppendSmoothBeziers(linePath, coords, tangents);
                var pen = new XPen(color, dashStyle == XDashStyle.Solid ? 2.2 : 1.9)
                {
                    DashStyle = dashStyle,
                    LineCap = XLineCap.Round,
                    LineJoin = XLineJoin.Round
                };
                g.DrawPath(pen, linePath);

                var last = coords[coords.Count - 1];
                g.DrawEllipse(dotBrush, last.X - 3, last.Y - 3, 6, 6);
            }

            private static double[] ComputeMonotoneTangents(List<XPoint> pts)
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
                    t[i] = m[i - 1] * m[i] <= 0 ? 0 : 2.0 / (1.0 / m[i - 1] + 1.0 / m[i]);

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

            private static void AppendSmoothBeziers(XGraphicsPath path, List<XPoint> pts, double[] tangents)
            {
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    double step = (pts[i + 1].X - pts[i].X) / 3.0;
                    var cp1 = new XPoint(pts[i].X + step, pts[i].Y + tangents[i] * step);
                    var cp2 = new XPoint(pts[i + 1].X - step, pts[i + 1].Y - tangents[i + 1] * step);
                    path.AddBezier(pts[i], cp1, cp2, pts[i + 1]);
                }
            }

            private enum ColumnKind
            {
                Text,
                Centered,
                Currency,
                Percent,
                Quantity
            }

            private static ColumnKind ClassifyColumn(string header)
            {
                if (string.IsNullOrEmpty(header)) return ColumnKind.Text;
                var h = header.ToLowerInvariant();
                if (h.Contains("iva (%)") || h.Contains("(%)")) return ColumnKind.Percent;
                if (h.Contains("importe") || h.Contains("unitario") || h.Contains("sin iva") || h.Contains("iva (mxn)") || h.Contains("total") || h.Contains("ejecutado"))
                    return ColumnKind.Currency;
                if (h.Contains("cantidad") || h.Contains("acumulado")) return ColumnKind.Quantity;
                if (h == "fecha" || h == "inicio" || h == "término" || h == "unidad") return ColumnKind.Centered;
                return ColumnKind.Text;
            }

            private static bool IsSummaryCurrencyRow(string label)
            {
                if (string.IsNullOrEmpty(label)) return false;
                var l = label.ToLowerInvariant();
                return l.Contains("presupuesto") || l.Contains("programado") || l.Contains("ejecutado")
                    || l.Contains("gastos") || l.Contains("iva") || l.Contains("costo")
                    || l.Contains("indirectos") || l.Contains("por clasificar") || l.Contains("cobros") || l.Contains("neto");
            }

            private static bool IsSummaryRatioRow(string label)
            {
                if (string.IsNullOrEmpty(label)) return false;
                return label.StartsWith("SPI", StringComparison.OrdinalIgnoreCase)
                    || label.StartsWith("CPI", StringComparison.OrdinalIgnoreCase);
            }

            private static string FormatCell(ReportTable table, int colIndex, object[] row)
            {
                var value = row[colIndex];
                if (value == null) return "—";
                if (value is DateTime dt) return dt.ToString("dd/MM/yyyy", EsMx);

                if (value is decimal dec)
                {
                    if (table.Name == "Resumen" && colIndex == 1)
                    {
                        var rowLabel = Convert.ToString(row[0]);
                        if (IsSummaryCurrencyRow(rowLabel)) return Money(dec);
                        if (IsSummaryRatioRow(rowLabel)) return dec.ToString("0.00", EsMx);
                    }

                    switch (ClassifyColumn(table.Headers[colIndex]))
                    {
                        case ColumnKind.Currency: return Money(dec);
                        case ColumnKind.Percent: return dec.ToString("0.##", EsMx) + " %";
                        case ColumnKind.Quantity: return dec.ToString("#,##0.####", EsMx);
                        default: return dec.ToString("#,##0.00##", EsMx);
                    }
                }

                var text = Convert.ToString(value);
                if (string.IsNullOrWhiteSpace(text)) return "—";
                if (table.Name == "Resumen" && colIndex == 1)
                    text = text.Replace("editar este Excel no modifica Trazal.", "este documento es solo de consulta y no modifica Trazal.");
                return text;
            }

            private void DrawTablePage(ReportTable table)
            {
                NewPage(table.Name);

                double totalWeight = table.Widths.Sum();
                var widths = table.Widths.Select(w => w / totalWeight * contentWidth).ToArray();
                var kinds = table.Headers.Select(ClassifyColumn).ToArray();
                double cellPadX = 8;
                double lineH = 11.5;

                var headerWrapped = table.Headers.Select((h, i) => Wrap(h, fontSmallBold, widths[i] - cellPadX * 2)).ToArray();
                double headerHeight = Math.Max(28, headerWrapped.Max(l => l.Count) * lineH + 12);

                double tableSectionTop = y;
                double bottomLimit = pageHeight - FooterTopOffset - 12;

                Action drawHeaders = () =>
                {
                    tableSectionTop = y;
                    g.DrawRectangle(brushTint, MarginX, y, contentWidth, headerHeight);
                    g.DrawRectangle(brushYellow, MarginX, y, contentWidth, 2.2);
                    g.DrawLine(penLine, MarginX, y + headerHeight, MarginX + contentWidth, y + headerHeight);

                    double x = MarginX;
                    for (int i = 0; i < widths.Length; i++)
                    {
                        var lines = headerWrapped[i];
                        double blockH = lines.Count * lineH;
                        double ty = y + (headerHeight - blockH) / 2.0 + 1;
                        var align = HeaderAlignment(kinds[i]);
                        foreach (var line in lines)
                        {
                            DrawText(line, fontSmallBold, brushInk, x + cellPadX, ty, widths[i] - cellPadX * 2, lineH, align);
                            ty += lineH;
                        }
                        x += widths[i];
                    }
                    y += headerHeight;
                };

                Action closeTableBox = () =>
                {
                    if (y > tableSectionTop)
                        g.DrawRectangle(penLine, MarginX, tableSectionTop, contentWidth, y - tableSectionTop);
                };

                if (table.Rows.Count == 0)
                {
                    drawHeaders();
                    double emptyH = 44;
                    g.DrawRectangle(brushSurface, MarginX, y, contentWidth, emptyH);
                    DrawText("Sin registros para este corte.", fontNormal, brushMuted, MarginX, y, contentWidth, emptyH, XStringFormats.Center);
                    y += emptyH;
                    closeTableBox();
                    return;
                }

                drawHeaders();

                int rowIndex = 0;
                foreach (var row in table.Rows)
                {
                    var formatted = new string[row.Length];
                    var wrapped = new List<string>[row.Length];
                    for (int i = 0; i < row.Length; i++)
                    {
                        formatted[i] = FormatCell(table, i, row);
                        var cellFont = CellFont(table, i, kinds[i]);
                        wrapped[i] = Wrap(formatted[i], cellFont, widths[i] - cellPadX * 2);
                    }

                    double minRowH = table.Name == "Resumen" ? 18 : 24;
                    double padY = table.Name == "Resumen" ? 5 : 10;
                    double rowHeight = Math.Max(minRowH, wrapped.Max(l => l.Count) * lineH + padY);
                    if (y + rowHeight > bottomLimit)
                    {
                        closeTableBox();
                        NewPage(table.Name + " · continuación");
                        drawHeaders();
                    }

                    g.DrawRectangle(rowIndex % 2 == 0 ? brushSurface : brushCanvas, MarginX, y, contentWidth, rowHeight);

                    double x = MarginX;
                    for (int i = 0; i < row.Length; i++)
                    {
                        var cellFont = CellFont(table, i, kinds[i]);
                        var cellBrush = (table.Name == "Resumen" && i == 0) ? brushInk : (kinds[i] == ColumnKind.Centered ? brushMuted : brushInk);
                        var align = CellAlignment(table, i, row, kinds[i]);
                        var lines = wrapped[i];
                        double blockH = lines.Count * lineH;
                        double ty = y + (rowHeight - blockH) / 2.0;
                        foreach (var line in lines)
                        {
                            DrawText(line, cellFont, cellBrush, x + cellPadX, ty, widths[i] - cellPadX * 2, lineH, align);
                            ty += lineH;
                        }
                        x += widths[i];
                    }

                    y += rowHeight;
                    g.DrawLine(penRowLine, MarginX, y, MarginX + contentWidth, y);
                    rowIndex++;
                }

                // Fila de totales para tablas financieras
                if (ShouldRenderTotalsRow(table))
                {
                    double totalsH = 26;
                    if (y + totalsH > bottomLimit)
                    {
                        closeTableBox();
                        NewPage(table.Name + " · totales");
                        drawHeaders();
                    }

                    g.DrawRectangle(brushAccentSoft, MarginX, y, contentWidth, totalsH);
                    g.DrawLine(penLine, MarginX, y, MarginX + contentWidth, y);

                    double x = MarginX;
                    for (int i = 0; i < widths.Length; i++)
                    {
                        if (i == 0)
                        {
                            DrawText("TOTAL (" + table.Rows.Count + ")", fontSmallBold, brushInkOnYellow, x + cellPadX, y, widths[i] - cellPadX * 2, totalsH, XStringFormats.CenterLeft);
                        }
                        else if (IsSummableCurrencyColumn(table.Headers[i]))
                        {
                            decimal sum = table.Rows.Where(r => r[i] is decimal).Sum(r => (decimal)r[i]);
                            DrawText(Money(sum), fontSmallBold, brushInkOnYellow, x + cellPadX, y, widths[i] - cellPadX * 2, totalsH, XStringFormats.CenterRight);
                        }
                        x += widths[i];
                    }
                    y += totalsH;
                }

                closeTableBox();
            }

            private static bool ShouldRenderTotalsRow(ReportTable table)
                => table.Rows.Count > 0 && (table.Name == "Presupuesto" || table.Name == "Programa" || table.Name == "Gastos" || table.Name == "Por categoría" || table.Name == "Ingresos");

            private static bool IsSummableCurrencyColumn(string header)
            {
                if (string.IsNullOrEmpty(header)) return false;
                var h = header.ToLowerInvariant();
                if (h.Contains("unitario") || h.Contains("(%)")) return false;
                return h.Contains("importe") || h.Contains("sin iva") || h.Contains("iva (mxn)") || h.Contains("total");
            }

            private XFont CellFont(ReportTable table, int colIndex, ColumnKind kind)
            {
                if (table.Name == "Resumen" && colIndex == 0) return fontSmallBold;
                var h = table.Headers[colIndex].ToLowerInvariant();
                if (kind == ColumnKind.Currency && (h.Contains("importe") || h == "total" || h == "sin iva" || h.Contains("ejecutado")))
                    return fontSmallBold;
                return fontSmall;
            }

            private static XStringFormat HeaderAlignment(ColumnKind kind)
            {
                if (kind == ColumnKind.Currency || kind == ColumnKind.Quantity || kind == ColumnKind.Percent)
                    return XStringFormats.TopRight;
                if (kind == ColumnKind.Centered)
                    return XStringFormats.TopCenter;
                return XStringFormats.TopLeft;
            }

            private static XStringFormat CellAlignment(ReportTable table, int colIndex, object[] row, ColumnKind kind)
            {
                if (table.Name == "Resumen" && colIndex == 1)
                    return row[1] is decimal ? XStringFormats.TopRight : XStringFormats.TopLeft;

                if (kind == ColumnKind.Currency || kind == ColumnKind.Quantity || kind == ColumnKind.Percent)
                    return XStringFormats.TopRight;
                if (kind == ColumnKind.Centered)
                    return XStringFormats.TopCenter;
                return XStringFormats.TopLeft;
            }

            private void StampPageNumbers()
            {
                g?.Dispose();
                g = null;
                int total = Document.PageCount;
                for (int i = 0; i < total; i++)
                {
                    var page = Document.Pages[i];
                    using (var pg = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
                    {
                        double pw = page.Width.Point;
                        double ph = page.Height.Point;
                        double footerY = ph - FooterTopOffset;
                        pg.DrawString(
                            "Página " + (i + 1) + " de " + total,
                            fontMicroBold,
                            brushMuted,
                            new XRect(pw - MarginX - 110, footerY + 6, 110, 14),
                            XStringFormats.TopRight);
                    }
                }
            }

            private double MeasureWidth(string text, XFont font)
                => string.IsNullOrEmpty(text) ? 0 : g.MeasureString(text, font).Width;

            private void DrawText(string text, XFont font, XBrush brush, double x, double top, double w, double h, XStringFormat format)
            {
                if (string.IsNullOrEmpty(text)) return;
                g.DrawString(text, font, brush, new XRect(x, top, Math.Max(1, w), Math.Max(1, h)), format);
            }

            private List<string> Wrap(string text, XFont font, double max)
            {
                var lines = new List<string>();
                if (max <= 4)
                {
                    lines.Add(text ?? "");
                    return lines;
                }

                string line = "";
                foreach (var paragraph in (text ?? "").Replace("\r", "").Split('\n'))
                {
                    foreach (var word in paragraph.Split(' '))
                    {
                        var next = line.Length == 0 ? word : line + " " + word;
                        if (g.MeasureString(next, font).Width <= max)
                        {
                            line = next;
                            continue;
                        }
                        if (line.Length > 0)
                        {
                            lines.Add(line);
                            line = "";
                        }
                        foreach (var ch in word)
                        {
                            if (g.MeasureString(line + ch, font).Width > max && line.Length > 0)
                            {
                                lines.Add(line);
                                line = "";
                            }
                            line += ch;
                        }
                    }
                    lines.Add(line);
                    line = "";
                }
                if (lines.Count == 0) lines.Add("");
                return lines;
            }

            private static string Money(decimal value) => value.ToString("C2", EsMx);

            private static string SignedMoney(decimal value)
                => (value > 0 ? "+" : value < 0 ? "−" : "") + Math.Abs(value).ToString("C2", EsMx);

            public void Dispose()
            {
                g?.Dispose();
                Document.Dispose();
            }
        }
    }
}
