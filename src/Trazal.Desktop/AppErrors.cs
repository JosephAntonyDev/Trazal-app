using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Trazal.Desktop
{
    /// <summary>
    /// Última defensa ante un error no previsto: evita que la aplicación se cierre de pronto,
    /// lo explica en pantalla y guarda el detalle solo en este equipo.
    /// </summary>
    public static class AppErrors
    {
        public const string FileName = "errores.log";
        private const long MaxLogBytes = 512 * 1024;
        private const int MaxRecent = 8;
        private static readonly TimeSpan Window = TimeSpan.FromSeconds(10);
        private static readonly object Gate = new object();
        private static readonly Queue<DateTime> Recent = new Queue<DateTime>();
        private static string logPath;
        private static bool closing;

        public static void Attach(Application app, string folder)
        {
            logPath = Path.Combine(folder, FileName);
            app.DispatcherUnhandledException += OnDispatcherException;
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception, "cierre");
            TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception, "tarea"); e.SetObserved(); };
        }

        private static void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log(e.Exception, "interfaz");
            e.Handled = true;
            if (closing) return;
            if (!CanContinue(e.Exception, DateTime.UtcNow))
            {
                closing = true;
                MessageBox.Show("Trazal encontró un error que se repite y necesita cerrarse. Lo que ya habías guardado sigue en este equipo.\n\nDetalle técnico: " + logPath,
                    "Trazal", MessageBoxButton.OK, MessageBoxImage.Error);
                Application.Current?.Shutdown(1);
                return;
            }
            var shell = Application.Current?.MainWindow?.DataContext as ShellViewModel;
            if (shell != null) shell.ReportUnexpected(e.Exception);
            else MessageBox.Show("No se completó la operación: " + e.Exception.Message, "Trazal", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>Falso si no hay memoria o si los errores se repiten sin parar: seguir dejaría la ventana congelada.</summary>
        public static bool CanContinue(Exception error, DateTime now)
        {
            if (error is OutOfMemoryException) return false;
            lock (Gate)
            {
                while (Recent.Count > 0 && now - Recent.Peek() > Window) Recent.Dequeue();
                Recent.Enqueue(now);
                return Recent.Count <= MaxRecent;
            }
        }

        public static void Log(Exception error, string origin)
        {
            if (error == null || logPath == null) return;
            try
            {
                lock (Gate)
                {
                    var file = new FileInfo(logPath);
                    if (file.Exists && file.Length > MaxLogBytes) file.Delete();
                    File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + origin + "] " + error + Environment.NewLine + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (Exception) { /* Registrar un error nunca debe provocar otro. */ }
        }
    }

    public sealed partial class ShellViewModel
    {
        internal void ReportUnexpected(Exception error)
        {
            var message = "No se completó la operación: " + error.Message + " Lo que ya habías guardado sigue en este equipo.";
            Status = message;
            Dialog?.SetServerError(message);
        }
    }
}
