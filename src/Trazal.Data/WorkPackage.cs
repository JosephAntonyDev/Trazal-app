using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Trazal.Core;

namespace Trazal.Data
{
    /// <summary>Qué relación tiene una obra del archivo con las que ya están en este equipo.</summary>
    public enum PackageWorkState { New, Same, Different, InCloud }

    public sealed class PackageWork
    {
        public Work Work { get; internal set; }
        public PackageWorkState State { get; internal set; }
        /// <summary>Lo que trae el archivo y, si la obra ya existe con otros datos, lo que hay en este equipo.</summary>
        public string Incoming { get; internal set; } = "";
        public string Current { get; internal set; } = "";
        public bool CanImport => State == PackageWorkState.New || State == PackageWorkState.Different;
    }

    /// <summary>Archivo de obras ya verificado y listo para elegir qué se agrega.</summary>
    public sealed class PreparedWorkPackage : IDisposable
    {
        internal PreparedRestore Snapshot { get; }
        internal string Destination { get; }
        internal string AccountTag { get; }
        internal string TargetTag { get; }
        public string SourceName { get; }
        public IReadOnlyList<PackageWork> Works { get; }
        /// <summary>El archivo salió de una cuenta distinta de la que está activa, o no hay cuenta activa.</summary>
        public bool FromAnotherAccount => AccountTag != "" && AccountTag != TargetTag;
        internal PreparedWorkPackage(PreparedRestore snapshot, string destination, string sourceName, string accountTag, string targetTag, List<PackageWork> works)
        { Snapshot = snapshot; Destination = destination; SourceName = sourceName; AccountTag = accountTag; TargetTag = targetTag; Works = works.AsReadOnly(); }
        public void Dispose() => Snapshot.Dispose();
    }

    public sealed class WorkPackageResult
    {
        public int Added { get; internal set; }
        public int Replaced { get; internal set; }
        public int Skipped { get; internal set; }
        public string BackupPath { get; internal set; } = "";
    }

    /// <summary>
    /// Todas las obras en un .zip para llevarlas a otra computadora: una copia exacta de los datos, que Trazal vuelve a
    /// leer, y un Excel de cada obra para consultarla sin Trazal. No incluye el perfil, las preferencias ni la cuenta.
    /// </summary>
    public sealed partial class LocalStore
    {
        internal const string PackageData = "obras.trazal";
        // Límite de lo que se descomprime: un archivo dañado o malicioso no debe llenar el disco.
        internal const long MaxPackageData = 1024L * 1024 * 1024;

        /// <summary>Identifica la cuenta sin escribirla en el archivo.</summary>
        public static string PackageAccountTag(string uid, string origin)
            => string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(origin) ? "" : SyncJson.Hash("trazal-obras\n" + uid + "\n" + origin);

        public int ExportWorks(string path, DateTime cut, Action<int, int> progress = null, CancellationToken cancellation = default(CancellationToken))
        {
            var folder = PackageFolder();
            try
            {
                // Todo sale de una sola instantánea: los Excel y los datos no pueden diferir aunque se siga trabajando.
                var data = Path.Combine(folder, PackageData);
                Backup(data);
                var snapshot = new LocalStore(data, false);
                snapshot.KeepOnlyWorks();
                var works = snapshot.GetWorks();
                if (works.Count == 0) throw new InvalidOperationException("Todavía no hay obras para descargar.");
                WorkReport.WriteAtomically(path, file =>
                {
                    using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
                    using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                    {
                        WriteText(zip, "LEEME.txt", PackageReadme(works));
                        AddFile(zip, PackageData, data, CompressionLevel.Optimal);
                        for (int i = 0; i < works.Count; i++)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            progress?.Invoke(i + 1, works.Count);
                            var book = Path.Combine(folder, "obra.xlsx");
                            ExcelReport.WriteWork(WorkReport.Read(snapshot, works[i].Id, cut), book);
                            // El .xlsx ya viene comprimido: volver a hacerlo solo gasta tiempo.
                            AddFile(zip, "Excel/" + PackageName(i, works[i].Title), book, CompressionLevel.NoCompression);
                        }
                    }
                });
                return works.Count;
            }
            finally { DeleteFolder(folder); }
        }

