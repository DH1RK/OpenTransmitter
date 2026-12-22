using System;
using System.Windows.Forms;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DH1RK
{
    static class Program
    {
        /// <summary>Wie open_tuner (D:\repos\open_tuner\Program.cs): per "--debuglevel 0..5" steuerbare
        /// Serilog-Minimum-Stufe (0=Verbose, 1=Debug, 2=Information, 3=Warning[Default], 4=Error,
        /// 5=Fatal) - Log landet in logs\datv_log_*.txt neben der exe (<see cref="AppLog"/>), damit sich z.B. Pluto-Sende-Probleme
        /// (siehe PlutoApi.SendModulatorAsync) im Nachhinein nachvollziehen lassen.</summary>
        public static LoggingLevelSwitch LevelSwitch;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            int debugLevel = 3; // Warning
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--debuglevel" && i + 1 < args.Length &&
                    int.TryParse(args[i + 1], out int parsed) && parsed >= 0 && parsed <= 5)
                {
                    debugLevel = parsed;
                    i++;
                }
            }

            LevelSwitch = new LoggingLevelSwitch();
            switch (debugLevel)
            {
                case 0: LevelSwitch.MinimumLevel = LogEventLevel.Verbose; break;
                case 1: LevelSwitch.MinimumLevel = LogEventLevel.Debug; break;
                case 2: LevelSwitch.MinimumLevel = LogEventLevel.Information; break;
                case 3: LevelSwitch.MinimumLevel = LogEventLevel.Warning; break;
                case 4: LevelSwitch.MinimumLevel = LogEventLevel.Error; break;
                case 5: LevelSwitch.MinimumLevel = LogEventLevel.Fatal; break;
                default: LevelSwitch.MinimumLevel = LogEventLevel.Warning; break;
            }

            AppLog.Start(LevelSwitch);
            AppLog.Always("Starting OpenTransmitter {Version} (--debuglevel {DebugLevel}), {Os}, {Folder}",
                Application.ProductVersion, debugLevel, System.Runtime.InteropServices.RuntimeInformation.OSDescription, AppDomain.CurrentDomain.BaseDirectory);

            try
            {
                if (!Disclaimer.AcceptedAtStart(out bool firstTime)) return;
                var form = new PlutoForm();
                if (firstTime) form.OpenControlTab();   // als erstes die Einstellungen der Station
                Application.Run(form);
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Program.Main: Uncaught Exception");
            }
            finally
            {
                Log.CloseAndFlush();
            }
        }
    }
}
