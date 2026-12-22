using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using Trazal.Data;

namespace Trazal.Desktop
{
    public partial class App : Application
    {
        private Mutex instance;
        private Modules.Identity.Composition.AccountComposition accounts;
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var folder = Environment.GetEnvironmentVariable("TRAZAL_DATA_DIR");
            if (string.IsNullOrEmpty(folder)) folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Trazal", "Preview");
            AppErrors.Attach(this, folder);
            PrepareRuntime(folder);
            ScrollChaining.Register();
            CalendarLimits.Register();
            Thread.CurrentThread.CurrentCulture = Mx.Culture;
            Thread.CurrentThread.CurrentUICulture = Mx.Culture;
            // También los hilos de respaldo, reportes y sincronización.
            CultureInfo.DefaultThreadCurrentCulture = Mx.Culture;
            CultureInfo.DefaultThreadCurrentUICulture = Mx.Culture;
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("es-MX")));
            try
            {
                bool first;
                instance = new Mutex(true, "Local\\Trazal.Desktop.Preview", out first);
                if (!first) { MessageBox.Show("Trazal ya está abierto. Revisa tu barra de tareas.", "Trazal"); Shutdown(); return; }
                DisplayMode.Load(folder);
                var window = new MainWindow();
                accounts = new Modules.Identity.Composition.AccountComposition(window, folder);
                accounts.Open();
                MainWindow = window;
                MainWindow.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show("No se pudo abrir Trazal. Tus archivos no se han reemplazado.\n\n" + ex.Message, "Trazal · Inicio", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }
        private static void PrepareRuntime(string folder)
        {
            try
            {
                // Recuerda qué código usa el arranque y lo compila en otro núcleo la próxima vez.
                Directory.CreateDirectory(folder);
                ProfileOptimization.SetProfileRoot(folder);
                ProfileOptimization.StartProfile("arranque.profile");
            }
            catch (Exception ex) { AppErrors.Log(ex, "perfil de arranque"); }
            // Windows 7 ofrece TLS 1.0 si no se le pide otra cosa y los servidores ya no lo aceptan. Los demás eligen la versión más segura.
            if (Environment.OSVersion.Version < new Version(6, 2))
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }
        protected override void OnExit(ExitEventArgs e) { accounts?.Dispose(); instance?.Dispose(); Theme.Detach(); base.OnExit(e); }
    }
}