        public PreparedWorkPackage PrepareWorkPackage(string source, string accountTag = "")
        {
            source = Path.GetFullPath(source);
            var folder = PackageFolder();
            PreparedRestore snapshot = null;
            try
            {
                var data = source;
                if (IsZip(source)) { data = Path.Combine(folder, PackageData); ExtractData(source, data); }
                snapshot = PrepareRestore(data);
                var incoming = new LocalStore(snapshot.FilePath, false);
                var works = incoming.GetWorks();
                if (works.Count == 0) throw new ArgumentException("El archivo no trae obras.");
                var tag = incoming.ReadPackageTag();
                return new PreparedWorkPackage(snapshot, FilePath, Path.GetFileName(source), tag, accountTag ?? "", Compare(incoming, works));
            }
            catch (InvalidDataException ex) { snapshot?.Dispose(); throw new ArgumentException("El archivo .zip está dañado o incompleto. Vuelve a copiarlo desde la otra computadora.", ex); }
            catch (SQLiteException ex) { snapshot?.Dispose(); throw new ArgumentException("Los datos del archivo están dañados. Vuelve a descargarlo en la otra computadora.", ex); }
            catch { snapshot?.Dispose(); throw; }
            finally { DeleteFolder(folder); }
        }

        /// <summary>Agrega las obras elegidas. Las que ya existen con otros datos se reemplazan solo porque se eligieron.</summary>
        public WorkPackageResult ImportWorks(PreparedWorkPackage prepared, IEnumerable<string> workIds)
        {
            if (prepared == null || prepared.Destination != FilePath || !File.Exists(prepared.Snapshot.FilePath))
                throw new ArgumentException("Vuelve a elegir el archivo de obras.");
            var ids = (workIds ?? Enumerable.Empty<string>()).Distinct().ToList();
            var known = prepared.Works.ToDictionary(w => w.Work.Id);
            if (ids.Count == 0 || ids.Any(id => !known.ContainsKey(id) || !known[id].CanImport))
                throw new ArgumentException("Selecciona al menos una obra de la lista.");
            var result = new WorkPackageResult { BackupPath = SafetyPath("Antes-de-importar-obras-") };
            Backup(result.BackupPath);
            var sameAccount = prepared.AccountTag != "" && prepared.AccountTag == prepared.TargetTag;
            using (var db = Open())
            {
                Execute(db, "ATTACH DATABASE @p0 AS local_copy", null, prepared.Snapshot.FilePath);
                using (var tx = db.BeginTransaction())
                {
                    foreach (var id in ids)
                    {
                        var exists = Scalar(db, "SELECT id FROM works WHERE id=@p0", tx, id) != null;
                        // La lista pudo quedar atrás: nunca se reemplaza algo que no se mostró como diferente ni lo que ya está en la nube.
                        if (exists && (known[id].State != PackageWorkState.Different || HasCloudRecord(db, tx, id))) { result.Skipped++; continue; }
                        if (exists)
                        {
                            DeleteWorkContent(db, tx, id);
                            Execute(db, "DELETE FROM works WHERE id=@p0", tx, id);
                        }
                        CopyWorkFromAttached(db, tx, id);
                        // Con la misma cuenta se conserva la revisión; sin ella, la nube tomaría la obra por ajena y quedaría en conflicto.
                        if (sameAccount) CopySyncState(db, tx, id);
                        if (exists) result.Replaced++; else result.Added++;
                    }
                    tx.Commit();
                }
            }
            return result;
        }

