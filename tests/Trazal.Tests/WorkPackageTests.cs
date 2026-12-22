using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Trazal.Core;
using Trazal.Data;
using Trazal.Desktop;

namespace Trazal.Tests
{
    internal static partial class Program
    {
        private static LocalStore EmptyStore(string folder, string name) => new LocalStore(Path.Combine(folder, name, "trazal.db"));

        private static SyncResult SyncAll(LocalStore store, FakeCloud cloud)
            => new SyncEngine(store, cloud, cloud.User).RunAsync(CancellationToken.None).GetAwaiter().GetResult();

        private static bool FileContains(string path, string text)
            => Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(text);

        private static void WorkPackageTests(string folder)
        {
            folder = Path.Combine(folder, "package");
            Directory.CreateDirectory(folder);

            Check("El .zip lleva todas las obras completas a otra computadora, sin perfil", () =>
            {
                var source = ReportFixture(Path.Combine(folder, "a"), financial: true);
                source.SaveProfile(new Profile { FirstName = "Nombre privado", Company = "Empresa privada" });
                source.SaveWork(new Work { Title = "Drenaje: ñandú / 2.ª etapa", Type = Work.Types[1] });
                source.SaveWork(new Work { Title = "Drenaje: ñandú / 2.ª etapa", Type = Work.Types[1] });
                var zip = Path.Combine(folder, "obras.zip");
                int calls = 0;
                Equal(3, source.ExportWorks(zip, DateTime.Today, (done, total) => { calls++; Equal(calls, done); Equal(3, total); }));
                Equal(3, calls);
                using (var archive = ZipFile.OpenRead(zip))
                {
                    var names = archive.Entries.Select(e => e.FullName).ToList();
                    Equal(5, names.Count); Equal(5, names.Distinct().Count());
                    Equal(true, names.Contains("LEEME.txt")); Equal(true, names.Contains("obras.trazal"));
                    Equal(3, names.Count(n => n.StartsWith("Excel/") && n.EndsWith(".xlsx")));
                    // El Explorador de Windows 7 no muestra bien los acentos dentro de un .zip.
                    Equal(true, names.All(n => n.All(c => c < 128)));
                    var data = Path.Combine(folder, "extraido.trazal");
                    archive.GetEntry("obras.trazal").ExtractToFile(data);
                    Equal(false, FileContains(data, "Nombre privado")); Equal(false, FileContains(data, "Empresa privada"));
                    var book = Path.Combine(folder, "extraido.xlsx");
                    archive.Entries.First(e => e.FullName.Contains("Banqueta")).ExtractToFile(book);
                    Equal(true, ExcelWork.Read(new[] { book }).Parts.Count > 0);
                }
                Equal(0, Directory.GetDirectories(Path.GetDirectoryName(source.FilePath), "obras-*").Length);

                var target = EmptyStore(folder, "b");
                target.SaveProfile(new Profile { FirstName = "Equipo nuevo" });
                using (var prepared = target.PrepareWorkPackage(zip))
                {
                    Equal(3, prepared.Works.Count); Equal(true, prepared.Works.All(w => w.State == PackageWorkState.New)); Equal(false, prepared.FromAnotherAccount);
                    var result = target.ImportWorks(prepared, prepared.Works.Select(w => w.Work.Id));
                    Equal(3, result.Added); Equal(0, result.Replaced); Equal(true, File.Exists(result.BackupPath));
                }
                foreach (var work in source.GetWorks())
                    Equal(source.CaptureSyncDocument(work.Id).ToJson(), target.CaptureSyncDocument(work.Id).ToJson());
                Equal("Equipo nuevo", target.GetProfile().FirstName);
                using (var again = target.PrepareWorkPackage(zip))
                {
                    Equal(true, again.Works.All(w => w.State == PackageWorkState.Same && !w.CanImport));
                    Reject(() => target.ImportWorks(again, again.Works.Select(w => w.Work.Id)));
                    Reject(() => target.ImportWorks(again, new string[0]));
                }
                Equal(0, Directory.GetDirectories(Path.GetDirectoryName(target.FilePath)).Length);
            });

            Check("Importar conserva lo que ya hay y reemplaza una obra solo si se elige", () =>
            {
                var source = ReportFixture(Path.Combine(folder, "c")); var work = source.GetWorks().Single();
                var zip = Path.Combine(folder, "cambios.zip"); source.ExportWorks(zip, DateTime.Today);
                var target = EmptyStore(folder, "d");
                using (var prepared = target.PrepareWorkPackage(zip)) target.ImportWorks(prepared, new[] { work.Id });
                target.SaveWork(new Work { Title = "Solo aquí", Type = Work.Types[0] });
                var expense = target.GetExpenses(work.Id).First(); expense.Description = "Editado aquí"; target.SaveExpense(expense);
                var edited = target.CaptureSyncDocument(work.Id).ToJson();
                using (var prepared = target.PrepareWorkPackage(zip))
                {
                    var row = prepared.Works.Single();
                    Equal(PackageWorkState.Different, row.State); Equal(true, row.CanImport); Equal(true, row.Current.Contains("gastos"));
                    Equal(edited, target.CaptureSyncDocument(work.Id).ToJson());
                    var result = target.ImportWorks(prepared, new[] { work.Id });
                    Equal(0, result.Added); Equal(1, result.Replaced);
                    Equal(edited, new LocalStore(result.BackupPath).CaptureSyncDocument(work.Id).ToJson());
                }
                Equal(source.CaptureSyncDocument(work.Id).ToJson(), target.CaptureSyncDocument(work.Id).ToJson());
                Equal(2, target.GetWorks().Count);
            });

            Check("Cambiar de computadora con la misma cuenta no deja obras en conflicto", () =>
            {
                var cloud = new FakeCloud();
                var old = ReportFixture(Path.Combine(folder, "e")); var work = old.GetWorks().Single();
                Equal(1, SyncAll(old, cloud).Uploaded);
                var zip = Path.Combine(folder, "cuenta.zip"); old.ExportWorks(zip, DateTime.Today);
                using (var archive = ZipFile.OpenRead(zip))
                {
                    var data = Path.Combine(folder, "cuenta.trazal"); archive.GetEntry("obras.trazal").ExtractToFile(data);
                    Equal(false, FileContains(data, cloud.User)); Equal(false, FileContains(data, cloud.Origin));
                }
                var tag = LocalStore.PackageAccountTag(cloud.User, cloud.Origin);
                var renewed = EmptyStore(folder, "f");
                using (var prepared = renewed.PrepareWorkPackage(zip, tag))
                { Equal(false, prepared.FromAnotherAccount); renewed.ImportWorks(prepared, new[] { work.Id }); }
                var first = SyncAll(renewed, cloud);
                Equal(0, first.Uploaded); Equal(0, first.Conflicts); Equal(0, first.Errors.Count);
                var expense = renewed.GetExpenses(work.Id).First(); expense.Description = "Desde la nueva"; renewed.SaveExpense(expense);
                var second = SyncAll(renewed, cloud);
                Equal(1, second.Uploaded); Equal(0, second.Conflicts);
                // La anterior sigue funcionando y recibe el cambio.
                Equal(1, SyncAll(old, cloud).Downloaded);
                using (var prepared = renewed.PrepareWorkPackage(zip, tag))
                {
                    Equal(PackageWorkState.InCloud, prepared.Works.Single().State);
                    Reject(() => renewed.ImportWorks(prepared, new[] { work.Id }));
                }
                // En otra cuenta entra como obra propia, sin arrastrar el estado de la primera.
                var other = EmptyStore(folder, "g");
                using (var prepared = other.PrepareWorkPackage(zip, LocalStore.PackageAccountTag("otra", cloud.Origin)))
                { Equal(true, prepared.FromAnotherAccount); other.ImportWorks(prepared, new[] { work.Id }); }
                Equal(0, other.GetSyncStates().Count);
                using (var prepared = EmptyStore(folder, "h").PrepareWorkPackage(zip)) Equal(true, prepared.FromAnotherAccount);
            });

            Check("Un archivo atrasado se actualiza desde la nube en vez de quedar en conflicto", () =>
            {
                var cloud = new FakeCloud();
                var old = ReportFixture(Path.Combine(folder, "i")); var work = old.GetWorks().Single(); SyncAll(old, cloud);
                var zip = Path.Combine(folder, "atrasado.zip"); old.ExportWorks(zip, DateTime.Today);
                var expense = old.GetExpenses(work.Id).First(); expense.Description = "Cambio posterior al .zip"; old.SaveExpense(expense); SyncAll(old, cloud);
                var renewed = EmptyStore(folder, "j");
                using (var prepared = renewed.PrepareWorkPackage(zip, LocalStore.PackageAccountTag(cloud.User, cloud.Origin))) renewed.ImportWorks(prepared, new[] { work.Id });
                var result = SyncAll(renewed, cloud);
                Equal(0, result.Conflicts); Equal(1, result.Downloaded);
                Equal(old.CaptureSyncDocument(work.Id).ToJson(), renewed.CaptureSyncDocument(work.Id).ToJson());
            });

            Check("Archivos ajenos, dañados o vacíos se rechazan sin tocar las obras", () =>
            {
                var store = ReportFixture(Path.Combine(folder, "k")); var before = store.CaptureSyncDocument(store.GetWorks().Single().Id).ToJson();
                var zip = Path.Combine(folder, "bueno.zip"); store.ExportWorks(zip, DateTime.Today);
                Func<string, Action<ZipArchive>, string> make = (name, fill) =>
                {
                    var path = Path.Combine(folder, name);
                    using (var archive = ZipFile.Open(path, ZipArchiveMode.Create)) fill(archive);
                    return path;
                };
                Func<string, string> message = path => { try { using (store.PrepareWorkPackage(path)) { } } catch (ArgumentException ex) { return ex.Message; } throw new Exception("Se aceptó " + path); };
                Equal(true, message(make("fotos.zip", a => a.CreateEntry("foto.jpg"))).Contains("no se descargó desde Trazal"));
                Equal(true, message(make("excel.zip", a => a.CreateEntry("Catálogo.xlsx"))).Contains("Importar desde Excel"));
                Equal(true, message(make("doble.zip", a => { a.CreateEntry("1/obras.trazal"); a.CreateEntry("2/obras.trazal"); })).Contains("no se descargó desde Trazal"));
                message(make("falso.zip", a => { using (var w = new StreamWriter(a.CreateEntry("obras.trazal").Open())) w.Write("esto no es una base de datos"); }));
                var bytes = File.ReadAllBytes(zip);
                File.WriteAllBytes(Path.Combine(folder, "cortado.zip"), bytes.Take(bytes.Length / 2).ToArray());
                Equal(true, message(Path.Combine(folder, "cortado.zip")).Contains("dañado"));
                var text = Path.Combine(folder, "texto.zip"); File.WriteAllText(text, "hola"); message(text);
                var blank = Path.Combine(folder, "vacio.zip"); File.WriteAllText(blank, ""); message(blank);
                var none = EmptyStore(folder, "l"); bool empty = false;
                try { none.ExportWorks(Path.Combine(folder, "nada.zip"), DateTime.Today); } catch (InvalidOperationException) { empty = true; }
                Equal(true, empty); Equal(false, File.Exists(Path.Combine(folder, "nada.zip")));
                // Vuelto a comprimir dentro de una carpeta, y un respaldo común, también sirven.
                var loose = Path.Combine(folder, "suelto"); ZipFile.ExtractToDirectory(zip, loose);
                var again = Path.Combine(folder, "rearmado.zip"); ZipFile.CreateFromDirectory(loose, again, CompressionLevel.Fastest, true);
                using (var prepared = none.PrepareWorkPackage(again)) Equal(1, prepared.Works.Count);
                var backup = Path.Combine(folder, "comun.trazal"); store.Backup(backup);
                using (var prepared = none.PrepareWorkPackage(backup)) Equal(1, prepared.Works.Count);
                Equal(before, store.CaptureSyncDocument(store.GetWorks().Single().Id).ToJson());
                Equal(0, Directory.GetDirectories(Path.GetDirectoryName(store.FilePath)).Length);
            });

            Check("La pantalla de importar agrega lo nuevo y pide confirmar antes de reemplazar", () =>
            {
                var source = ReportFixture(Path.Combine(folder, "m")); var work = source.GetWorks().Single();
                source.SaveWork(new Work { Title = "Nueva", Type = Work.Types[0] });
                var zip = Path.Combine(folder, "pantalla.zip");
                var target = EmptyStore(folder, "n");
                var previous = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                try
                {
                    var from = new ShellViewModel(source);
                    Equal(true, from.ExportAllWorks.CanExecute(null));
                    var export = from.ExportAllTo(zip); Equal(true, from.IsBusy); PumpUntil(() => export.IsCompleted);
                    Equal(true, export.Result); Equal(true, from.Status.StartsWith("2 obras guardadas"));
                    var shell = new ShellViewModel(target);
                    Equal(false, shell.ExportAllWorks.CanExecute(null)); Equal(true, shell.ImportAllWorks.CanExecute(null));
                    var bad = shell.OpenPackage(Path.Combine(folder, "fotos.zip")); PumpUntil(() => bad.IsCompleted);
                    Equal(false, bad.Result); Equal(true, shell.Page is HomeViewModel); Equal(false, shell.IsBusy);
                    var open = shell.OpenPackage(zip); PumpUntil(() => open.IsCompleted);
                    var page = (WorkPackageViewModel)shell.Page;
                    Equal("Importar 2 obras", page.SaveLabel); Equal(true, shell.IsWorksSection);
                    page.Rows.Single(r => r.Title == "Nueva").Include = false; Equal("Importar 1 obra", page.SaveLabel);
                    page.SelectNone.Execute(null); Equal(false, page.Save.CanExecute(null)); Equal(true, page.HasBlocking);
                    page.Rows.Single(r => r.Id == work.Id).Include = true;
                    page.Save.Execute(null); PumpUntil(() => !shell.IsBusy);
                    Equal(1, target.GetWorks().Count); Equal(true, shell.Page is HomeViewModel);
                    var expense = target.GetExpenses(work.Id).First(); expense.Description = "Editado"; target.SaveExpense(expense);
                    open = shell.OpenPackage(zip); PumpUntil(() => open.IsCompleted);
                    page = (WorkPackageViewModel)shell.Page;
                    Equal(1, page.Added); Equal(0, page.Replaced);
                    page.SelectAll.Execute(null); Equal("Agregar 1 y reemplazar 1", page.SaveLabel);
                    page.Save.Execute(null); Equal(true, shell.DialogOpen); Equal(1, target.GetWorks().Count);
                    shell.Dialog.Cancel.Execute(null); Equal(false, shell.DialogOpen); Equal("Editado", target.GetExpenses(work.Id).First(e => e.Id == expense.Id).Description);
                    page.Save.Execute(null); shell.Dialog.Save.Execute(null); PumpUntil(() => !shell.IsBusy);
                    Equal(2, target.GetWorks().Count); Equal(source.CaptureSyncDocument(work.Id).ToJson(), target.CaptureSyncDocument(work.Id).ToJson());
                    shell.Dispose(); from.Dispose();
                }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
            });

            Check("Mis obras se divide en páginas y recuerda dónde estabas", () =>
            {
                var store = EmptyStore(folder, "o");
                for (int i = 1; i <= 100; i++)
                    store.SaveWork(new Work { Title = "Obra " + i.ToString("000"), Type = Work.Types[i % 2], CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(i) });
                var shell = new ShellViewModel(store); var home = (HomeViewModel)shell.Page;
                Func<string> slots = () => string.Join(" ", home.Pager.Slots.Select(s => s.IsCurrent ? "[" + s.Label + "]" : s.Label));
                Equal(12, home.Items.Count); Equal("Obra 100", home.Items[0].Work.Title); Equal("Mostrando 1–12 de 100", home.Pager.Range);
                Equal("[1] 2 3 4 5 … 9", slots()); Equal(false, home.Pager.Previous.CanExecute(null)); Equal(true, home.PortfolioSummary.StartsWith("100 obras"));
                home.Pager.Slots.Last().Open.Execute(null);
                Equal("1 … 5 6 7 8 [9]", slots()); Equal(4, home.Items.Count); Equal(false, home.Pager.Next.CanExecute(null)); Equal("Mostrando 97–100 de 100", home.Pager.Range);
                home.Pager.Go(5); Equal("1 … 4 [5] 6 … 9", slots()); Equal(false, home.Pager.Slots[1].Open.CanExecute(null));
                shell.OpenWork(home.Items[0].Work); shell.OpenHome(); home = (HomeViewModel)shell.Page;
                Equal(5, home.Pager.Page); Equal("Obra 052", home.Items[0].Work.Title);
                home.Pager.SizeOption = "24 por página"; Equal(3, home.Pager.Page); Equal(true, home.Items.Any(i => i.Work.Title == "Obra 052")); Equal("24", store.GetSetting("worksPerPage"));
                home.Search = "obra 00"; Equal(1, home.Pager.Page); Equal(9, home.Items.Count); Equal(false, home.Pager.Visible); Equal(true, home.PortfolioSummary.StartsWith("9 obras"));
                home.Search = ""; home.Type = Work.Types[1]; Equal(50, int.Parse(home.Count.Split(' ')[0])); Equal(3, home.Pager.Pages);
                home.Search = "no existe"; Equal(true, home.Empty); Equal(false, home.NoWorks); Equal("", home.Pager.Range);
                var next = new ShellViewModel(store); Equal(24, ((HomeViewModel)next.Page).Items.Count); Equal(1, ((HomeViewModel)next.Page).Pager.Page);
                shell.Dispose(); next.Dispose();
            });
        }
    }
}
