using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Trazal.Core;

namespace Trazal.Data
{
    public sealed class ReportTable
    {
        public string Name { get; set; }
        public string[] Headers { get; set; }
        public double[] Widths { get; set; }
        public List<object[]> Rows { get; } = new List<object[]>();
    }
    public sealed class WorkReport
    {
        public Work Work { get; private set; }
        public bool Frozen { get; private set; }
        public PerformanceSnapshot Performance { get; private set; }
        /// <summary>Datos completos de la obra, sin recortar al corte. Todo proviene de la misma lectura.</summary>
        public WorkData Data { get; private set; }
        /// <summary>Importe programado por día y concepto, aunque el usuario solo haya repartido cantidades.</summary>
        public List<PlannedAmount> DailyAmounts { get; private set; }
        public CashFlow Flow { get; private set; }
        public List<ReportTable> Tables { get; } = new List<ReportTable>();
        public const string Method = "MXN sin IVA. Ejecutado = última cantidad acumulada × importe presupuestado / cantidad contratada. SPI = ejecutado / programa; CPI = ejecutado / gastos. Sin denominador se muestra No disponible. El CPI es orientativo: los precios pueden incluir utilidad y las compras pueden no haberse consumido. No representa utilidad contable.";
        public string Caption => Work.Title + " | Corte: " + Performance.Cut.ToString("dd/MM/yyyy") + " | " + (Frozen ? "Programa fijado" : "BORRADOR") + " | MXN";
        public static WorkReport Read(LocalStore store, string workId, DateTime cut)
        {
            var data = store.ReadWorkData(workId);
            if (data.Work == null) throw new InvalidOperationException("La obra ya no está disponible.");
            var report = new WorkReport { Work = data.Work, Frozen = data.Frozen, Data = data };
            var concepts = data.Concepts; var plan = data.Plan;
            var progress = data.Progress.Where(entry => entry.Date <= cut.Date).ToList();
            var expenses = data.Expenses.Where(e => e.Date <= cut.Date).OrderBy(e => e.Date).ToList();
            var effective = Scheduling.EffectiveAmounts(concepts, plan, data.Amounts);
            var map = concepts.ToDictionary(c => c.Id);
            report.DailyAmounts = effective;
            report.Performance = Trazal.Core.Performance.Calculate(concepts, plan, progress, expenses, cut, report.Work.StartDate, report.Work.EndDate, effective);
            var p = report.Performance; var budget = Budget.Calculate(concepts, report.Work.Vat);
            var summary = report.Add("Resumen", new[] { "Indicador", "Valor" }, new double[] { 36, 92 });
            summary.Rows.AddRange(new[] {
                new object[] {"Obra",report.Work.Title}, new object[]{"Tipo",report.Work.Type},new object[]{"Alcance",report.Work.Scope},
                new object[]{"Corte",cut.Date},new object[]{"Programa",report.Frozen?"Fijado":"Borrador"},
                new object[]{"Presupuesto sin IVA",budget.Subtotal},new object[]{"IVA presupuesto",(object)budget.Tax??"Por definir"},new object[]{"Total presupuesto",(object)budget.Total??"IVA pendiente"},
                new object[]{"Programado al corte (PV)",p.Planned},new object[]{"Ejecutado al corte (EV)",p.Earned},new object[]{"Gastos al corte (AC)",p.Spent},
                new object[]{"IVA de gastos",expenses.Sum(e=>e.Tax)},new object[]{"Gastos con IVA",expenses.Sum(e=>e.Total)},
                new object[]{"SPI",report.Frozen?(object)p.Spi??"No disponible":"Sin programa fijo"},new object[]{"CPI orientativo",report.Frozen?(object)p.Cpi??"No disponible":"Sin programa fijo"},
                new object[]{"Criterio",Method},new object[]{"Alcance del reporte","Presupuesto y programa completos. Avances y gastos hasta el corte."}
            });
            var b = report.Add("Presupuesto",new[]{"Clave","Trabajo / descripción","Unidad","Cantidad","P. unitario sin IVA","Importe sin IVA"},new double[]{16,58,12,18,22,22});
            foreach(var c in concepts) b.Rows.Add(new object[]{c.Code,c.Description,c.Unit,c.Quantity,c.UnitPrice,c.Amount});
            var effectiveByConcept = effective.ToLookup(d => d.ConceptId);
            var s = report.Add("Programa",new[]{"Clave","Trabajo / descripción","Inicio","Término","Cantidad programada","Unidad","Importe programado"},new double[]{16,50,18,18,22,12,22});
            var planByConcept=plan.ToLookup(d=>d.ConceptId);
            foreach(var c in concepts) { var ds=planByConcept[c.Id].OrderBy(d=>d.Date).ToList(); s.Rows.Add(new object[]{c.Code,c.Description,(object)ds.FirstOrDefault()?.Date??"Pendiente",(object)ds.LastOrDefault()?.Date??"Pendiente",ds.Sum(d=>d.Quantity),c.Unit,effectiveByConcept[c.Id].Sum(amt=>amt.Amount)}); }
            var a = report.Add("Avances",new[]{"Fecha","Clave","Trabajo / descripción","Acumulado","Unidad","Avance (%)","Ejecutado sin IVA","Observación"},new double[]{18,16,44,18,12,16,22,40});
            foreach(var entry in progress.OrderBy(e=>e.Date)) { var c=map[entry.ConceptId]; a.Rows.Add(new object[]{entry.Date,c.Code,c.Description,entry.Quantity,c.Unit,entry.Quantity/c.Quantity*100,Scheduling.ValueAt(c,entry.Quantity),entry.Note}); }
            var eTable = report.Add("Gastos",new[]{"Fecha","Clasificación","Rubro","Descripción","Sin IVA","IVA (%)","IVA (MXN)","Total"},new double[]{18,26,28,48,22,12,22,22});
            foreach(var e in expenses) eTable.Rows.Add(new object[]{e.Date,e.Group,e.Rubric,e.Description,e.Amount,e.Vat,e.Tax,e.Total});
            var groups = report.Add("Por categoría",new[]{"Clasificación","Categoría","Sin IVA","IVA (MXN)","Total"},new double[]{28,44,24,24,24});
            foreach(var group in expenses.GroupBy(e=>e.Category)) groups.Rows.Add(new object[]{Expense.Classify(group.Key),Expense.RubricOf(group.Key),group.Sum(e=>e.Amount),group.Sum(e=>e.Tax),group.Sum(e=>e.Total)});
            var incomes = data.Incomes.Where(i => i.Date <= cut.Date).OrderBy(i => i.Date).ToList();
            var flow = report.Flow = new CashFlow(incomes, expenses);
            summary.Rows.Add(new object[] { "Costo directo sin IVA", flow.Direct });
            summary.Rows.Add(new object[] { "Indirectos de oficina central sin IVA", flow.Central });
            summary.Rows.Add(new object[] { "Indirectos de campo sin IVA", flow.Field });
            summary.Rows.Add(new object[] { "Por clasificar sin IVA", flow.Pending });
            if (incomes.Count > 0)
            {
                summary.Rows.Add(new object[] { "Cobros sin IVA", flow.CollectedBase });
                summary.Rows.Add(new object[] { "IVA de cobros", flow.CollectedTax });
                summary.Rows.Add(new object[] { "Cobros con IVA", flow.Collected });
                summary.Rows.Add(new object[] { "Neto acumulado con IVA", flow.Net });
                var receipts = report.Add("Ingresos", new[]{"Fecha","Categoría","Descripción","Sin IVA","IVA (%)","IVA (MXN)","Total"},new double[]{18,32,55,22,12,22,22});
                foreach (var i in incomes) receipts.Rows.Add(new object[]{i.Date,i.Category,i.Description,i.Amount,i.Vat,i.Tax,i.Total});
            }
            return report;
        }
        private ReportTable Add(string name,string[] headers,double[] widths) { var table=new ReportTable{Name=name,Headers=headers,Widths=widths};Tables.Add(table);return table; }
        public static void WriteAtomically(string path, Action<string> write)
        {
            path=Path.GetFullPath(path);var temp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+Path.GetExtension(path));
            try { write(temp);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path); }
            finally { if(File.Exists(temp))File.Delete(temp); }
        }
    }
}