        private List<PackageWork> Compare(LocalStore incoming, List<Work> works)
        {
            var rows = new List<PackageWork>();
            using (var mine = Open()) using (var theirs = incoming.Open())
            using (var myView = BeginRead(mine)) using (var theirView = BeginRead(theirs))
                foreach (var work in works)
                {
                    var file = Capture(theirs, theirView, work.Id);
                    var here = Capture(mine, myView, work.Id);
                    var row = new PackageWork { Work = work, Incoming = Describe(file) };
                    if (here != null)
                    {
                        row.Current = (here.Work.Title == file.Work.Title ? "" : "«" + here.Work.Title + "» · ") + Describe(here);
                        row.State = file.ToJson() == here.ToJson() ? PackageWorkState.Same
                            : HasCloudRecord(mine, myView, work.Id) ? PackageWorkState.InCloud : PackageWorkState.Different;
                    }
                    rows.Add(row);
                }
            return rows;
        }

        private static string Describe(SyncDocument d)
        {
            var parts = new List<string>();
            Action<int, string> count = (n, name) => { if (n > 0) parts.Add(n.ToString("N0", Mexican) + " " + name + (n == 1 ? "" : "s")); };
            count(d.Concepts.Count, "concepto"); count(d.Progress.Count, "avance");
            count(d.Expenses.Count, "gasto"); count(d.Incomes?.Count ?? 0, "cobro");
            return parts.Count == 0 ? "sin conceptos ni movimientos" : string.Join(" · ", parts);
        }
        private static readonly CultureInfo Mexican = CultureInfo.GetCultureInfo("es-MX");

        // Deja solo las obras. La cuenta se cambia por una huella que no permite saber de quién es.
        private void KeepOnlyWorks()
        {
            using (var db = Open())
            {
                using (var tx = db.BeginTransaction())
                {
                    string uid = "", origin = "";
                    using (var cmd = Command(db, "SELECT uid,origin FROM cloud_identity WHERE id=1", tx)) using (var r = cmd.ExecuteReader())
                        if (r.Read()) { uid = r.GetString(0); origin = r.GetString(1); }
                    Execute(db, "DELETE FROM settings; DELETE FROM cloud_identity;", tx);
                    if (uid == "") Execute(db, "DELETE FROM cloud_outbox; DELETE FROM cloud_state;", tx);
                    else Execute(db, "INSERT INTO cloud_identity(id,uid,origin,cursor) VALUES(1,@p0,'','0')", tx, PackageAccountTag(uid, origin));
                    tx.Commit();
                }
                // Reescribe el archivo: lo borrado deja de estar físicamente en él.
                Execute(db, "VACUUM");
            }
        }

        private string ReadPackageTag()
        {
            using (var db = Open())
            {
                string uid = "", origin = "";
                using (var cmd = Command(db, "SELECT uid,origin FROM cloud_identity WHERE id=1")) using (var r = cmd.ExecuteReader())
                    if (r.Read()) { uid = r.GetString(0); origin = r.GetString(1); }
                // Un respaldo .trazal común guarda la cuenta; el archivo de obras, solo su huella.
                return origin != "" ? PackageAccountTag(uid, origin) : Regex.IsMatch(uid, "^[0-9a-f]{64}$") ? uid : "";
            }
        }

        private static void CopySyncState(SQLiteConnection db, SQLiteTransaction tx, string workId)
        {
            var state = Query(db, tx, MapState, "SELECT work_id,revision,synced_hash,conflict FROM local_copy.cloud_state WHERE work_id=@p0", workId).SingleOrDefault();
            if (state == null || !Regex.IsMatch(state.Revision, "^[0-9]{1,18}$") || !Regex.IsMatch(state.Hash, "^([0-9a-f]{64})?$")) return;
            Execute(db, "INSERT OR REPLACE INTO cloud_state(work_id,revision,synced_hash,conflict) VALUES(@p0,@p1,@p2,@p3)", tx, workId, state.Revision, state.Hash, state.Conflict);
            // Un envío a medias se repite con el mismo identificador: el servidor lo reconoce y no lo duplica.
            Execute(db, "INSERT OR REPLACE INTO cloud_outbox(work_id,request_id,revision,payload,hash) SELECT work_id,request_id,revision,payload,hash FROM local_copy.cloud_outbox WHERE work_id=@p0", tx, workId);
        }

