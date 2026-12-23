using NAudio.CoreAudioApi;
using Serilog;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace DH1RK
{
    /// <summary>Encoder (ffmpeg, tsp) und vMix starten und stoppen.</summary>
    public partial class PlutoForm
    {
        /// <summary>
        /// Baut die ffmpeg-Kommandozeile aus dem aktuellen Profil (Tab "Profile") und startet/stoppt
        /// den ffmpeg-Prozess. Codec-Auswahl (Btn_Status_H264/HEVC/VVC/AV1) kommt aus der Gruppe "Encoder",
        /// Sende-Ziel (Btn_Status_LOCAL) aus der Gruppe "Player" (beide Tab "Profile").
        /// </summary>
        internal bool Call_FFMPEG(bool active)
        {
            bool bFailure_detected = false;

            if (active == true)
            {
                Process proc = null;

                try
                {
                    proc = new Process();

                    string encoder = CurrentEncoderName();
                    if (encoder == null) return true;   // no selection taken -> stop execution!

                    // Kommandozeile aus der Vorlage des Encoders (Tab "Command"), Werte aus der Maske
                    string key = CurrentTemplateKey();
                    var template = CommandTemplate.Load(key);
                    string engine = EnginePath(template);
                    if (engine == null || !System.IO.File.Exists(engine))
                    {
                        MessageBox.Show(template == null ? "The command template for " + key + " is missing or broken (see log)."
                            : "Engine \"" + template.Engine + "\" not found: " + engine + "\n(Tab \"Command\")");
                        return true;
                    }

                    if (!Btn_Status_LOCAL && (CurrentDevice()?.RxOnly == true || TezukaMqtt.IsRxOnlyHost(HostOf(Pluto_IP))))
                    {
                        MessageBox.Show("The target is \"RX only\" (tab Control): the encoder is not started.\nPick another device, or use LOC.");
                        return true;
                    }

                    if (Btn_Status_LOCAL && !UsesTarget(template))
                    {
                        MessageBox.Show("LOC is active, but the template has a fixed target without {OUT_Host}/{OUT_Port}.\n(Tab \"Command\")");
                        return true;
                    }

                    // mit EIT: Encoder -> Relais (setzt den Text ein) -> Ziel
                    string finalDest = EitRoute(Btn_Status_LOCAL == true ? Local_IP : Pluto_IP);
                    // ffmpegs mpegts-Muxer schreibt AV1 ohne Registration-Descriptor in die PMT (stream_type 0x06, leer) -
                    // Empfaenger sehen "bin_data". Deshalb bei AV1: Encoder -> lokales UDP -> tsp (TSDuck) fuegt den "AV01"-
                    // Descriptor an PID 0x100 (-streamid 0:256) ein -> eigentliches Ziel. Pacing (Teile "&bitrate=..." der
                    // AV1-Vorlage): ffmpegs UDP-Pacer schafft unter Windows nur ~127 Datagramme je Sekunde, deshalb grosse
                    // Datagramme (pkt_size=3948, nur auf dem Loopback-Hop) und bitrate= knapp ueber der Muxrate (Test 09.12.).
                    var values = CommandValues(key, encoder == "AV1" ? Av1TspLocalDest : finalDest);
                    MuxRate = double.Parse(values["CAL_MuxRate"], CultureInfo.InvariantCulture);
                    ForcedSymbolRate = double.Parse(values["CAL_VideoRate"], CultureInfo.InvariantCulture);
                    Console.WriteLine("-> {0} / {1}", MuxRate, ForcedSymbolRate);
                    /* send calculated values to GUI */
                    UpdateRates();

                    proc.StartInfo.FileName = engine;
                    proc.StartInfo.WorkingDirectory = System.IO.Path.GetDirectoryName(engine);
                    proc.StartInfo.Arguments = template.Render(values, out string templateError);
                    if (templateError != null)
                    {
                        MessageBox.Show(templateError + "\n(Tab \"Command\")");
                        return true;
                    }
                    if (encoder == "AV1")
                    {
                        if (TspExe == null)
                        {
                            MessageBox.Show("AV1 needs tsp.exe (TSDuck). It was not found.\n(Tab \"Control\", \"AV1 tsp\")");
                            return true;
                        }
                        StartTspForAv1(finalDest);
                    }
                    proc.StartInfo.UseShellExecute = true;

                    _engineProcess = System.IO.Path.GetFileNameWithoutExtension(engine);
                    var run = new EngineRun(MuxRate);
                    _engineOutput.Show(run);
                    StartLogged(proc, run);   // ohne eigenes Fenster, die Ausgabe zeigt der Streifen unten
                    FfmpegActive = true;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Encoder nicht gestartet");
                }
            }
            else
            {
                if (Btn_Status_H264 == true || Btn_Status_HEVC == true || Btn_Status_VVC == true || Btn_Status_AV1 == true)
                {
                    Reset_SR_ButtonAction("ffmpeg");
                    Reset_SR_ButtonAction("tsp");      // AV1: TSDuck-Prozess mit beenden (existiert sonst nicht, dann passiert nichts)
                    if (_engineProcess != null) Reset_SR_ButtonAction(_engineProcess);   // eigene Engine (Tab "Command")
                }
                else
                {
                    //no selection taken -> stop execution!
                    bFailure_detected = true;
                }
                FfmpegActive = false;
            }
            return (bFailure_detected);
        }

        /// <summary>TSDuck (tsp.exe), nur fuer AV1: eingestellter Pfad (Tab Control), sonst gesucht; null = nicht vorhanden.</summary>
        private string TspExe => !string.IsNullOrWhiteSpace(_localSettings.TspPath)
            ? (System.IO.File.Exists(_localSettings.TspPath) ? _localSettings.TspPath : null)
            : ProgramFinder.Find("tsp.exe", @"%ProgramW6432%\TSDuck\bin");
        private string Av1TspLocalDest => "127.0.0.1:" + _localSettings.TspPort;   // Zwischenstation ffmpeg -> tsp

        /// <summary>Startet tsp, das den ffmpeg-AV1-Stream vom lokalen UDP-Port liest, den Registration-Descriptor
        /// "AV01" (0x41563031) fuer PID 0x100 in die PMT einfuegt und an <paramref name="finalDest"/> sendet.
        /// Muss vor ffmpeg laufen, damit kein Anfang verloren geht.</summary>
        private void StartTspForAv1(string finalDest)
        {
            Reset_SR_ButtonAction("tsp");   // Rest eines frueheren Laufs beenden
            var tsp = new Process();
            tsp.StartInfo.FileName = TspExe;
            tsp.StartInfo.WorkingDirectory = System.IO.Path.GetDirectoryName(tsp.StartInfo.FileName);
            // tsp nimmt bei "-I ip" nur Multicast-Adressen mit Adressteil an; Unicast = nur der Port (hoert auf allen lokalen Adressen)
            tsp.StartInfo.Arguments = "--realtime -I ip " + Av1TspLocalDest.Substring(Av1TspLocalDest.IndexOf(':') + 1)
                + " -P pmt --add-pid-registration 0x100/0x41563031 -O ip " + finalDest;
            tsp.StartInfo.UseShellExecute = true;
            tsp.StartInfo.WindowStyle = ProcessWindowStyle.Minimized;
            StartLogged(tsp, null);
            Thread.Sleep(500);
        }

        /// <summary>Prozesse, die OT selbst beendet (im Log von einem Abbruch unterscheiden).</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _stoppedByOt = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();

        private readonly EngineOutputPanel _engineOutput = new EngineOutputPanel();

        /// <summary>Startet Encoder bzw. tsp; Kommandozeile und Ende mit Exit-Code stehen immer im Log. Mit
        /// <paramref name="run"/> laeuft das Programm ohne Fenster und seine Ausgabe wird mitgelesen; endet es nicht
        /// durch OT, kommen auch die letzten Zeilen ins Log.</summary>
        private static void StartLogged(Process proc, EngineRun run)
        {
            string name = System.IO.Path.GetFileName(proc.StartInfo.FileName);
            AppLog.Always("Start: {Program} {Arguments}", proc.StartInfo.FileName, AppLog.Masked(proc.StartInfo.Arguments));
            if (run != null)
            {
                var info = proc.StartInfo;
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.RedirectStandardError = info.RedirectStandardOutput = true;
                info.StandardErrorEncoding = info.StandardOutputEncoding = Encoding.UTF8;
                // ffmpeg kennzeichnet damit Warnungen und Fehler auch ohne Konsole
                info.EnvironmentVariables["AV_LOG_FORCE_COLOR"] = "1";
                info.EnvironmentVariables["AV_LOG_FORCE_256COLOR"] = "1";
                proc.ErrorDataReceived += (s, e) => run.Add(e.Data);
                proc.OutputDataReceived += (s, e) => run.Add(e.Data);
            }
            var started = Stopwatch.StartNew();
            var startDone = new ManualResetEventSlim();
            int id = 0;
            proc.EnableRaisingEvents = true;
            proc.Exited += (s, e) =>
            {
                startDone.Wait(1000);   // endet das Programm sofort, ist die Id sonst noch nicht gelesen
                bool byOt = _stoppedByOt.TryRemove(id, out _);
                int code = 0;
                try
                {
                    if (run != null) proc.WaitForExit();   // erst dann ist die Ausgabe vollstaendig gelesen
                    code = proc.ExitCode;
                }
                catch (InvalidOperationException) { }
                AppLog.Always("Ende: {Program} nach {Seconds:0.0} s, Exit-Code {Code} ({By})",
                    name, started.Elapsed.TotalSeconds, code, byOt ? "von OT beendet" : "selbst beendet oder von aussen");
                if (run == null) return;
                if (!byOt)
                    AppLog.Always("Letzte Ausgabe von {Program}:{NewLine}{Lines}", name, Environment.NewLine, string.Join(Environment.NewLine, run.Tail(20)));
                run.End(byOt ? name + " stopped" : name + " ended (exit code " + code + ")", !byOt && code != 0);
            };
            proc.Start();
            try { id = proc.Id; } catch (InvalidOperationException) { }
            startDone.Set();
            if (run != null)
            {
                proc.BeginErrorReadLine();
                proc.BeginOutputReadLine();
            }
        }

        /// <summary>Beendet den Prozess. Ist er schon beim Beenden (z.B. ein zweiter Aufruf fuer dieselbe Engine), meldet
        /// Windows "Zugriff verweigert" - das zaehlt nur, wenn er danach noch laeuft.</summary>
        private static void KillProcess(Process proc)
        {
            try
            {
                if (!proc.HasExited) _stoppedByOt[proc.Id] = true;
                proc.Kill();
            }
            catch (InvalidOperationException) { }   // schon beendet
            catch (System.ComponentModel.Win32Exception) when (proc.WaitForExit(3000)) { }
        }

        private void Reset_SR_ButtonAction(string program_name)
        {
            try
            {
                foreach (Process proc in Process.GetProcessesByName(program_name))
                    KillProcess(proc);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        /// <summary>Startet/stoppt (per Prozessname) ein externes Programm - fuer die Launcher-Buttons im Tab "Programs".</summary>
        internal void Programm_Call(string targetdir, string program_exe, string arg, bool state)
        {
            if (state == true)
            {
                Process proc = null;
                try
                {
                    proc = new Process();
                    proc.StartInfo.WorkingDirectory = targetdir;
                    proc.StartInfo.FileName = program_exe;
                    if (arg.Length > 0) proc.StartInfo.Arguments = arg;
                    proc.StartInfo.UseShellExecute = true;
                    proc.Start();
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Programm {Program} nicht gestartet", program_exe);
                }
            }
            else
            {
                try
                {
                    foreach (Process proc in Process.GetProcessesByName(program_exe.Substring(0, program_exe.Length - 4)))
                        KillProcess(proc);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message);
                }
            }
        }

        /// <summary>
        /// Pollt die vMix HTTP Web-API (Port 8088), bis sie antwortet, statt eine feste Wartezeit zu raten.
        /// Wichtig: Port 8088 wird erst erreichbar, NACHDEM das DATV.vmix Preset geladen ist (das Preset
        /// aktiviert den Web Controller selbst) - bei leerem/anderem Projekt kann das laenger dauern oder ausbleiben.
        /// </summary>
        internal async Task<bool> WaitForVMixApiReady(TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                    {
                        var response = await vMixHttpClient.GetAsync("http://127.0.0.1:" + _localSettings.VMixPort + "/api", cts.Token);
                        return true; // jede Antwort (auch 4xx/5xx) zeigt: Web Controller ist oben
                    }
                }
                catch
                {
                    // vMix Web Controller noch nicht bereit, weiter pollen
                }

                await Task.Delay(1000);
            }
            return false;
        }

        internal async Task SendVMixFunction(string function)
        {
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                {
                    var url = $"http://127.0.0.1:{_localSettings.VMixPort}/api/?Function={function}";
                    var response = await vMixHttpClient.GetAsync(url, cts.Token);
                    Log.Information("vMix {Function}: HTTP {Status}", function, (int)response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                Log.Warning("vMix {Function} fehlgeschlagen: {Message}", function, ex.Message);
            }
        }
    }
}
