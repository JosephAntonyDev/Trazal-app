using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    /// <summary>Qué archivo se entrega: Curva S en PDF o Excel, presupuesto u obra completa.</summary>
    public enum ExportKind { Pdf, Curve, Budget, Work }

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
        /// <summary>Pide dónde guardar y exporta. <paramref name="work"/> es null solo para el presupuesto de todas las obras.</summary>
        public async Task Export(ExportKind kind, Work work, DateTime? cut = null)
        {
            if (busy) return;
            var pdf = kind == ExportKind.Pdf;
            var picker = new SaveFileDialog
            {
                Title = kind == ExportKind.Work ? "Descargar obra completa" : kind == ExportKind.Budget ? "Descargar presupuesto" : "Descargar Curva S",
                Filter = pdf ? "Documento PDF (*.pdf)|*.pdf" : "Libro de Excel (*.xlsx)|*.xlsx",
                FileName = ExportName(kind, work, cut ?? DateTime.Today),
                AddExtension = true, DefaultExt = pdf ? ".pdf" : ".xlsx", OverwritePrompt = true
            };
            if (picker.ShowDialog() != true) return;
            await ExportTo(kind, work, cut ?? DateTime.Today, picker.FileName);
        }

        public async Task<bool> ExportTo(ExportKind kind, Work work, DateTime cut, string path)
        {
            if (busy) return false;
            busy = true; Status = "Preparando " + Path.GetFileName(path) + "…";
            try
            {
                // La lectura es una sola instantánea: el archivo no puede mezclar cambios hechos mientras se escribe.
                await Task.Run(() =>
                {
                    if (kind == ExportKind.Budget)
                        ExcelReport.WriteBudget(work == null ? store.ReadAllWorkData(WorkParts.Concepts) : new List<WorkData> { store.ReadWorkData(work.Id, WorkParts.Concepts) }, path);
                    else
                    {
                        var report = WorkReport.Read(store, work.Id, cut);
                        if (kind == ExportKind.Pdf) PdfReport.Write(report, path);
                        else if (kind == ExportKind.Curve) ExcelReport.WriteCurve(report, path);
                        else ExcelReport.WriteWork(report, path);
                    }
                });
                Status = "Archivo guardado: " + path;
                Toast.Show("Se guardó «" + Path.GetFileName(path) + "».", "Abrir", () => OpenFile(path));
                return true;
            }
            catch (Exception ex)
            {
                Status = ExportError(ex, path);
                Toast.Show(Status);
                return false;
            }
            finally { busy = false; }
        }

        private static string ExportError(Exception ex, string path)
        {
            // El caso más común: el archivo anterior sigue abierto en Excel o en el lector de PDF.
            var inUse = (ex is IOException || ex is UnauthorizedAccessException) && File.Exists(path);
            return inUse ? "No se pudo reemplazar «" + Path.GetFileName(path) + "». Si lo tienes abierto, ciérralo y vuelve a descargarlo, o usa otro nombre."
                : ex is DirectoryNotFoundException ? "No se pudo descargar: esa carpeta ya no está disponible. Elige otra."
                : ex is UnauthorizedAccessException ? "No se pudo descargar: Windows no permite guardar en esa carpeta. Elige otra, por ejemplo Documentos."
                : "No se pudo descargar: " + ex.Message;
        }

        /// <summary>Nombre que se entiende fuera de Trazal, por ejemplo «Camino rural - Curva S - 2026-12-22.xlsx».</summary>
        public static string ExportName(ExportKind kind, Work work, DateTime cut)
        {
            var title = work == null ? "Trazal" : new string(work.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c).ToArray());
            title = string.Join(" ", title.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (title.Length > 60) title = title.Substring(0, 60);
            title = title.Trim(' ', '.');
            return (title == "" ? "Obra" : title) + " - " + (kind == ExportKind.Work ? "Obra completa" : kind == ExportKind.Budget ? "Presupuesto" : "Curva S")
                + " - " + cut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + (kind == ExportKind.Pdf ? ".pdf" : ".xlsx");
        }

        private void OpenFile(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception) { Status = "Este equipo no tiene un programa para abrir el archivo. Está guardado en " + path; Toast.Show(Status); }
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
                WorksPlace.Reset();OpenHome();Status="Restauración completa. Copia anterior: "+saved;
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
                    SummaryText = pendingRestore.SourceName + "\n" + pendingRestore.Summary + "\nPerfil: " + (string.IsNullOrWhiteSpace(pendingRestore.Owner) ? "sin nombre" : pendingRestore.Owner) + "\n\nReemplazará todas las obras y el perfil actual (se guardará una copia automática previa).",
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
