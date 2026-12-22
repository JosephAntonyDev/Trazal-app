using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using Trazal.Core;
using Trazal.Data;

namespace Trazal.Desktop
{
    /// <summary>Todas las obras en un .zip: descargarlas y volver a traerlas en otra computadora.</summary>
    public sealed partial class ShellViewModel
    {
        internal WorksPlace WorksPlace { get; } = new WorksPlace();
        public ICommand ExportAllWorks { get; private set; }
        public ICommand ImportAllWorks { get; private set; }

        internal void ConfigurePackages()
        {
            int size;
            if (int.TryParse(store.GetSetting("worksPerPage"), NumberStyles.None, CultureInfo.InvariantCulture, out size)) WorksPlace.Size = size;
            ExportAllWorks = new ActionCommand(async _ => await ChoosePackageDestination(), _ => !busy && !DialogOpen && !((Page as HomeViewModel)?.NoWorks ?? false));
            ImportAllWorks = new ActionCommand(async _ => await ChoosePackage(), _ => !busy && !DialogOpen);
        }
        internal void SaveWorksPerPage(int size) => Safe(() => store.SaveSetting("worksPerPage", size.ToString(CultureInfo.InvariantCulture)));

        private async Task ChoosePackageDestination()
        {
            var picker = new SaveFileDialog
            {
                Title = "Descargar todas mis obras", Filter = "Archivo comprimido (*.zip)|*.zip", AddExtension = true, DefaultExt = ".zip", OverwritePrompt = true,
                FileName = "Mis obras de Trazal - " + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip"
            };
            if (picker.ShowDialog() == true) await ExportAllTo(picker.FileName);
        }

        public async Task<bool> ExportAllTo(string path)
        {
            if (busy) return false;
            busy = true; Status = "Preparando tus obras…";
            // Se crea aquí para que los avisos lleguen al hilo de la ventana.
            var progress = new Progress<string>(message => { if (busy) Status = message; });
            try
            {
                var count = await Task.Run(() => store.ExportWorks(path, DateTime.Today, (done, total) => ((IProgress<string>)progress).Report("Preparando obra " + done + " de " + total + "…")));
                busy = false;
                Status = WorkPackageViewModel.Works(count) + (count == 1 ? " guardada en " : " guardadas en ") + path;
                Toast.Show("Se guardó «" + Path.GetFileName(path) + "» con " + WorkPackageViewModel.Works(count) + ".", "Ver archivo", () => ShowInFolder(path));
                return true;
            }
            catch (Exception ex) { busy = false; Status = ExportError(ex, path); Toast.Show(Status); return false; }
            finally { busy = false; }
        }

        private async Task ChoosePackage()
        {
            var picker = new OpenFileDialog { Title = "Elige el archivo con tus obras", Filter = "Obras de Trazal (*.zip;*.trazal)|*.zip;*.trazal", CheckFileExists = true };
            if (picker.ShowDialog() == true) await OpenPackage(picker.FileName);
        }

        public async Task<bool> OpenPackage(string path)
        {
            if (busy) return false;
            busy = true; Status = "Revisando las obras del archivo…";
            var uid = accountSession?.Current?.Uid;
            var tag = LocalStore.PackageAccountTag(uid, syncOrigin);
            try
            {
                var prepared = await Task.Run(() => store.PrepareWorkPackage(path, tag));
                Page = new WorkPackageViewModel(this, prepared, uid != null);
                Location = "Mis obras / Importar .zip";
                Status = "Archivo revisado. Todavía no se ha importado nada.";
                return true;
            }
            catch (Exception ex)
            {
                Status = "No se pudo abrir el archivo: " + ex.Message;
                Toast.Show(Status);
                return false;
            }
            finally { busy = false; }
        }

        internal void ConfirmPackage(WorkPackageViewModel page)
        {
            if (page.Replaced == 0) { RunPackageImport(page); return; }
            var e = new Editor
            {
                Section = "TRAZAL / IMPORTAR OBRAS",
                Title = page.Replaced == 1 ? "¿Reemplazar la obra de este equipo?" : "¿Reemplazar " + page.Replaced + " obras de este equipo?",
                SaveLabel = "Sí, reemplazar",
                ShowRequiredLegend = false,
                SummaryText = (page.Replaced == 1 ? "La obra marcada quedará como está en el archivo. Se pierde lo que tenga aquí y no esté allá."
                    : "Las obras marcadas quedarán como están en el archivo. Se pierde lo que tengan aquí y no esté allá.") + " Antes se guarda un respaldo automático.",
                Help = "Si no estás seguro, cancela y desmárcalas: las demás obras se pueden importar sin tocar las que ya tienes."
            };
            e.Configure(() => { }, () => { Dialog = null; RunPackageImport(page); }, () => Dialog = null, false);
            Dialog = e;
        }

        private async void RunPackageImport(WorkPackageViewModel page) => await ImportPackage(page);

        internal async Task<bool> ImportPackage(WorkPackageViewModel page)
        {
            if (busy) return false;
            busy = true; Status = "Importando tus obras… No cierres Trazal.";
            try
            {
                var result = await Task.Run(() => page.Import(store));
                busy = false;
                WorksPlace.Reset();
                OpenHome();
                var message = result.Replaced == 0 ? WorkPackageViewModel.Works(result.Added) + (result.Added == 1 ? " agregada." : " agregadas.")
                    : (result.Added == 0 ? "" : WorkPackageViewModel.Works(result.Added) + (result.Added == 1 ? " agregada y " : " agregadas y ")) + result.Replaced + (result.Replaced == 1 ? " reemplazada." : " reemplazadas.");
                if (result.Skipped > 0) message += " " + result.Skipped + " sin cambios.";
                Status = message + " Respaldo anterior: " + result.BackupPath;
                Toast.Show(message);
                return true;
            }
            catch (Exception ex)
            {
                Status = "No se importó ninguna obra; las tuyas siguen intactas. " + ex.Message;
                Toast.Show(Status);
                return false;
            }
            finally { busy = false; }
        }

        private void ShowInFolder(string path)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception) { Status = "El archivo está guardado en " + path; }
        }
    }
}
