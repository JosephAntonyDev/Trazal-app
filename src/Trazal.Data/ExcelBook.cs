using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Trazal.Data
{
    /// <summary>Apariencia de una celda. Se crea una vez y se reutiliza; no se modifica después de usarla.</summary>
    internal sealed class CellStyle
    {
        public string Fill = "", Color = ExcelBook.Ink, Format = "General", Align = "", VAlign = "center", Bottom = "", Top = "", Side = "";
        public double Size = 10;
        public bool Bold, Wrap, Underline;
        public int Indent;

        public CellStyle With(Action<CellStyle> change) { var copy = (CellStyle)MemberwiseClone(); change(copy); return copy; }
        internal string FontKey => string.Join("|", Size.ToString(CultureInfo.InvariantCulture), Bold, Underline, Color);
        internal string BorderKey => string.Join("|", Side, Top, Bottom);
        internal string Key => string.Join("|", FontKey, Fill, BorderKey, Format, Align, VAlign, Wrap, Indent);
    }

    internal struct ExcelCell
    {
        public int Column;
        public object Value;
        public CellStyle Style;
        /// <summary>Solo la escribe Trazal. Los textos del usuario nunca se guardan como fórmula.</summary>
        public string Formula;
    }

    internal sealed class ExcelRow
    {
        public int Number;
        public double Height;
        public List<ExcelCell> Cells = new List<ExcelCell>();

        public ExcelRow Add(int column, object value, CellStyle style, string formula = null)
        {
            Cells.Add(new ExcelCell { Column = column, Value = value, Style = style, Formula = formula });
            return this;
        }
        /// <summary>Extiende el fondo o la línea de un renglón a las columnas que no llevan dato.</summary>
        public ExcelRow Fill(int from, int to, CellStyle style)
        {
            for (int c = from; c <= to; c++) Add(c, null, style);
            return this;
        }
    }

    internal sealed class ExcelSeries
    {
        public string Name, Color;
        public int Column;
        public List<decimal?> Values = new List<decimal?>();
        public bool Dashed;
    }

    /// <summary>Gráfica de líneas nativa de Excel: el usuario puede cambiarla o copiarla a una presentación.</summary>
    internal sealed class ExcelChart
    {
        public string Title = "";
        public int FromColumn, FromRow, ToColumn, ToRow;
        public int FirstRow, DateColumn;
        public List<DateTime> Dates = new List<DateTime>();
        public List<ExcelSeries> Series = new List<ExcelSeries>();
    }

    internal sealed class ExcelSheet
    {
        public string Name;
        public string Tab = "";
        public double[] Widths;
        public int FrozenRows, FrozenColumns, TitleRows;
        public bool Portrait;
        /// <summary>Escala de impresión. En 0 la hoja se ajusta al ancho del papel; un calendario se reparte en varias páginas.</summary>
        public int PrintScale;
        /// <summary>Rango con filtro, por ejemplo A4:H20.</summary>
        public string Filter = "";
        public List<ExcelRow> Rows = new List<ExcelRow>();
        public List<string> Merges = new List<string>();
        public List<KeyValuePair<string, string>> Links = new List<KeyValuePair<string, string>>();
        /// <summary>Barras dentro de la celda: rango y color. La barra llena equivale a 100 %.</summary>
        public List<KeyValuePair<string, string>> Bars = new List<KeyValuePair<string, string>>();
        /// <summary>Claves como «0007» son texto a propósito; así Excel no las marca como error.</summary>
        public string TextRange = "";
        public ExcelChart Chart;

        public ExcelRow Row(int number, double height = 0)
        {
            var row = new ExcelRow { Number = number, Height = height };
            Rows.Add(row);
            return row;
        }
        public string Reference => "'" + Name.Replace("'", "''") + "'";
    }

    /// <summary>Escribe un libro .xlsx sin depender de Office.</summary>
    internal sealed class ExcelBook
    {
        public const string Ink = "FF30342B";
        private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string Package = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string Types = "application/vnd.openxmlformats-officedocument.";
        private const string DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string SheetDrawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        private const string ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly Regex Escapes = new Regex("_(?=x[0-9A-Fa-f]{4}_)", RegexOptions.CultureInvariant);

        private readonly List<ExcelSheet> sheets = new List<ExcelSheet>();
        private static readonly Regex OptionalDecimals = new Regex(@"\.#+", RegexOptions.CultureInvariant);
        private readonly Dictionary<CellStyle, CellStyle> whole = new Dictionary<CellStyle, CellStyle>();
        private readonly Dictionary<CellStyle, int> known = new Dictionary<CellStyle, int>();
        private readonly Dictionary<string, int> formats = new Dictionary<string, int>();
        private readonly List<CellStyle> styles = new List<CellStyle>();
        private readonly Dictionary<string, int> keys = new Dictionary<string, int>();
        public string Title = "";
        public IEnumerable<ExcelSheet> Sheets => sheets;

        public ExcelBook() { Index(new CellStyle { Size = 11 }); }

        public ExcelSheet Add(string name, params double[] widths)
        {
            var sheet = new ExcelSheet { Name = name, Widths = widths };
            sheets.Add(sheet);
            return sheet;
        }

        public static string Column(int index)
        {
            var name = "";
            do { name = (char)('A' + index % 26) + name; index = index / 26 - 1; } while (index >= 0);
            return name;
        }
        public static string At(int column, int row) => Column(column) + row.ToString(Inv);
        public static string Range(int column, int row, int lastColumn, int lastRow) => At(column, row) + ":" + At(lastColumn, lastRow);

        /// <summary>Renglones que ocupa un texto al ajustarse al ancho de su columna.</summary>
        public static int Lines(string text, double width)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            // El ancho de columna se mide en ceros; el texto común ocupa algo menos por letra.
            var limit = Math.Max(4, Math.Floor(width * 1.08));
            var total = 0;
            foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
            {
                double used = 0;
                var lines = 1;
                foreach (var word in paragraph.Split(' '))
                {
                    var length = word.Length;
                    if (used > 0 && used + 1 + length > limit) { lines++; used = 0; }
                    while (length > limit) { lines++; length -= (int)limit; }
                    used += (used > 0 ? 1 : 0) + length;
                }
                total += lines;
            }
            return total;
        }

        // ---- Escritura ----
        public void Save(string path)
        {
            using (var file = File.Create(path))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                // Las hojas van primero: al escribirlas se descubre qué estilos usa el libro.
                for (int i = 0; i < sheets.Count; i++)
                {
                    var sheet = sheets[i]; var number = i + 1;
                    Part(zip, "xl/worksheets/sheet" + number + ".xml", w => Write(w, sheet));
                    if (sheet.Chart == null) continue;
                    Part(zip, "xl/worksheets/_rels/sheet" + number + ".xml.rels", w => Relations(w, new[] { "drawing", Office + "/drawing", "../drawings/drawing" + number + ".xml" }));
                    Part(zip, "xl/drawings/drawing" + number + ".xml", w => WriteDrawing(w, sheet.Chart));
                    Part(zip, "xl/drawings/_rels/drawing" + number + ".xml.rels", w => Relations(w, new[] { "chart", Office + "/chart", "../charts/chart" + number + ".xml" }));
                    Part(zip, "xl/charts/chart" + number + ".xml", w => WriteChart(w, sheet));
                }
                Part(zip, "xl/styles.xml", WriteStyles);
                Part(zip, "xl/workbook.xml", WriteWorkbook);
                Part(zip, "xl/_rels/workbook.xml.rels", w => Relations(w, new[] { new[] { "styles", Office + "/styles", "styles.xml" } }
                    .Concat(sheets.Select((s, i) => new[] { "rId" + (i + 1), Office + "/worksheet", "worksheets/sheet" + (i + 1) + ".xml" })).ToArray()));
                Part(zip, "docProps/core.xml", w =>
                {
                    const string dc = "http://purl.org/dc/elements/1.1/", terms = "http://purl.org/dc/terms/", xsi = "http://www.w3.org/2001/XMLSchema-instance";
                    w.WriteStartElement("cp", "coreProperties", "http://schemas.openxmlformats.org/package/2006/metadata/core-properties");
                    w.WriteElementString("dc", "title", dc, Clean(Title));
                    w.WriteElementString("dc", "creator", dc, "Trazal");
                    w.WriteStartElement("dcterms", "created", terms);
                    w.WriteAttributeString("xsi", "type", xsi, "dcterms:W3CDTF");
                    w.WriteString(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv));
                    w.WriteEndElement();
                    w.WriteEndElement();
                });
                Part(zip, "_rels/.rels", w => Relations(w,
                    new[] { "book", Office + "/officeDocument", "xl/workbook.xml" },
                    new[] { "core", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml" }));
                Part(zip, "[Content_Types].xml", WriteTypes);
            }
        }

        private static void Part(ZipArchive zip, string name, Action<XmlWriter> body)
        {
            using (var stream = zip.CreateEntry(name).Open())
            using (var w = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
            {
                w.WriteStartDocument(true);
                body(w);
                w.WriteEndDocument();
            }
        }

        private static void Empty(XmlWriter w, string tag, params string[] attributes) { Open(w, tag, attributes); w.WriteEndElement(); }
        private static void Open(XmlWriter w, string tag, params string[] attributes)
        {
            w.WriteStartElement(tag);
            for (int i = 0; i < attributes.Length; i += 2) w.WriteAttributeString(attributes[i], attributes[i + 1]);
        }
        private static void Relations(XmlWriter w, params string[][] items)
        {
            w.WriteStartElement("Relationships", Package);
            foreach (var item in items) Empty(w, "Relationship", "Id", item[0], "Type", item[1], "Target", item[2]);
            w.WriteEndElement();
        }

        private void WriteTypes(XmlWriter w)
        {
            w.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
            Empty(w, "Default", "Extension", "rels", "ContentType", "application/vnd.openxmlformats-package.relationships+xml");
            Empty(w, "Default", "Extension", "xml", "ContentType", "application/xml");
            Action<string, string> part = (name, type) => Empty(w, "Override", "PartName", name, "ContentType", type);
            part("/xl/workbook.xml", Types + "spreadsheetml.sheet.main+xml");
            part("/xl/styles.xml", Types + "spreadsheetml.styles+xml");
            part("/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
            for (int i = 1; i <= sheets.Count; i++)
            {
                part("/xl/worksheets/sheet" + i + ".xml", Types + "spreadsheetml.worksheet+xml");
                if (sheets[i - 1].Chart == null) continue;
                part("/xl/drawings/drawing" + i + ".xml", Types + "drawing+xml");
                part("/xl/charts/chart" + i + ".xml", Types + "drawingml.chart+xml");
            }
            w.WriteEndElement();
        }

        private void WriteWorkbook(XmlWriter w)
        {
            w.WriteStartElement("workbook", Main);
            w.WriteAttributeString("xmlns", "r", null, Office);
            Open(w, "bookViews"); Empty(w, "workbookView", "xWindow", "0", "yWindow", "0", "windowWidth", "24000", "windowHeight", "12000", "tabRatio", "850"); w.WriteEndElement();
            w.WriteStartElement("sheets");
            for (int i = 0; i < sheets.Count; i++)
            {
                Open(w, "sheet", "name", sheets[i].Name, "sheetId", (i + 1).ToString(Inv));
                w.WriteAttributeString("r", "id", Office, "rId" + (i + 1));
                w.WriteEndElement();
            }
            w.WriteEndElement();
            var named = sheets.Select((s, i) => new { Sheet = s, Index = i.ToString(Inv) }).Where(s => s.Sheet.TitleRows > 0 || s.Sheet.Filter != "").ToList();
            if (named.Count > 0)
            {
                w.WriteStartElement("definedNames");
                foreach (var item in named)
                {
                    if (item.Sheet.Filter != "")
                    {
                        Open(w, "definedName", "name", "_xlnm._FilterDatabase", "localSheetId", item.Index, "hidden", "1");
                        w.WriteString(item.Sheet.Reference + "!" + Absolute(item.Sheet.Filter)); w.WriteEndElement();
                    }
                    if (item.Sheet.TitleRows > 0)
                    {
                        Open(w, "definedName", "name", "_xlnm.Print_Titles", "localSheetId", item.Index);
                        w.WriteString((item.Sheet.FrozenColumns > 0 ? item.Sheet.Reference + "!$A:$" + Column(item.Sheet.FrozenColumns - 1) + "," : "") + item.Sheet.Reference + "!$1:$" + item.Sheet.TitleRows);
                        w.WriteEndElement();
                    }
                }
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        private static string Absolute(string range) => Regex.Replace(range, "([A-Z]+)([0-9]+)", "$$$1$$$2");

        // ---- Hoja ----
        private void Write(XmlWriter w, ExcelSheet sheet)
        {
            w.WriteStartElement("worksheet", Main);
            w.WriteAttributeString("xmlns", "r", null, Office);
            Open(w, "sheetPr");
            if (sheet.Tab != "") Empty(w, "tabColor", "rgb", sheet.Tab);
            if (sheet.PrintScale == 0) Empty(w, "pageSetUpPr", "fitToPage", "1");
            w.WriteEndElement();
            Open(w, "sheetViews");
            Open(w, "sheetView", "showGridLines", "0", "workbookViewId", "0");
            if (sheet.FrozenRows > 0 || sheet.FrozenColumns > 0)
            {
                var pane = sheet.FrozenColumns == 0 ? "bottomLeft" : sheet.FrozenRows == 0 ? "topRight" : "bottomRight";
                Open(w, "pane");
                if (sheet.FrozenColumns > 0) w.WriteAttributeString("xSplit", sheet.FrozenColumns.ToString(Inv));
                if (sheet.FrozenRows > 0) w.WriteAttributeString("ySplit", sheet.FrozenRows.ToString(Inv));
                w.WriteAttributeString("topLeftCell", At(sheet.FrozenColumns, sheet.FrozenRows + 1));
                w.WriteAttributeString("activePane", pane);
                w.WriteAttributeString("state", "frozen");
                w.WriteEndElement();
                Empty(w, "selection", "pane", pane, "activeCell", At(sheet.FrozenColumns, sheet.FrozenRows + 1), "sqref", At(sheet.FrozenColumns, sheet.FrozenRows + 1));
            }
            w.WriteEndElement();
            w.WriteEndElement();
            Empty(w, "sheetFormatPr", "defaultRowHeight", "15");
            Open(w, "cols");
            for (int i = 0; i < sheet.Widths.Length;)
            {
                var last = i;
                while (last + 1 < sheet.Widths.Length && sheet.Widths[last + 1] == sheet.Widths[i]) last++;
                Empty(w, "col", "min", (i + 1).ToString(Inv), "max", (last + 1).ToString(Inv), "width", sheet.Widths[i].ToString(Inv), "customWidth", "1");
                i = last + 1;
            }
            w.WriteEndElement();
            w.WriteStartElement("sheetData");
            foreach (var row in sheet.Rows)
            {
                Open(w, "row", "r", row.Number.ToString(Inv));
                if (row.Height > 0) { w.WriteAttributeString("ht", Math.Min(409, row.Height).ToString(Inv)); w.WriteAttributeString("customHeight", "1"); }
                foreach (var cell in row.Cells) Write(w, cell, row.Number);
                w.WriteEndElement();
            }
            w.WriteEndElement();
            if (sheet.Filter != "") Empty(w, "autoFilter", "ref", sheet.Filter);
            if (sheet.Merges.Count > 0)
            {
                Open(w, "mergeCells", "count", sheet.Merges.Count.ToString(Inv));
                foreach (var merge in sheet.Merges) Empty(w, "mergeCell", "ref", merge);
                w.WriteEndElement();
            }
            for (int i = 0; i < sheet.Bars.Count; i++)
            {
                Open(w, "conditionalFormatting", "sqref", sheet.Bars[i].Key);
                Open(w, "cfRule", "type", "dataBar", "priority", (i + 1).ToString(Inv));
                Open(w, "dataBar", "minLength", "0", "maxLength", "100");
                Empty(w, "cfvo", "type", "num", "val", "0"); Empty(w, "cfvo", "type", "num", "val", "1"); Empty(w, "color", "rgb", sheet.Bars[i].Value);
                w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
            }
            if (sheet.Links.Count > 0)
            {
                w.WriteStartElement("hyperlinks");
                foreach (var link in sheet.Links) Empty(w, "hyperlink", "ref", link.Key, "location", link.Value, "display", link.Value);
                w.WriteEndElement();
            }
            Empty(w, "pageMargins", "left", "0.4", "right", "0.4", "top", "0.5", "bottom", "0.6", "header", "0.3", "footer", "0.3");
            var page = new List<string> { "paperSize", "1", "orientation", sheet.Portrait ? "portrait" : "landscape" };
            page.AddRange(sheet.PrintScale == 0 ? new[] { "fitToWidth", "1", "fitToHeight", sheet.Portrait ? "1" : "0" } : new[] { "scale", sheet.PrintScale.ToString(Inv) });
            Empty(w, "pageSetup", page.ToArray());
            Open(w, "headerFooter"); w.WriteElementString("oddFooter", "&L&8Trazal · &A&R&8Página &P de &N"); w.WriteEndElement();
            if (sheet.TextRange != "") { Open(w, "ignoredErrors"); Empty(w, "ignoredError", "sqref", sheet.TextRange, "numberStoredAsText", "1"); w.WriteEndElement(); }
            if (sheet.Chart != null) { w.WriteStartElement("drawing"); w.WriteAttributeString("r", "id", Office, "drawing"); w.WriteEndElement(); }
            w.WriteEndElement();
        }

        private void Write(XmlWriter w, ExcelCell cell, int row)
        {
            w.WriteStartElement("c");
            w.WriteAttributeString("r", At(cell.Column, row));
            w.WriteAttributeString("s", Index(cell.Value is int || cell.Value is decimal && decimal.Truncate((decimal)cell.Value) == (decimal)cell.Value ? Whole(cell.Style) : cell.Style).ToString(Inv));
            var value = cell.Value;
            if (value is decimal || value is int || value is double || value is DateTime)
            {
                if (cell.Formula != null) w.WriteElementString("f", cell.Formula);
                w.WriteElementString("v", value is DateTime ? ((DateTime)value).ToOADate().ToString("R", Inv) : Convert.ToString(value, Inv));
            }
            else if (value != null)
            {
                w.WriteAttributeString("t", "inlineStr");
                w.WriteStartElement("is");
                w.WriteStartElement("t");
                w.WriteAttributeString("xml", "space", null, "preserve");
                w.WriteString(Clean(Convert.ToString(value, Inv)));
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }

        /// <summary>Quita los caracteres que XML no admite; pueden llegar al pegar texto desde otros programas.</summary>
        internal static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var result = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (XmlConvert.IsXmlChar(text[i])) result.Append(text[i]);
                else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], text[i])) result.Append(text[i]).Append(text[++i]);
            }
            // Excel interpreta «_x0041_» como un código; así se conserva lo que escribió el usuario.
            return Escapes.Replace(result.ToString(), "_x005F_");
        }

        // ---- Estilos ----
        /// <summary>Excel muestra «768.» cuando los decimales son opcionales; un entero usa el mismo formato sin decimales.</summary>
        private CellStyle Whole(CellStyle style)
        {
            CellStyle result;
            if (!whole.TryGetValue(style, out result))
                whole.Add(style, result = OptionalDecimals.IsMatch(style.Format) ? style.With(s => s.Format = OptionalDecimals.Replace(style.Format, "")) : style);
            return result;
        }
        private int Index(CellStyle style)
        {
            int index;
            if (known.TryGetValue(style, out index)) return index;
            var key = style.Key;
            if (!keys.TryGetValue(key, out index)) { index = styles.Count; styles.Add(style); keys.Add(key, index); }
            known.Add(style, index);
            return index;
        }

        private void WriteStyles(XmlWriter w)
        {
            var fonts = styles.Select(s => s.FontKey).Distinct().ToList();
            var fills = new[] { "", "" }.Concat(styles.Select(s => s.Fill).Where(f => f != "").Distinct()).ToList();
            var borders = styles.Select(s => s.BorderKey).Distinct().ToList();
            foreach (var format in styles.Select(s => s.Format).Distinct()) formats[format] = format == "General" ? 0 : format == "@" ? 49 : 164 + formats.Count;

            w.WriteStartElement("styleSheet", Main);
            var custom = formats.Where(f => f.Value >= 164).ToList();
            if (custom.Count > 0)
            {
                Open(w, "numFmts", "count", custom.Count.ToString(Inv));
                foreach (var format in custom) Empty(w, "numFmt", "numFmtId", format.Value.ToString(Inv), "formatCode", format.Key);
                w.WriteEndElement();
            }
            Open(w, "fonts", "count", fonts.Count.ToString(Inv));
            foreach (var key in fonts)
            {
                var font = styles.First(s => s.FontKey == key);
                w.WriteStartElement("font");
                if (font.Bold) Empty(w, "b");
                if (font.Underline) Empty(w, "u");
                Empty(w, "sz", "val", font.Size.ToString(Inv)); Empty(w, "color", "rgb", font.Color); Empty(w, "name", "val", "Calibri"); Empty(w, "family", "val", "2");
                w.WriteEndElement();
            }
            w.WriteEndElement();
            Open(w, "fills", "count", fills.Count.ToString(Inv));
            for (int i = 0; i < fills.Count; i++)
            {
                w.WriteStartElement("fill");
                Open(w, "patternFill", "patternType", i == 0 ? "none" : i == 1 ? "gray125" : "solid");
                if (i > 1) { Empty(w, "fgColor", "rgb", fills[i]); Empty(w, "bgColor", "indexed", "64"); }
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
            Open(w, "borders", "count", borders.Count.ToString(Inv));
            foreach (var key in borders)
            {
                var border = styles.First(s => s.BorderKey == key);
                w.WriteStartElement("border");
                Action<string, string, string> side = (tag, color, weight) =>
                {
                    if (color == "") { Empty(w, tag); return; }
                    Open(w, tag, "style", weight); Empty(w, "color", "rgb", color); w.WriteEndElement();
                };
                side("left", border.Side, "thick"); side("right", border.Side, "thick"); side("top", border.Top, "thin"); side("bottom", border.Bottom, "thin"); Empty(w, "diagonal");
                w.WriteEndElement();
            }
            w.WriteEndElement();
            Open(w, "cellStyleXfs", "count", "1"); Empty(w, "xf", "numFmtId", "0", "fontId", "0", "fillId", "0", "borderId", "0"); w.WriteEndElement();
            Open(w, "cellXfs", "count", styles.Count.ToString(Inv));
            foreach (var style in styles)
            {
                Open(w, "xf", "numFmtId", formats[style.Format].ToString(Inv), "fontId", fonts.IndexOf(style.FontKey).ToString(Inv),
                    "fillId", (style.Fill == "" ? 0 : fills.IndexOf(style.Fill)).ToString(Inv), "borderId", borders.IndexOf(style.BorderKey).ToString(Inv), "xfId", "0",
                    "applyNumberFormat", "1", "applyFont", "1", "applyFill", "1", "applyBorder", "1", "applyAlignment", "1");
                w.WriteStartElement("alignment");
                if (style.Align != "") w.WriteAttributeString("horizontal", style.Align);
                w.WriteAttributeString("vertical", style.VAlign);
                if (style.Wrap) w.WriteAttributeString("wrapText", "1");
                if (style.Indent > 0) w.WriteAttributeString("indent", style.Indent.ToString(Inv));
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
            Open(w, "cellStyles", "count", "1"); Empty(w, "cellStyle", "name", "Normal", "xfId", "0", "builtinId", "0"); w.WriteEndElement();
            w.WriteEndElement();
        }

        // ---- Gráfica ----
        private static void WriteDrawing(XmlWriter w, ExcelChart chart)
        {
            w.WriteStartElement("xdr", "wsDr", SheetDrawing);
            w.WriteAttributeString("xmlns", "a", null, DrawingNs);
            w.WriteStartElement("twoCellAnchor", SheetDrawing);
            Action<string, int, int> corner = (tag, column, row) =>
            {
                w.WriteStartElement(tag, SheetDrawing);
                w.WriteElementString("col", SheetDrawing, column.ToString(Inv)); w.WriteElementString("colOff", SheetDrawing, "0");
                w.WriteElementString("row", SheetDrawing, row.ToString(Inv)); w.WriteElementString("rowOff", SheetDrawing, "0");
                w.WriteEndElement();
            };
            corner("from", chart.FromColumn, chart.FromRow); corner("to", chart.ToColumn, chart.ToRow);
            w.WriteStartElement("graphicFrame", SheetDrawing);
            w.WriteAttributeString("macro", "");
            w.WriteStartElement("nvGraphicFramePr", SheetDrawing);
            w.WriteStartElement("cNvPr", SheetDrawing); w.WriteAttributeString("id", "2"); w.WriteAttributeString("name", "Curva S"); w.WriteAttributeString("descr", chart.Title); w.WriteEndElement();
            w.WriteStartElement("cNvGraphicFramePr", SheetDrawing); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("xfrm", SheetDrawing);
            w.WriteStartElement("off", DrawingNs); w.WriteAttributeString("x", "0"); w.WriteAttributeString("y", "0"); w.WriteEndElement();
            w.WriteStartElement("ext", DrawingNs); w.WriteAttributeString("cx", "0"); w.WriteAttributeString("cy", "0"); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("graphic", DrawingNs);
            w.WriteStartElement("graphicData", DrawingNs); w.WriteAttributeString("uri", ChartNs);
            w.WriteStartElement("c", "chart", ChartNs); w.WriteAttributeString("r", "id", Office, "chart"); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("clientData", SheetDrawing); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        }

        private static void WriteChart(XmlWriter w, ExcelSheet sheet)
        {
            var chart = sheet.Chart;
            Action<string, string> value = (tag, v) => { w.WriteStartElement(tag, ChartNs); w.WriteAttributeString("val", v); w.WriteEndElement(); };
            Action<string> open = tag => w.WriteStartElement(tag, ChartNs);
            Action<string> draw = tag => w.WriteStartElement(tag, DrawingNs);
            Action close = w.WriteEndElement;
            Action<string> color = rgb => { draw("solidFill"); draw("srgbClr"); w.WriteAttributeString("val", rgb.Substring(2)); close(); close(); };
            Action<string> noFill = _ => { draw("noFill"); close(); };
            Action<string, double, string> line = (rgb, points, dash) =>
            {
                draw("ln"); w.WriteAttributeString("w", ((int)(points * 12700)).ToString(Inv)); w.WriteAttributeString("cap", "rnd");
                color(rgb);
                if (dash != null) { draw("prstDash"); w.WriteAttributeString("val", dash); close(); }
                draw("round"); close(); close();
            };
            Action<int, bool, string> text = (size, bold, rgb) =>
            {
                draw("defRPr"); w.WriteAttributeString("sz", (size * 100).ToString(Inv)); w.WriteAttributeString("b", bold ? "1" : "0"); color(rgb); close();
            };
            Action<int, string> textProperties = (size, rgb) =>
            {
                open("txPr"); draw("bodyPr"); close(); draw("lstStyle"); close(); draw("p"); draw("pPr"); text(size, false, rgb); close(); draw("endParaRPr"); w.WriteAttributeString("lang", "es-MX"); close(); close(); close();
            };
            var last = chart.FirstRow + chart.Dates.Count - 1;
            Func<int, string> reference = column => sheet.Reference + "!$" + Column(column) + "$" + chart.FirstRow + ":$" + Column(column) + "$" + last;
            Action<string, IEnumerable<string>, int> cache = (format, items, count) =>
            {
                open("numCache"); w.WriteElementString("formatCode", ChartNs, format); value("ptCount", count.ToString(Inv));
                var i = 0;
                foreach (var item in items)
                {
                    if (item != null) { open("pt"); w.WriteAttributeString("idx", i.ToString(Inv)); w.WriteElementString("v", ChartNs, item); close(); }
                    i++;
                }
                close();
            };

            w.WriteStartElement("c", "chartSpace", ChartNs);
            w.WriteAttributeString("xmlns", "a", null, DrawingNs);
            w.WriteAttributeString("xmlns", "r", null, Office);
            value("roundedCorners", "0");
            open("chart");
            open("title"); open("tx"); open("rich"); draw("bodyPr"); close(); draw("lstStyle"); close(); draw("p"); draw("pPr"); text(12, true, Ink); close();
            draw("r"); draw("rPr"); w.WriteAttributeString("lang", "es-MX"); w.WriteAttributeString("sz", "1200"); w.WriteAttributeString("b", "1"); color(Ink); close(); w.WriteElementString("t", DrawingNs, Clean(chart.Title)); close();
            close(); close(); close(); value("overlay", "0"); close();
            value("autoTitleDeleted", "0");
            open("plotArea"); open("layout"); close();
            open("lineChart"); value("grouping", "standard"); value("varyColors", "0");
            for (int i = 0; i < chart.Series.Count; i++)
            {
                var series = chart.Series[i];
                open("ser"); value("idx", i.ToString(Inv)); value("order", i.ToString(Inv));
                open("tx"); open("strRef"); w.WriteElementString("f", ChartNs, sheet.Reference + "!$" + Column(series.Column) + "$" + (chart.FirstRow - 1));
                open("strCache"); value("ptCount", "1"); open("pt"); w.WriteAttributeString("idx", "0"); w.WriteElementString("v", ChartNs, series.Name); close(); close(); close(); close();
                open("spPr"); line(series.Color, 2.25, series.Dashed ? "sysDash" : null); close();
                open("marker"); value("symbol", "none"); close();
                open("cat"); open("numRef"); w.WriteElementString("f", ChartNs, reference(chart.DateColumn));
                cache("dd/mm/yyyy", chart.Dates.Select(d => d.ToOADate().ToString("R", Inv)), chart.Dates.Count); close(); close();
                open("val"); open("numRef"); w.WriteElementString("f", ChartNs, reference(series.Column));
                cache("General", series.Values.Select(v => v?.ToString(Inv)), series.Values.Count); close(); close();
                value("smooth", "0"); close();
            }
            value("marker", "1"); value("axId", "50010"); value("axId", "50020"); close();
            var days = (chart.Dates[chart.Dates.Count - 1] - chart.Dates[0]).Days;
            open("dateAx"); value("axId", "50010"); open("scaling"); value("orientation", "minMax"); close(); value("delete", "0"); value("axPos", "b");
            open("numFmt"); w.WriteAttributeString("formatCode", days > 62 ? "dd/mm/yy" : "dd mmm"); w.WriteAttributeString("sourceLinked", "0"); close();
            value("majorTickMark", "none"); value("minorTickMark", "none"); value("tickLblPos", "low"); open("spPr"); line("FFB9C0AC", 0.75, null); close(); textProperties(9, "FF69725D");
            value("crossAx", "50020"); value("crosses", "autoZero"); value("auto", "1"); value("lblOffset", "100"); value("baseTimeUnit", "days");
            // Sin una división fija Excel repite el mismo mes varias veces.
            value("majorUnit", (days <= 16 ? 1 : days <= 62 ? 7 : days <= 400 ? 1 : days <= 1100 ? 3 : 6).ToString(Inv)); value("majorTimeUnit", days <= 62 ? "days" : "months"); close();
            open("valAx"); value("axId", "50020"); open("scaling"); value("orientation", "minMax"); value("min", "0"); close(); value("delete", "0"); value("axPos", "l");
            open("majorGridlines"); open("spPr"); line("FFE4E8DA", 0.75, null); close(); close();
            open("numFmt"); w.WriteAttributeString("formatCode", "[>=1000000]$#,##0.0,,\" M\";[>=1000]$#,##0,\" mil\";$0"); w.WriteAttributeString("sourceLinked", "0"); close();
            value("majorTickMark", "none"); value("minorTickMark", "none"); value("tickLblPos", "nextTo"); open("spPr"); draw("ln"); noFill(""); close(); close(); textProperties(9, "FF69725D");
            value("crossAx", "50010"); value("crosses", "autoZero"); value("crossBetween", "midCat"); close();
            open("spPr"); noFill(""); close();
            close();
            open("legend"); value("legendPos", "b"); value("overlay", "0"); textProperties(10, Ink); close();
            value("plotVisOnly", "1"); value("dispBlanksAs", "gap");
            close();
            open("spPr"); color("FFFFFFFF"); line("FFDDE2D2", 0.75, null); close();
            close();
        }
    }
}
