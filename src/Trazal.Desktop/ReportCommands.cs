using System;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        private PreparedRestore pendingRestore;
        public ICommand ShowPerformance { get; private set; }
        public bool IsPerformanceSection => Page is PerformanceViewModel;
        public ICommand RestoreBackup { get; private set; }
        public ICommand ManageBackups { get; private set; }
        internal void ConfigurePerformance()
        {
            ShowPerformance = new ActionCommand(_ => Safe(OpenPerformance));
        }
        private void OpenBackupOptions()
        {
            var e = new Editor
            {
                Section = "TRAZAL / RESPALDOS",
                Title = "Respaldos locales",
                SaveLabel = "Continuar",
                Help = "El respaldo incluye todas las obras, avances, gastos y el perfil. Guárdalo fuera de este equipo para protegerlo ante una falla del disco."
            };
            e.Add("operation", "¿Qué deseas hacer? *", choices: new[] { "Guardar una copia", "Restaurar un respaldo" }, placeholder: "Selecciona una opción");
            e.Configure(() => { if (e.Value("operation") == "") throw new ArgumentException("Selecciona una operación para continuar."); }, () => { Dialog = null; if (e.Value("operation") == "Guardar una copia") Backup.Execute(null); else RestoreBackup.Execute(null); }, () => Dialog = null, false);
            Dialog = e;
        }
        public async Task ExportReport(Work work,DateTime cut,bool pdf)
        {
            if(busy)return;
            var picker=new SaveFileDialog{Title="Exportar reporte de obra",Filter=pdf?"Documento PDF (*.pdf)|*.pdf":"Libro Excel (*.xlsx)|*.xlsx",FileName="Trazal-"+work.Id.Substring(0,8)+"-"+cut.ToString("yyyyMMdd")+(pdf?".pdf":".xlsx"),OverwritePrompt=true};
            if(picker.ShowDialog()!=true)return;
            busy=true;CommandManager.InvalidateRequerySuggested();Status="Preparando reporte…";
            try
            {
                // La lectura es una sola instantánea de la obra: el reporte no puede mezclar cambios hechos mientras se escribe.
                await Task.Run(()=>{var report=WorkReport.Read(store,work.Id,cut);if(pdf)PdfReport.Write(report,picker.FileName);else ExcelReport.Write(report,picker.FileName);});
                Status="Reporte guardado: "+picker.FileName;
            }
            catch(Exception ex){Status="No se pudo exportar el reporte: "+ex.Message;}
            finally{busy=false;CommandManager.InvalidateRequerySuggested();}
        }
        private async void RunRestore()
        {
            var prepared=pendingRestore;pendingRestore=null;
            busy=true;Status="Restaurando respaldo… No cierres Trazal.";
            try
            {
                var saved=await Task.Run(()=>store.Restore(prepared));
                profile=store.GetProfile();Notify(nameof(Welcome));Notify(nameof(Initials));
                theme=store.GetSetting("theme","Sistema");Theme.Apply(theme);Notify(nameof(ThemeName));
                OpenHome();Status="Restauración completa. Copia anterior: "+saved;
            }
            catch(Exception ex){Status="No se pudo restaurar el respaldo: "+ex.Message;}
            finally{prepared.Dispose();busy=false;}
        }
        private async Task ChooseRestore()
        {
            var picker=new OpenFileDialog{Title="Seleccionar respaldo de Trazal",Filter="Respaldo Trazal (*.trazal)|*.trazal",CheckFileExists=true};
            if(picker.ShowDialog()==true)await ReviewRestore(picker.FileName);
        }
        public async Task ReviewRestore(string path)
        {
            if(busy)return;
            busy=true;Status="Verificando respaldo…";
            try
            {
                pendingRestore?.Dispose();pendingRestore=await Task.Run(()=>store.PrepareRestore(path));
                var e = new Editor
                {
                    Section = "TRAZAL / RESTAURAR RESPALDO",
                    Title = "Restaurar respaldo",
                    SaveLabel = "Restaurar",
                    SummaryText = pendingRestore.SourceName + "\n" + pendingRestore.Summary + "\nPerfil: " + pendingRestore.Owner + "\n\nReemplazará todas las obras y el perfil actual (se guardará una copia automática previa).",
                    Help = "Reemplaza TODAS las obras, avances, gastos y el perfil local. No combina datos. Se guardará una copia automática del estado actual en la carpeta de datos de Trazal."
                };
                e.Add("confirm", "Confirmación *", choices: new[] { "Reemplazar los datos actuales con este respaldo" }, placeholder: "Revisa el resumen y confirma el reemplazo");
                e.Configure(() => { if (string.IsNullOrEmpty(e.Value("confirm"))) throw new ArgumentException("Selecciona la confirmación para restaurar este respaldo."); }, () => {
                    Dialog=null;
                    RunRestore();
                },()=>{pendingRestore?.Dispose();pendingRestore=null;Dialog=null;Status="Restauración cancelada. Tus datos siguen intactos.";},false);
                Dialog=e;Status="Respaldo verificado. Revisa los datos antes de restaurar.";
            }
            catch(Exception ex){Status="No se pudo preparar el respaldo: "+ex.Message;}
            finally{busy=false;CommandManager.InvalidateRequerySuggested();}
        }
    }
}
