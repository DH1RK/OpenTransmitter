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
    /// <summary>Tab "Monitor": Status, Temperaturen, Neustart des SDR.</summary>
    public partial class PlutoForm
    {
        /// <summary>Buffer queue + Input bitrate (Tezuka-Telemetrie).</summary>
        private void UpdateBufferDisplayMode()
        {
            foreach (Control c in _tzControls) c.Visible = true;
            UpdateTezukaBufferDisplay();
        }

        /// <summary>Buffer queue (nur bei PTT an): gruen bis 20, orange bis 60, rot darueber (bei 100 wird sie geleert).
        /// Input bitrate in kbit/s: LED gruen bei +-5 %, orange bei +-10 % gegen die Kapazitaet (ts/bitrate), sonst rot.</summary>
        private void UpdateTezukaBufferDisplay()
        {
            if (traceTzQueue == null) return;

            double q = TezukaMqtt.QueueFrames;
            bool onAir = TezukaMqtt.OnAir == true && !double.IsNaN(q);
            traceTzQueue.SetValue(onAir, q);
            _tzQueueLedColor = !onAir ? ThemeFrame : q < 20 ? ThemeSuccess : q < 60 ? ThemeAccent : ThemeDanger;
            traceTzQueue.Invalidate();

            // PlutoDVB2 meldet keine Input bitrate: hier wird der Strom gemessen, den die App durch ihr Relais zum Sender schickt
            if (_plainDvb2Ui)
            {
                ShowMeasuredInputBitrate();
                return;
            }
            traceTzInput.Suffix = "";

            double input = TezukaMqtt.InputBitrate, cap = TezukaMqtt.TsBitrate;
            // Aendert sich der Wert seit 3 s nicht mehr (die Box wiederholt ihn bei fehlendem Strom nur), -> "-".
            bool haveInput = !double.IsNaN(input) && (DateTime.UtcNow - TezukaMqtt.InputBitrateAt).TotalSeconds <= 3;
            traceTzInput.SetValue(haveInput, input / 1000.0);
            if (!haveInput) _tzInputLedColor = ThemeFrame;
            else if (double.IsNaN(cap) || cap <= 0) _tzInputLedColor = ThemeSuccess;
            else
            {
                double dev = Math.Abs(input - cap) / cap;
                _tzInputLedColor = dev <= 0.05 ? ThemeSuccess : dev <= 0.10 ? ThemeAccent : ThemeDanger;
            }
            traceTzInput.Invalidate();
        }

        /// <summary>Gemessene Bitrate gegen die Kapazitaet des Kanals (ts/bitrate): LED gruen bis 3 % darueber, orange bis 10 %,
        /// dann rot (der Modulator wird ueberfahren). Dahinter der Anteil ohne Nullpakete und die Sekunden mit TS-Fehlern.</summary>
        private void ShowMeasuredInputBitrate()
        {
            double total = 0, data = 0, cap = TezukaMqtt.TsBitrate;
            bool have = _eitInPath && _eitRelay.TryGetRates(out total, out data);
            int errors = TezukaMqtt.CcErrorsLastMinute;
            string suffix = "";
            if (have && cap > 0) suffix += ", data " + (data / cap * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
            if (errors > 0) suffix += ", TS errors " + errors;
            traceTzInput.Suffix = suffix;
            traceTzInput.SetValue(have, total / 1000.0);
            if (!have) _tzInputLedColor = ThemeFrame;
            else
            {
                double ratio = cap > 0 ? total / cap : 1;
                _tzInputLedColor = ratio > 1.10 ? ThemeDanger : ratio > 1.03 || errors > 0 ? ThemeAccent : ThemeSuccess;
            }
            traceTzInput.Invalidate();
        }

        // ------------------------------------------------------------------
        // Tab "Pluto": Live-Telemetrie (FPGA-/ADC-Temp, Spannung, Strom, TX-Status) via
        // plutodvb/status/# (MQTT, siehe status.php und README.MQTT.md des F5OEO/datvplutofrm-
        // Projekts) sowie Reboot-Button (requests.php?cmd=/sbin/reboot, aus maintenance.php).
        // ------------------------------------------------------------------

        private TraceBar traceFpgaTemp, traceAdcTemp;

        // Encoding-PC (lokal) - CPU-Load/GPU-Load/GPU-Temp der Maschine, auf der ffmpeg/NVENC laeuft.
        // CPU-Temp bewusst weggelassen: Windows' WMI-Thermal-Zone ist auf dieser Hardware nicht
        // unterstuetzt ("Nicht unterstuetzt"), eine zuverlaessige Alternative braeuchte eine zusaetzliche
        // Bibliothek (LibreHardwareMonitor o.ae.) fuer ein einzelnes Feld - nicht den Aufwand wert.
        private TraceBar traceCpuLoad, traceGpuLoad, traceGpuTemp;
        private PerformanceCounter _cpuLoadCounter;

        private void BuildPlutoTab()
        {
            int top = 10;
            // Nur die halbe App-Breite (statt volle Breite wie sonst ueblich) - Layout je Zeile
            // Label links, TraceBar (open_tuner-Stil, wie "Encoding-PC") rechts daneben.
            int halfWidth = Math.Max(300, panelPluto.ClientSize.Width / 2 - 15);
            var grpStatus = NewGroupAt(panelPluto, "Pluto Status (live via MQTT)", 10, top, halfWidth);

            traceFpgaTemp = AddTraceRow(grpStatus, "FPGA Temp.", " \u00B0C");   // state/main/fpga_temp
            traceAdcTemp = AddTraceRow(grpStatus, "AD9361 Temp.", " \u00B0C");  // state/main/temp

            FinishGroup(grpStatus);

            // Maintenance rechts neben "Pluto Status" statt darunter - gleiche Zeile/Hoehe-Start, gleiche
            // halbe Breite.
            var grpMaint = NewGroupAt(panelPluto, "Maintenance", grpStatus.Right + 12, top, halfWidth);
            var btnReboot = AddActionButton(grpMaint, "Reboot SDR", 30, Color.Red);
            _btnRebootSdr = btnReboot;
            btnReboot.Click += async (s, e) => await RebootPlutoAsync();

            // Status der Box: LED + Text links neben dem Button (gruen "online", orange waehrend des Neustarts, rot "offline")
            ledSdr = new Panel { Left = 15, Top = 30 + (ConnectButtonHeight - 12) / 2, Width = 12, Height = 12, BackColor = grpMaint.BackColor };
            ledSdr.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(_sdrLedColor))
                    e.Graphics.FillEllipse(brush, 0, 0, ledSdr.Width - 1, ledSdr.Height - 1);
                using (var pen = new Pen(ThemeFrame))
                    e.Graphics.DrawEllipse(pen, 0, 0, ledSdr.Width - 1, ledSdr.Height - 1);
            };
            grpMaint.Controls.Add(ledSdr);
            lblSdrStatus = new Label { Left = ledSdr.Right + 8, Top = 30, Width = btnReboot.Left - ledSdr.Right - 16, Height = ConnectButtonHeight, ForeColor = ThemeText, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, Text = "-" };
            grpMaint.Controls.Add(lblSdrStatus);
            UpdateSdrStatus();
            FinishGroup(grpMaint);
            top = Math.Max(grpStatus.Bottom, grpMaint.Bottom) + 12;

            // Encoding-PC (lokal): CPU-/GPU-Last + GPU-Temp der Maschine, die ffmpeg/NVENC faehrt -
            // gleicher Stil wie "Pluto Status" (halbe Breite, Label links + hohe/schmale TraceBar rechts).
            var grpLocalHw = NewGroupAt(panelPluto, "Encoding PC (local)", 10, top, halfWidth);
            traceCpuLoad = AddTraceRow(grpLocalHw, "CPU Load", " %");
            traceGpuLoad = AddTraceRow(grpLocalHw, "GPU Load", " %");
            traceGpuTemp = AddTraceRow(grpLocalHw, "GPU Temp", " \u00B0C");
            FinishGroup(grpLocalHw);

            _cpuLoadCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            _cpuLoadCounter.NextValue(); // erster Call liefert per Definition 0 - schon hier verbraucht
        }

        /// <summary>Pollt CPU-Load (PerformanceCounter) und GPU-Load/-Temp (nvidia-smi, da ffmpeg per
        /// hevc_nvenc auf einer NVIDIA-GPU encodiert) fuer die drei TraceBars im Tab "Pluto".</summary>
        private async void TimerLocalHw_Tick(object sender, EventArgs e)
        {
            _ = PollPlainDvb2FpgaTempAsync();

            try
            {
                float cpuPct = _cpuLoadCounter.NextValue();
                traceCpuLoad.SetValue(true, cpuPct);
            }
            catch (Exception ex)
            {
                Console.WriteLine("CPU-Load-Poll fehlgeschlagen: {0}", ex.Message);
                traceCpuLoad.SetValue(false, 0);
            }

            try
            {
                var gpu = await Task.Run(() => QueryNvidiaSmi());
                if (gpu.HasValue)
                {
                    traceGpuLoad.SetValue(true, gpu.Value.load);
                    traceGpuTemp.SetValue(true, gpu.Value.temp);
                }
                else
                {
                    traceGpuLoad.SetValue(false, 0);
                    traceGpuTemp.SetValue(false, 0);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("GPU-Poll fehlgeschlagen: {0}", ex.Message);
                traceGpuLoad.SetValue(false, 0);
                traceGpuTemp.SetValue(false, 0);
            }
        }

        // PlutoDVB2 meldet keine FPGA-Temperatur. Sein Webserver auf Port 7681 zeigt aber das Dateisystem, darunter den
        // XADC-Sensor des FPGA (nur lesen). Grad C = (raw + offset) * scale / 1000.
        private bool _xadcBusy;

        private async Task PollPlainDvb2FpgaTempAsync()
        {
            if (_xadcBusy || !TezukaMqtt.IsPlainDvb2) return;
            _xadcBusy = true;
            try
            {
                string host = TezukaMqtt.Host;
                double? temp = await Task.Run(() => ReadXadcTemp(host));
                if (temp.HasValue) traceFpgaTemp.SetValue(true, temp.Value);
            }
            catch (Exception ex) { Log.Debug(ex, "FPGA-Temperatur (PlutoDVB2) nicht lesbar"); }
            finally { _xadcBusy = false; }
        }

        private static double? ReadXadcTemp(string host)
        {
            // xadc ist beim Pluto iio:device1; der Name wird geprueft, damit kein fremder Sensor als FPGA erscheint.
            const string dir = "/sys/bus/iio/devices/iio:device1/";
            if (HttpGetSysfs(host, dir + "name") != "xadc") return null;
            double Number(string file) => double.Parse(HttpGetSysfs(host, dir + file), CultureInfo.InvariantCulture);
            return (Number("in_temp0_raw") + Number("in_temp0_offset")) * Number("in_temp0_scale") / 1000;
        }

        /// <summary>Eine (sysfs-)Datei vom Webserver der Box lesen. Von Hand, weil er als Laenge die 4096 Bytes aus sysfs meldet,
        /// nur den Inhalt schickt und schliesst - die HTTP-Klassen von .NET brechen dabei ab.</summary>
        private static string HttpGetSysfs(string host, string path)
        {
            using (var client = new System.Net.Sockets.TcpClient())
            {
                if (!client.ConnectAsync(host, 7681).Wait(2000)) throw new TimeoutException("port 7681");
                client.ReceiveTimeout = client.SendTimeout = 2000;
                var stream = client.GetStream();
                var request = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.0\r\nHost: " + host + "\r\n\r\n");
                stream.Write(request, 0, request.Length);
                string response = new StreamReader(stream, Encoding.UTF8).ReadToEnd();
                int body = response.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (body < 0 || !response.StartsWith("HTTP/1.", StringComparison.Ordinal) || response.IndexOf(" 200 ", StringComparison.Ordinal) != 8)
                    throw new IOException("HTTP " + path + " failed");
                return response.Substring(body + 4).Trim();
            }
        }

        private static (double load, double temp)? QueryNvidiaSmi()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "nvidia-smi",
                    Arguments = "--query-gpu=utilization.gpu,temperature.gpu --format=csv,noheader,nounits",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                };
                using (var proc = Process.Start(psi))
                {
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(2000);

                    var parts = output.Split(',');
                    if (parts.Length < 2) return null;
                    if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double load)) return null;
                    if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp)) return null;
                    return (load, temp);
                }
            }
            catch
            {
                return null; // z.B. keine NVIDIA-GPU/kein nvidia-smi im PATH
            }
        }

        /// <summary>Zeile im Pluto-Status-Stil: Label links, TraceBar (wie "Encoding PC (local)") rechts
        /// daneben - doppelt so hoch (88 statt 44px). Ohne <paramref name="explicitWidth"/> fuellt die
        /// TraceBar den verbleibenden Platz der Gruppe komplett aus (Pluto-Tab: Gruppe ist schon halb so
        /// breit); mit <paramref name="explicitWidth"/> wird stattdessen exakt diese Breite verwendet -
        /// fuer volle-Breite-Gruppen, wo die TraceBar trotzdem nur so lang wie
        /// z.B. FPGA-Temp sein soll, nicht die ganze Gruppenbreite fuellen.</summary>
        private TraceBar AddTraceRow(GroupBox g, string label, string unit, int? explicitWidth = null)
        {
            int top = NextRowTop(g);
            const int traceHeight = 88;

            var lbl = new Label { Text = label, Left = 10, Top = top, Width = 100, Height = traceHeight, ForeColor = ThemeText, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            g.Controls.Add(lbl);

            if (explicitWidth.HasValue)
            {
                var fixedTrace = new TraceBar("", unit) { Left = lbl.Right + 8, Top = top, Width = Math.Max(80, explicitWidth.Value), Height = traceHeight };
                g.Controls.Add(fixedTrace);
                return fixedTrace;
            }

            int traceWidth = Math.Max(80, g.ClientSize.Width - lbl.Right - 20);
            var trace = new TraceBar("", unit) { Left = lbl.Right + 8, Top = top, Width = traceWidth, Height = traceHeight, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            g.Controls.Add(trace);

            return trace;
        }

        // Reboot der Box: wie die Reboot-Seite des Tezuka-Dashboards cmd/system/reboot = "reboot", danach 40 s Countdown, dann
        // warten, bis die Box wieder MQTT-Meldungen schickt -> gruene LED "online".
        private const int RebootCountdownSeconds = 40;
        private Panel ledSdr;
        private Label lblSdrStatus;
        private Color _sdrLedColor = Color.Gray;
        private DateTime _rebootStartUtc = DateTime.MinValue;   // MinValue = kein Neustart laeuft
        private DateTime _pttGuardUntil = DateTime.MinValue;    // bis dahin schaltet die App ein von der Box gemeldetes "on air" wieder aus
        private DateTime _pttGuardLastSend = DateTime.MinValue;

        /// <summary>Nach einem Reboot meldet die Box tx/mute = 0 (sendet). Solange der Schutz aktiv ist, wird PTT jede Sekunde
        /// ausgeschaltet, bis die Box tx/mute = 1 meldet - der Neustart muss PTT immer inaktiv hinterlassen.</summary>
        private async Task GuardPttOffAsync()
        {
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                    await TezukaMqtt.SetOnAirAsync(false, cts.Token);
                Log.Information("PTT nach dem Neustart ausgeschaltet (Box meldete on air)");
            }
            catch (Exception ex) { Log.Warning(ex, "PTT-Off nach dem Neustart fehlgeschlagen"); }
        }

        private Button _btnRebootSdr;
        private string _rebootStep;   // Text im Status waehrend der Vorbereitung (vor dem eigentlichen Reboot-Befehl), sonst null

        private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs)
        {
            var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < until)
            {
                if (condition()) return true;
                await Task.Delay(150);
            }
            return condition();
        }

        /// <summary>Reboot in fester Reihenfolge, jeder Schritt wird abgewartet und geprueft:
        /// 1. Profil "Stop" (ffmpeg beenden, bis kein ffmpeg-Prozess mehr laeuft),
        /// 2. PTT aus, bis die Box tx/mute = 1 meldet,
        /// 3. erst dann cmd/system/reboot.</summary>
        private async Task RebootPlutoAsync()
        {
            if (_rebootStep != null) return;   // laeuft schon
            CancelPttWait("Reboot");
            if (_btnRebootSdr != null) _btnRebootSdr.Enabled = false;
            try
            {
                // 1) ffmpeg stoppen: wie "Stop" im Tab "Profile" (Klick auf den aktiven Profil-Button, setzt auch dessen Anzeige zurueck)
                bool ffmpegRunning = Process.GetProcessesByName("ffmpeg").Length > 0;
                if (_activeProfileButton != null || FfmpegActive || ffmpegRunning)
                {
                    _rebootStep = "stop ffmpeg"; UpdateSdrStatus();
                    if (_activeProfileButton != null)
                    {
                        BtnStopProfile_Click(this, EventArgs.Empty);
                        Log.Information("Reboot: Profil gestoppt (Stop)");
                    }
                    if (!await WaitUntilAsync(() => Process.GetProcessesByName("ffmpeg").Length == 0, 4000))
                    {
                        Reset_SR_ButtonAction("ffmpeg");   // haengt noch: hart beenden
                        Log.Warning("Reboot: ffmpeg lief nach Stop noch - hart beendet");
                        await WaitUntilAsync(() => Process.GetProcessesByName("ffmpeg").Length == 0, 3000);
                    }
                    FfmpegActive = false;
                    Log.Information("Reboot: ffmpeg beendet = {Done}", Process.GetProcessesByName("ffmpeg").Length == 0);
                }

                // 2) PTT aus (wie ein Klick auf PTT: Befehl, Anzeige, Rahmen) und auf die Rueckmeldung der Box warten
                if (_pttOn || TezukaMqtt.OnAir == true || TezukaMqtt.DeviceMute == "0")
                {
                    _rebootStep = "PTT off"; UpdateSdrStatus();
                    DateTime lastSend = DateTime.MinValue;
                    bool off = await WaitUntilAsync(() =>
                    {
                        if ((DateTime.UtcNow - lastSend).TotalSeconds >= 1.5)
                        {
                            lastSend = DateTime.UtcNow;
                            _ = GuardPttOffAsync();
                        }
                        return TezukaMqtt.DeviceMute == "1";
                    }, 8000);
                    _pttOn = false;
                    SetToggleImage(btnPTT, false);
                    UpdateTxFrame();
                    Log.Information("Reboot: PTT aus, Rueckmeldung der Box = {Confirmed}", off);
                }

                // 3) Reboot
                _rebootStep = "reboot"; UpdateSdrStatus();
                // PlutoDVB2 nimmt den Neustart unter cmd/pluto/<call>/system/reboot an (mqtt_reboot.sh)
                bool sent;
                if (TezukaMqtt.IsPlainDvb2) { await TezukaMqtt.SetAsync("system/reboot", "reboot"); sent = true; }
                else sent = await TezukaMqtt.SetGlobalAsync("system/reboot", "reboot");
                if (sent)
                {
                    _rebootStartUtc = DateTime.UtcNow;
                    // Die Box startet mit tx/mute = 0 (also "on air"). Waehrend des Neustarts und danach PTT immer wieder ausschalten.
                    _pttGuardUntil = _rebootStartUtc.AddSeconds(RebootCountdownSeconds + 60);
                }
                else
                    MessageBox.Show(this, "Reboot failed (see log).", "SDR", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Reboot-Vorbereitung fehlgeschlagen");
                MessageBox.Show(this, "Reboot failed:\n" + ex.Message, "SDR", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _rebootStep = null;
                if (_btnRebootSdr != null) _btnRebootSdr.Enabled = true;
                UpdateSdrStatus();
            }
        }
        /// <summary>LED + Text zur Box: waehrend des Neustarts Countdown "Reboot n s" (orange), danach "wait..." bis wieder Meldungen kommen,
        /// sonst gruen "online" (Meldungen der letzten 4 s) bzw. rot "offline".</summary>
        private void UpdateSdrStatus()
        {
            if (lblSdrStatus == null) return;
            Color color; string text;
            var now = DateTime.UtcNow;
            if (now < _pttGuardUntil && TezukaMqtt.IsReady && TezukaMqtt.OnAir == true && (now - _pttGuardLastSend).TotalSeconds >= 1)
            {
                _pttGuardLastSend = now;
                _ = GuardPttOffAsync();
            }
            if (_rebootStep != null)
            {
                color = ThemeAccent; text = _rebootStep;
            }
            else if (_rebootStartUtc != DateTime.MinValue)
            {
                double elapsed = (now - _rebootStartUtc).TotalSeconds;
                if (elapsed < RebootCountdownSeconds)
                {
                    color = ThemeAccent;
                    text = "Reboot " + (int)Math.Ceiling(RebootCountdownSeconds - elapsed) + " s";
                }
                else if (TezukaMqtt.IsReady && TezukaMqtt.LastMessageUtc > _rebootStartUtc.AddSeconds(RebootCountdownSeconds))
                {
                    _rebootStartUtc = DateTime.MinValue;   // wieder da
                    color = ThemeSuccess; text = "online";
                }
                else
                {
                    color = ThemeAccent; text = "wait...";
                }
            }
            else if (TezukaMqtt.IsReady && (now - TezukaMqtt.LastMessageUtc).TotalSeconds < 4)
            {
                color = ThemeSuccess; text = "online";
            }
            else
            {
                color = ThemeDanger; text = "offline";
            }

            if (lblSdrStatus.Text != text) lblSdrStatus.Text = text;
            if (_sdrLedColor != color) { _sdrLedColor = color; ledSdr?.Invalidate(); }
        }
    }
}