        private static bool IsZip(string path)
        {
            using (var stream = File.OpenRead(path)) return stream.ReadByte() == 'P' && stream.ReadByte() == 'K';
        }

        private static void ExtractData(string source, string destination)
        {
            using (var stream = File.OpenRead(source))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                // Se acepta dentro de una carpeta por si alguien descomprimió el .zip y lo volvió a armar.
                var entries = zip.Entries.Where(e => string.Equals(e.Name, PackageData, StringComparison.OrdinalIgnoreCase)).ToList();
                if (entries.Count != 1)
                    throw new ArgumentException(zip.Entries.Any(e => e.Name.StartsWith("[Content_Types]", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".xls", StringComparison.OrdinalIgnoreCase))
                        ? "Este archivo trae Excel, no las obras de Trazal. Si es un .zip, extráelo; después usa «Importar desde Excel»."
                        : "Este .zip no se descargó desde Trazal. Usa el que se crea con «Descargar todas» en Mis obras.");
                using (var input = entries[0].Open())
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                {
                    var buffer = new byte[81920]; long total = 0; int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if ((total += read) > MaxPackageData) throw new ArgumentException("El archivo es demasiado grande para importarlo.");
                        output.Write(buffer, 0, read);
                    }
                }
            }
        }

        private static void AddFile(ZipArchive zip, string name, string path, CompressionLevel level)
        {
            using (var input = File.OpenRead(path)) using (var output = zip.CreateEntry(name, level).Open()) input.CopyTo(output);
        }

        private static void WriteText(ZipArchive zip, string name, string text)
        {
            // Con BOM: el Bloc de notas de Windows 7 muestra bien los acentos.
            using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(true))) writer.Write(text);
        }

        // Sin acentos ni símbolos: el Explorador de Windows 7 no los muestra bien dentro de un .zip.
        internal static string PackageName(int index, string title)
        {
            var plain = new string((title ?? "").Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                .Select(c => c < 128 && (char.IsLetterOrDigit(c) || c == '-') ? c : ' ').ToArray());
            plain = string.Join(" ", plain.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (plain.Length > 60) plain = plain.Substring(0, 60).Trim();
            return (index + 1).ToString("000", Inv) + " " + (plain == "" ? "Obra" : plain) + ".xlsx";
        }

        private static string PackageReadme(List<Work> works)
        {
            var lines = new List<string>
            {
                "TUS OBRAS DE TRAZAL",
                "Descargadas el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", Inv) + " · " + works.Count + (works.Count == 1 ? " obra" : " obras"),
                "",
                "PARA PASARLAS A OTRA COMPUTADORA",
                "1. Copia este archivo .zip a la otra computadora. No hace falta extraerlo.",
                "2. Abre Trazal y entra a Mis obras.",
                "3. Pulsa «Importar .zip», elige este archivo y revisa la lista.",
                "Las obras se agregan a las que ya tengas; no se borra ninguna.",
                "Si usas una cuenta, inicia sesión antes de importar.",
                "",
                "QUÉ TRAE",
                "- obras.trazal: los datos completos, que Trazal lee al importar. No lo modifiques.",
                "- Excel: un libro por obra, para consultarla o compartirla sin Trazal.",
                "No incluye tu perfil ni tu cuenta. Para eso usa «Guardar respaldo».",
                "Los archivos no están cifrados: guárdalos en un lugar seguro.",
                "",
                "OBRAS"
            };
            lines.AddRange(works.Select((w, i) => (i + 1).ToString("000", Inv) + "  " + w.Title));
            return string.Join("\r\n", lines) + "\r\n";
        }

        private string PackageFolder()
        {
            var folder = Path.Combine(Path.GetDirectoryName(FilePath), "obras-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private string SafetyPath(string prefix)
            => Path.Combine(Path.GetDirectoryName(FilePath), prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv) + "-" + Guid.NewGuid().ToString("N") + ".trazal");

        private static void DeleteFolder(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
