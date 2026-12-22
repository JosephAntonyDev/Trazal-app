using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Trazal.Core;

namespace Trazal.Data
{
    public sealed class CatalogSheet
    {
        public string Name { get; set; }
        public List<string[]> Rows { get; } = new List<string[]>();
        public int Width { get; set; }
        public string Cell(int row,int column) => row>=0 && row<Rows.Count && column>=0 && column<Rows[row].Length ? Rows[row][column] : "";
        public override string ToString() => Name;
    }
    public static class ExcelCatalog
    {
        private const int MaxColumns=1200;
        /// <summary>La biblioteca informa en inglés; aquí se dice qué pasa con el archivo y qué hacer.</summary>
        private static IExcelDataReader Open(Stream stream)
        {
            try { return ExcelReaderFactory.CreateReader(stream); }
            catch(ExcelDataReader.Exceptions.InvalidPasswordException ex) { throw new ArgumentException("El archivo tiene contraseña. Ábrelo en Excel, quítasela y vuelve a intentarlo.",ex); }
            catch(ExcelDataReader.Exceptions.ExcelReaderException ex) { throw new ArgumentException("El archivo está dañado o no es de Excel. Ábrelo en Excel y guárdalo como .xlsx.",ex); }
        }
        public static List<CatalogSheet> Read(string path)
        {
            if(new FileInfo(path).Length>20*1024*1024) throw new ArgumentException("El archivo supera 20 MB. Separa el catálogo en un archivo más pequeño.");
            var result=new List<CatalogSheet>(); var cells=0;
            using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            using(var reader=Open(stream))
            {
                do
                {
                    // Un flujo diario de un año usa más de 365 columnas.
                    if(result.Count>=50 || reader.FieldCount>MaxColumns || reader.RowCount>10000) throw new ArgumentException("Esta importación admite 50 hojas, 1 200 columnas y 10 000 filas por hoja.");
                    var sheet=new CatalogSheet{Name=reader.Name,Width=reader.FieldCount};
                    while(reader.Read())
                    {
                        cells+=reader.FieldCount;
                        if(cells>1000000) throw new ArgumentException("El libro es demasiado grande para esta vista previa. Exporta solo la hoja del catálogo.");
                        var row=new string[reader.FieldCount];
                        for(int col=0;col<row.Length;col++)
                        {
                            var value=reader.GetValue(col);
                            // Preserve numeric identifiers whose display explicitly pads leading zeros.
                            var mask=value is double ? reader.GetNumberFormatString(col)??"" : "";
                            row[col]=mask.Length>=2 && mask.Length<=40 && mask.All(c=>c=='0') ? ((double)value).ToString(mask,CultureInfo.InvariantCulture) : Convert.ToString(value,CultureInfo.InvariantCulture).Trim();
                        }
                        sheet.Rows.Add(row);
                    }
                    result.Add(sheet);
                } while(reader.NextResult());
            }
            return result;
        }
        public static string Normalize(string value)
        {
            if(string.IsNullOrEmpty(value)) return "";
            var result=new StringBuilder(value.Length);
            foreach(var c in value.Normalize(NormalizationForm.FormD).ToUpperInvariant())
                if((c>='A'&&c<='Z')||(c>='0'&&c<='9')) result.Append(c);
            return result.ToString();
        }
        public static decimal Number(string value)
        {
            var s=value.Trim().Replace("$","").Trim();
            if(!Regex.IsMatch(s,@"^[+-]?(?:\d+|\d{1,3}(?:,\d{3})+)(?:\.\d+)?$"))
                throw new ArgumentException("Número inválido: usa punto decimal (ej. 1250.50).");
            decimal number;
            if(!decimal.TryParse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint|NumberStyles.AllowThousands,CultureInfo.InvariantCulture,out number)) throw new ArgumentException("Número fuera de rango.");
            return number;
        }
        /// <summary>Precio con dos decimales si reproduce el importe; si no, con cuatro.</summary>
        public static decimal UnitPriceFor(decimal quantity, decimal amount)
        {
            var rate = amount / quantity;
            var price = Budget.Round(rate);
            return Budget.Round(quantity * price) == Budget.Round(amount) ? price : decimal.Round(rate, 4, MidpointRounding.AwayFromZero);
        }
        public static Concept Parse(CatalogSheet sheet,int row,int[] columns,bool priceNextRow,string workId, bool priceIsTotal = false)
        {
            if(columns.Length!=5 || columns.Any(index=>index<0||index>=sheet.Width) || columns.Distinct().Count()!=5)
                throw new ArgumentException("Asigna cinco columnas distintas.");
            var c = new Concept
            {
                WorkId = workId, Code = sheet.Cell(row, columns[0]),
                Description = sheet.Cell(row, columns[1]), Unit = sheet.Cell(row, columns[2]),
                Quantity = Number(sheet.Cell(row, columns[3]))
            };
            var source = Number(sheet.Cell(row + (priceNextRow ? 1 : 0), columns[4]));
            if (priceIsTotal)
            {
                // Validate the divisor before using it. A rounded total need not reveal the exact original rate.
                c.Validate();
                if (source < 0 || source > c.Quantity * 100000000m)
                    throw new ArgumentException("El importe no corresponde a un precio unitario válido.");
                c.UnitPrice = UnitPriceFor(c.Quantity, source);
                if (source > 0 && c.UnitPrice == 0)
                    throw new ArgumentException("El precio unitario requiere más de cuatro decimales.");
            }
            else c.UnitPrice = source;
            c.Validate(); return c;
        }
    }
}
