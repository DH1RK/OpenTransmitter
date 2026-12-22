using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DH1RK
{
    /// <summary>Debuglog wie in OpenReceiver: eine Datei je Start in "logs" neben der exe, Stufe ueber "--debuglevel 0..5",
    /// die neuesten <see cref="KeepFiles"/> Dateien bleiben. Start und Sendestart/-ende stehen unabhaengig von der Stufe darin.</summary>
    static class AppLog
    {
        private const int KeepFiles = 10;
        private const string AlwaysProperty = "Always";

        [ThreadStatic]
        private static bool _inHandler;

        public static void Start(LoggingLevelSwitch level)
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");

            // Gefiltert statt MinimumLevel.ControlledBy: die "Always"-Eintraege sollen jede Stufe passieren.
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .Filter.ByIncludingOnly(e => e.Level >= level.MinimumLevel || e.Properties.ContainsKey(AlwaysProperty))
                .WriteTo.Console()
                .WriteTo.File(Path.Combine(folder, "datv_log_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".txt"))
                .CreateLogger();

            DeleteOldFiles(folder);
            InstallExceptionHandlers();
        }

        /// <summary>Eintrag, der unabhaengig von --debuglevel im Log landet.</summary>
        public static void Always(string messageTemplate, params object[] values)
        {
            Log.ForContext(AlwaysProperty, true).Information(messageTemplate, values);
        }

        /// <summary>Kommandozeile fuers Log ohne Kennwoerter und Schluessel (eigene Vorlagen koennen welche enthalten).</summary>
        public static string Masked(string commandLine)
        {
            if (string.IsNullOrEmpty(commandLine)) return commandLine;
            string s = Regex.Replace(commandLine, @"(?i)(passphrase|password|passwd|pwd|token|streamkey|key|secret)=[^&\s""']+", "$1=***");
            s = Regex.Replace(s, @"(?i)(\w+://)[^/@\s""']+@(?=[^\s""']*\w)", "$1***@");      // user:password@host
            return Regex.Replace(s, @"(?i)(rtmps?://[^/\s""']+/[^/\s""']+/)[^\s""']+", "$1***");   // RTMP-Streamschluessel
        }

        private static void DeleteOldFiles(string folder)
        {
            try
            {
                foreach (var file in new DirectoryInfo(folder).GetFiles("datv_log_*.txt").OrderByDescending(f => f.LastWriteTimeUtc).Skip(KeepFiles))
                {
                    try { file.Delete(); }
                    catch (Exception ex) { Log.Debug(ex, "Alte Logdatei {Name} nicht geloescht", file.Name); }
                }
            }
            catch (Exception ex) { Log.Warning(ex, "Alte Logdateien nicht aufgeraeumt"); }
        }

        private static void InstallExceptionHandlers()
        {
            // Timeouts, die sonst verschluckt wuerden
            AppDomain.CurrentDomain.FirstChanceException += (s, e) =>
            {
                if (_inHandler) return;
                _inHandler = true;
                try
                {
                    if (e.Exception is TimeoutException)
                        Log.Warning("First-chance TimeoutException (Thread {Thread}): {Message}{NewLine}{Stack}",
                            Environment.CurrentManagedThreadId, e.Exception.Message, Environment.NewLine, Environment.StackTrace);
                    else if (e.Exception is TaskCanceledException)
                        Log.Debug("First-chance TaskCanceledException (Thread {Thread}){NewLine}{Stack}",
                            Environment.CurrentManagedThreadId, Environment.NewLine, Environment.StackTrace);
                }
                finally { _inHandler = false; }
            };

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception (terminating: {Terminating})", e.IsTerminating);
                if (e.IsTerminating) Log.CloseAndFlush();
            };

            TaskScheduler.UnobservedTaskException += (s, e) => Log.Error(e.Exception, "Unobserved task exception");

            // Fehler im Oberflaechen-Thread: protokollieren, dann derselbe Dialog wie ohne Handler
            Application.ThreadException += OnThreadException;
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            Log.Error(e.Exception, "Exception on the UI thread");
            using (var dialog = new ThreadExceptionDialog(e.Exception))
            {
                if (dialog.ShowDialog() == DialogResult.Abort) Application.Exit();
            }
        }
    }
}
