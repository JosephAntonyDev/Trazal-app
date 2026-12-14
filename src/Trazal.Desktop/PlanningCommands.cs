using System;
using System.Globalization;
using System.Linq;
using Trazal.Core;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        public void SetStatus(string message)=>Status=message;
        public void OpenImport(Work work)=>Safe(()=>{if(store.IsFrozen(work.Id))throw new ArgumentException("El programa ya está fijado.");Page=new ImportViewModel(this,store,work);Location="Mi obra / Importar catálogo";});
        public void OpenProgram(Work work,bool actual=false,string selectedId=null,DateTime? cut=null)=>Safe(()=>{Page=new ProgramViewModel(this,store,work,actual,selectedId,cut);Location="Mi obra / "+(actual?"Avance real":"Programa");});
        private static DateTime ReadDate(Editor e,string key)
        {
            DateTime date;
            if(!DateTime.TryParseExact(e.Value(key),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))throw new ArgumentException("Selecciona una fecha válida.");
            return date;
        }
        private void ReloadProgram(ProgramViewModel view,string message,DateTime? cut=null)
        {Dialog=null;OpenProgram(view.Work,view.IsProgress,view.Selected?.Concept.Id,cut??view.Cut);Status=message;}
        public void DistributePlan(ProgramViewModel view)
        {
            var c = view.Selected.Concept;
            var e = new Editor
            {
                Section = "TRAZAL / PROGRAMA DE OBRA",
                Title = "Repartir cantidad de trabajo",
                SummaryText = c.Code + " · " + c.Quantity.ToString("0.####") + " " + c.Unit + " contratados",
                Help = "Reparte la cantidad contratada en días naturales, incluidos fines de semana. Reemplaza el borrador de este concepto. Después puedes ajustar cantidades por día. Si elegiste importes independientes, se conservarán."
            };
            e.Add("start", "Inicio *", (view.Days.FirstOrDefault()?.Date ?? c.PlannedStartDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            e.Add("end", "Término *", (view.Days.LastOrDefault()?.Date ?? c.PlannedEndDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                help: "Rango del concepto: " + c.PlannedStartDate.ToString("dd/MM/yyyy") + " – " + c.PlannedEndDate.ToString("dd/MM/yyyy") + ".");
            foreach (var field in e.Fields) { field.DateMinimum = c.PlannedStartDate; field.DateMaximum = c.PlannedEndDate; }
            Func<System.Collections.Generic.List<PlannedDay>> read = () => Scheduling.Distribute(c, ReadDate(e, "start"), ReadDate(e, "end"));
            e.Configure(() => read(), () => { store.SavePlan(view.Work.Id, c.Id, read()); ReloadProgram(view, "Distribución guardada como borrador."); }, () => Dialog = null, false);
            Dialog = e;
        }
        private void SaveMoney(ProgramViewModel view, System.Collections.Generic.List<PlannedAmount> days)
        {
            store.SaveAmounts(view.Work.Id, view.Selected.Concept.Id, days);
            ReloadProgram(view, "Reparto monetario actualizado. Las cantidades se conservan.");
        }

        public void DistributeMoney(ProgramViewModel view, bool single)
        {
            var c = view.Selected.Concept;
            var e = new Editor
            {
                Section = "TRAZAL / PROGRAMA DE OBRA",
                Title = single ? "Programar el 100 % en un día" : "Distribuir importe",
                SummaryText = c.Code + " · " + Money(c.Amount) + " sin IVA",
                Help = "Al guardar se reemplaza el reparto monetario del concepto. Las cantidades, los avances y los cobros se conservan."
            };
            var start = e.Add("start", single ? "Fecha *" : "Inicio *", c.PlannedStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (!single) e.Add("end", "Término *", c.PlannedEndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            foreach (var field in e.Fields) { field.DateMinimum = c.PlannedStartDate; field.DateMaximum = c.PlannedEndDate; }
            Func<System.Collections.Generic.List<PlannedAmount>> read = () =>
            {
                var date = ReadDate(e, "start");
                var days = Scheduling.DistributeMoney(c, date, single ? date : ReadDate(e, "end"));
                start.Help = days.Count + " día(s) con importe · Primero " + Money(days.First().Amount) + " · Último " + Money(days.Last().Amount);
                return days;
            };
            e.Configure(() => read(), () => SaveMoney(view, read()), () => Dialog = null, false);
            Dialog = e;
        }

        public void EditMoney(ProgramViewModel view)
        {
            var c = view.Selected.Concept;
            var e = new Editor
            {
                Section = "TRAZAL / PROGRAMA DE OBRA", Title = "Asignar importe por fecha",
                SummaryText = c.Code + " · " + Money(c.Amount),
                Help = view.Independent.Count == 0 ? "Esta primera asignación inicia un reparto independiente desde cero. Completa el saldo antes de fijar."
                    : "El importe sustituye el del día indicado. Usa cero para quitarlo. Sin asignaciones se vuelve al cálculo por cantidad."
            };
            var date = e.Add("date", "Fecha *", c.PlannedStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            date.DateMinimum = c.PlannedStartDate;
            date.DateMaximum = c.PlannedEndDate;
            var field = e.Add("amount", "Importe sin IVA *", max: 22);
            var current = view.Independent;
            Func<System.Collections.Generic.List<PlannedAmount>> read = () =>
            {
                var day = ReadDate(e, "date");
                var list = current.Where(a => a.Date != day).ToList();
                var value = Parse(e.Value("amount"), "el importe");
                if (value < 0 || (value == 0 && list.Count == current.Count)) throw new ArgumentException("Indica un importe positivo.");
                if (value > 0) list.Add(new PlannedAmount { ConceptId = c.Id, Date = day, Amount = value });
                Scheduling.ValidateAmounts(c, list, false);
                field.Help = list.Count == 0 ? "Se calculará por cantidad." : "Pendiente " + Money(c.Amount - list.Sum(a => a.Amount));
                return list;
            };
            e.Configure(() => read(), () => SaveMoney(view, read()), () => Dialog = null, current.Count > 0);
            Dialog = e;
        }

        public void ResetMoney(ProgramViewModel view)
        {
            var e = new Editor { Title = "Volver al cálculo por cantidad", Help = "Al guardar se quitan los importes independientes de este concepto." };
            e.Configure(() => { }, () => SaveMoney(view, new System.Collections.Generic.List<PlannedAmount>()), () => Dialog = null, false);
            Dialog = e;
        }

        public void EditPlanDay(ProgramViewModel view, PlannedDay existing)
        {
            var c = view.Selected.Concept;
            var otherScheduled = view.Days.Where(d => existing == null || d.Date != existing.Date).Sum(d => d.Quantity);
            var remaining = Math.Max(0m, c.Quantity - otherScheduled);
            var e = new Editor
            {
                Section = "TRAZAL / PROGRAMA DE OBRA",
                Title = existing == null ? "Agregar día" : "Ajustar día",
                SummaryText = c.Code + " · Contratado: " + c.Quantity.ToString("0.####") + " " + c.Unit + " · Disponible por asignar: " + remaining.ToString("0.####") + " " + c.Unit,
                Help = "Cantidad prevista para este día, no acumulada. Usa 0 al editar para quitar ese día. El programa debe completar la cantidad contratada antes de fijarse."
            };
            var defaultDate = existing?.Date ?? (DateTime.Today < c.PlannedStartDate ? c.PlannedStartDate : DateTime.Today > c.PlannedEndDate ? c.PlannedEndDate : DateTime.Today);
            var dateField = e.Add("date", "Fecha *", defaultDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                help: "Rango del concepto: " + c.PlannedStartDate.ToString("dd/MM/yyyy") + " – " + c.PlannedEndDate.ToString("dd/MM/yyyy") + ".");
            dateField.DateMinimum = c.PlannedStartDate;
            dateField.DateMaximum = c.PlannedEndDate;
            e.Add("quantity", "Cantidad del día (" + c.Unit + ") *",
                existing?.Quantity.ToString("0.####", CultureInfo.InvariantCulture) ?? "",
                help: existing != null
                    ? "Hasta 4 decimales · escribe 0 para quitar este día."
                    : "Positivo · hasta " + remaining.ToString("0.####") + " " + c.Unit + " disponibles.",
                max: 24,
                placeholder: remaining > 0 ? "Ej. " + remaining.ToString("0.####", CultureInfo.InvariantCulture) : "0",
                detailHelp: "Captura solo la cantidad prevista para esa fecha (no acumulada). La suma de todos los días del concepto no puede exceder la cantidad contratada.");
            Func<System.Collections.Generic.List<PlannedDay>> read = () =>
            {
                var date = ReadDate(e, "date");
                var quantity = Parse(e.Value("quantity"), "la cantidad del día");
                if (quantity < 0 || (existing == null && quantity == 0))
                    throw new ArgumentException("Indica una cantidad mayor a cero para agregar el día.");
                var days = view.Days.Where(d => existing == null || d.Date != existing.Date).ToList();
                if (quantity > 0)
                {
                    if (days.Any(d => d.Date.Date == date.Date))
                        throw new ArgumentException("Ya existe una cantidad programada en esa fecha. Usa «Ajustar» sobre ese día.");
                    days.Add(new PlannedDay { ConceptId = c.Id, Date = date, Quantity = quantity });
                }
                var total = days.Sum(d => d.Quantity);
                if (total > c.Quantity)
                    throw new ArgumentException("La suma programada (" + total.ToString("0.####") + " " + c.Unit + ") excede lo contratado (" + c.Quantity.ToString("0.####") + " " + c.Unit + ").");
                Scheduling.ValidateDays(c, days, false);
                return days;
            };
            e.Configure(() => read(), () => { store.SavePlan(view.Work.Id, c.Id, read()); ReloadProgram(view, "Día actualizado en el borrador."); }, () => Dialog = null, existing != null);
            Dialog = e;
        }
        public void ApproveProgram(ProgramViewModel view)
        {
            var e = new Editor
            {
                Section = "TRAZAL / LÍNEA BASE",
                Title = "Fijar programa",
                SaveLabel = "Fijar línea base",
                SummaryText = "Se protegerán el catálogo, los precios, las cantidades y los importes programados por fecha.",
                Help = "Los avances y gastos seguirán abiertos. Las penalizaciones se gestionan externamente; las fechas sirven como recordatorio."
            };
            e.Add("confirm", "Confirmación *", choices: new[] { "Revisé el presupuesto y el programa; fijar línea base" }, placeholder: "Confirma que terminaste la revisión");
            e.Configure(() => { if (e.Value("confirm") == "") throw new ArgumentException("Selecciona la confirmación para fijar la línea base."); }, () => { store.FreezeProgram(view.Work.Id); ReloadProgram(view, "Programa fijado. Ya puedes registrar avances reales."); }, () => Dialog = null, false);
            Dialog = e;
        }
        public void RecordProgress(ProgramViewModel view)
        {
            var c = view.Selected.Concept;
            var earliestProgressDate = view.Work.StartDate.Date;
            var latestProgressDate = view.Work.EndDate.Date;
            if (earliestProgressDate > latestProgressDate)
            { SetStatus("Todavía no hay fechas disponibles para registrar avances dentro del plazo de la obra."); return; }
            var e = new Editor
            {
                Section = "TRAZAL / AVANCE REAL",
                Title = "Registrar avance",
                SummaryText = c.Code + " · " + c.Description,
                Help = "La cantidad se captura acumulada. Si eliges porcentaje adicional, se suma al acumulado del corte anterior. Puedes registrar avances en varias fechas de la obra hasta completar el 100 %."
            };
            DateTime suggestedDate;
            try { suggestedDate = Scheduling.SuggestProgressDate(view.History, view.Cut ?? DateTime.Today, earliestProgressDate, latestProgressDate); }
            catch (InvalidOperationException) { SetStatus("No hay otra fecha de corte disponible para este concepto dentro del periodo de la obra."); return; }
            var dateField = e.Add("date", "Fecha de medición *", suggestedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            dateField.DateMinimum = earliestProgressDate;
            dateField.DateMaximum = latestProgressDate;
            dateField.Help = "Selecciona una fecha libre dentro del periodo de la obra (" + earliestProgressDate.ToString("dd/MM/yyyy") + " – " + latestProgressDate.ToString("dd/MM/yyyy") + ").";
            var modeField = e.Add("mode", "Capturar como *", "Cantidad acumulada", choices: new[] { "Cantidad acumulada", "Porcentaje adicional" });
            var quantityField = e.Add("quantity", "Cantidad acumulada (" + c.Unit + ") *", "",
                help: "Contratado: " + c.Quantity.ToString("0.####") + " " + c.Unit + ". Máximo: 100 %.",
                max: 24,
                placeholder: "Ej. " + c.Quantity.ToString("0.####", CultureInfo.InvariantCulture),
                detailHelp: "El avance se guarda acumulado a la fecha de corte (no puede disminuir respecto a un corte anterior ni superar el 100 % contratado o un corte posterior). Cada fecha admite un solo registro por concepto.");
            e.Add("note", "Observación (opcional)", max: 500, placeholder: "Ej. Avance medido y verificado en campo", isMultiline: true);

            Action updateQuantityField = () =>
            {
                DateTime selectedDate;
                if (!DateTime.TryParseExact(dateField.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out selectedDate))
                    selectedDate = suggestedDate;
                var prev = view.History.Where(entry => entry.Date.Date < selectedDate.Date).OrderByDescending(entry => entry.Date).FirstOrDefault();
                var next = view.History.Where(entry => entry.Date.Date > selectedDate.Date).OrderBy(entry => entry.Date).FirstOrDefault();
                var prevQty = prev?.Quantity ?? 0m;
                var maxQty = next?.Quantity ?? c.Quantity;

                if (e.Value("mode") == "Porcentaje adicional")
                {
                    var maxPct = c.Quantity > 0 ? Math.Max(0m, decimal.Round((maxQty - prevQty) / c.Quantity * 100m, 4)) : 0m;
                    quantityField.Label = "Porcentaje adicional del corte (%) *";
                    quantityField.Placeholder = maxPct > 0 ? "Ej. " + Math.Min(25m, maxPct).ToString("0.####", CultureInfo.InvariantCulture) : "0";
                    quantityField.Help = "Previo: " + prevQty.ToString("0.####") + " " + c.Unit + " · Máx. disponible: " + maxPct.ToString("0.####") + " %.";
                }
                else
                {
                    quantityField.Label = "Cantidad acumulada (" + c.Unit + ") *";
                    quantityField.Placeholder = "Ej. " + maxQty.ToString("0.####", CultureInfo.InvariantCulture);
                    quantityField.Help = "Contratado: " + c.Quantity.ToString("0.####") + " " + c.Unit + " · Previo: " + prevQty.ToString("0.####") + " · Máx.: " + maxQty.ToString("0.####") + ".";
                }
            };
            modeField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateQuantityField(); };
            dateField.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Field.Value)) updateQuantityField(); };
            updateQuantityField();

            Func<ProgressEntry> read = () =>
            {
                var date = ReadDate(e, "date");
                var isPercent = e.Value("mode") == "Porcentaje adicional";
                var value = Parse(e.Value("quantity"), isPercent ? "el porcentaje adicional" : "la cantidad acumulada");
                if (isPercent)
                {
                    if (value <= 0 || value > 100 || decimal.Round(value, 4) != value)
                        throw new ArgumentException("El porcentaje adicional debe ser mayor a 0 y máximo 100 %, con hasta 4 decimales.");
                    var previous = view.History.Where(entry => entry.Date.Date < date.Date).OrderByDescending(entry => entry.Date).FirstOrDefault();
                    value = (previous?.Quantity ?? 0m) + c.Quantity * value / 100m;
                }
                if (value > c.Quantity)
                    throw new ArgumentException("El acumulado resultante (" + value.ToString("0.####") + " " + c.Unit + ") supera lo contratado (" + c.Quantity.ToString("0.####") + " " + c.Unit + ").");
                var p = new ProgressEntry { ConceptId = c.Id, Date = date, Quantity = value, Note = e.Value("note") };
                Scheduling.ValidateProgressRange(view.Work, p);
                Scheduling.ValidateProgress(c, p, view.History);
                return p;
            };
            e.Configure(() => read(), () => { var p = read(); store.AddProgress(view.Work.Id, p); ReloadProgram(view, p.Quantity == c.Quantity ? "Concepto completado: 100 %. No admite cantidades superiores." : "Avance guardado sin modificar el programa.", p.Date); }, () => Dialog = null, false);
            Dialog = e;
        }
    }
}
