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
            var c=view.Selected.Concept;
            var e=new Editor{Title="Distribuir concepto",Help="Reparte la cantidad contratada en días naturales, incluidos fines de semana. Reemplaza el borrador de este concepto. Después puedes ajustar cantidades por día. No calcula rendimientos ni días hábiles."};
            e.Add("start","Inicio *",(view.Days.FirstOrDefault()?.Date??c.PlannedStartDate).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
            e.Add("end","Término *",(view.Days.LastOrDefault()?.Date??c.PlannedEndDate).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
            foreach(var field in e.Fields){field.DateMinimum=c.PlannedStartDate;field.DateMaximum=c.PlannedEndDate;}
            Func<System.Collections.Generic.List<PlannedDay>> read=()=>Scheduling.Distribute(c,ReadDate(e,"start"),ReadDate(e,"end"));
            e.Configure(()=>read(),()=>{store.SavePlan(view.Work.Id,c.Id,read());ReloadProgram(view,"Distribución guardada como borrador.");},()=>Dialog=null,view.Days.Count>0);
            Dialog=e;
        }
        public void EditPlanDay(ProgramViewModel view,PlannedDay existing)
        {
            var c=view.Selected.Concept;
            var e=new Editor{Title=existing==null?"Agregar día":"Ajustar día",Help="Cantidad prevista para este día, no acumulada. Usa 0 al editar para quitar ese día. El programa debe completar la cantidad contratada antes de fijarse."};
            var defaultDate=existing?.Date??(DateTime.Today<c.PlannedStartDate?c.PlannedStartDate:DateTime.Today>c.PlannedEndDate?c.PlannedEndDate:DateTime.Today);
            e.Add("date","Fecha *",defaultDate.ToString("yyyy-MM-dd"));
            e.Fields.Single(field=>field.Key=="date").DateMinimum=c.PlannedStartDate;
            e.Fields.Single(field=>field.Key=="date").DateMaximum=c.PlannedEndDate;
            e.Add("quantity","Cantidad del día ("+c.Unit+") *",existing?.Quantity.ToString("0.####",CultureInfo.InvariantCulture)??"",max:24);
            Func<System.Collections.Generic.List<PlannedDay>> read=()=>{
                var date=ReadDate(e,"date");var quantity=Parse(e.Value("quantity"),"la cantidad");
                if(quantity<0 || (existing==null&&quantity==0))throw new ArgumentException("Indica una cantidad positiva.");
                var days=view.Days.Where(d=>existing==null||d.Date!=existing.Date).ToList();
                if(quantity>0)days.Add(new PlannedDay{ConceptId=c.Id,Date=date,Quantity=quantity});
                Scheduling.ValidateDays(c,days,false);return days;
            };
            e.Configure(()=>read(),()=>{store.SavePlan(view.Work.Id,c.Id,read());ReloadProgram(view,"Día actualizado en el borrador.");},()=>Dialog=null,existing!=null);Dialog=e;
        }
        public void ApproveProgram(ProgramViewModel view)
        {
            var e=new Editor{Title="Fijar programa",SaveLabel="Fijar línea base",Help="El catálogo, precios, cantidades y días programados quedarán protegidos. Los avances y gastos seguirán abiertos. Las penalizaciones se gestionan externamente; las fechas sirven como recordatorio."};
            e.Add("confirm","Confirmación *",choices:new[]{"Revisé el presupuesto y el programa; fijar línea base"},placeholder:"Confirma que terminaste la revisión");
            e.Configure(()=>{if(e.Value("confirm")=="")throw new ArgumentException("Confirma la revisión.");},()=>{store.FreezeProgram(view.Work.Id);ReloadProgram(view,"Programa fijado. Ya puedes registrar avances reales.");},()=>Dialog=null,false);Dialog=e;
        }
        public void RecordProgress(ProgramViewModel view)
        {
            var c=view.Selected.Concept;
            var earliestProgressDate=view.Work.StartDate.Date;
            var latestProgressDate=view.Work.EndDate.Date;
            if(earliestProgressDate>latestProgressDate)
            {SetStatus("Todavía no hay fechas disponibles para registrar avances dentro del plazo de la obra.");return;}
            var e=new Editor{Title="Registrar avance",Help="La cantidad se captura acumulada. Si eliges porcentaje adicional, se suma al acumulado del corte anterior. Puedes registrar avances en varias fechas de la obra hasta completar el 100 %."};
            DateTime suggestedDate;
            try{suggestedDate=Scheduling.SuggestProgressDate(view.History,view.Cut??DateTime.Today,earliestProgressDate,latestProgressDate);}
            catch(InvalidOperationException){SetStatus("No hay otra fecha de corte disponible para este concepto dentro del periodo de la obra.");return;}
            e.Add("date","Fecha de medición *",suggestedDate.ToString("yyyy-MM-dd"));
            var dateField=e.Fields.Single(field=>field.Key=="date");
            dateField.DateMinimum=earliestProgressDate;
            dateField.DateMaximum=latestProgressDate;
            dateField.Help="Selecciona cualquier fecha dentro del periodo de la obra. Los días fuera del periodo aparecen en gris.";
            e.Add("mode","Capturar como *","Cantidad acumulada",choices:new[]{"Cantidad acumulada","Porcentaje adicional"});
            e.Add("quantity","Cantidad acumulada ("+c.Unit+") *","","Contratado: "+c.Quantity.ToString("0.####")+" "+c.Unit+". Máximo: 100 %.",24);
            e.Add("note","Observación (opcional)",max:500);
            var modeField=e.Fields.Single(f=>f.Key=="mode");
            var quantityField=e.Fields.Single(f=>f.Key=="quantity");
            Action updateQuantityField=()=>{
                if(e.Value("mode")=="Porcentaje adicional")
                {
                    quantityField.Label="Porcentaje adicional del corte (%) *";
                    quantityField.Help="Se suma al corte anterior. Contratado: "+c.Quantity.ToString("0.####")+" "+c.Unit+" (equivale al 100 %).";
                }
                else
                {
                    quantityField.Label="Cantidad acumulada ("+c.Unit+") *";
                    quantityField.Help="Contratado: "+c.Quantity.ToString("0.####")+" "+c.Unit+". Máximo: 100 %.";
                }
            };
            modeField.PropertyChanged+=(_,args)=>{if(args.PropertyName=="Value")updateQuantityField();};
            Func<ProgressEntry> read=()=>{
                var value=Parse(e.Value("quantity"),"el acumulado");
                if(e.Value("mode")=="Porcentaje adicional")
                {
                    if(value<=0||value>100||decimal.Round(value,4)!=value)throw new ArgumentException("El porcentaje adicional debe ser mayor a 0 y como máximo 100, con hasta cuatro decimales.");
                    var date=ReadDate(e,"date");
                    var previous=view.History.Where(entry=>entry.Date.Date<date.Date).OrderByDescending(entry=>entry.Date).FirstOrDefault();
                    value=(previous?.Quantity??0m)+c.Quantity*value/100m;
                }
                var p=new ProgressEntry{ConceptId=c.Id,Date=ReadDate(e,"date"),Quantity=value,Note=e.Value("note")};
                Scheduling.ValidateProgressRange(view.Work,p);
                Scheduling.ValidateProgress(c,p,view.History);return p;
            };
            e.Configure(()=>read(),()=>{var p=read();store.AddProgress(view.Work.Id,p);ReloadProgram(view,p.Quantity==c.Quantity?"Concepto completado: 100 %. No admite cantidades superiores.":"Avance guardado sin modificar el programa.",p.Date);},()=>Dialog=null,false);Dialog=e;
        }
    }
}
