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
    /// <summary>PTT, Kanalwahl und die Abfrage des Sendezustands.</summary>
    public partial class PlutoForm
    {
        // "PTT ein" wird verzoegert, bis der Tezuka seine Queue gerade geleert hat (siehe PttQueueGate). Alles hier laeuft
        // auf dem UI-Thread. _pttWait != null: es wird gewartet; _pttSending: ein Befehl ist unterwegs.
        private CancellationTokenSource _pttWait;
        private bool _pttSending;

        private async void BtnPTT_Click(object sender, EventArgs e)
        {
            if (_pttWait != null)
            {
                CancelPttWait("zweiter Klick");
                return;
            }
            if (_pttOn)
            {
                await SendPttAsync(false, CancellationToken.None);   // Ausschalten immer sofort
                return;
            }
            if (!PttGateOpen())
            {
                Log.Information("PTT-Einschalten abgelehnt: {Reason}", PttGateReason());
                UpdatePttGate();
                return;
            }
            await PttOnWhenQueueEmptyAsync();
        }

        private async Task PttOnWhenQueueEmptyAsync()
        {
            var wait = _pttWait = new CancellationTokenSource();
            var started = DateTime.UtcNow;
            var gate = new PttQueueGate(started);
            ShowPttWaiting(null);
            try
            {
                PttQueueGate.Result result;
                while (true)
                {
                    if (wait.IsCancellationRequested) return;
                    if (!FfmpegActive || !TezukaMqtt.IsReady)
                    {
                        Log.Information("PTT-Warten abgebrochen: {Reason}", FfmpegActive ? "Tezuka nicht erreichbar" : "ffmpeg läuft nicht");
                        return;
                    }
                    if (TezukaMqtt.OnAir == true) return;   // schon on air (z.B. am Dashboard geschaltet)

                    result = gate.Check(TezukaMqtt.QueueFrames, TezukaMqtt.QueueAt, DateTime.UtcNow);
                    if (result != PttQueueGate.Result.Wait) break;
                    ShowPttWaiting(gate.EtaSeconds);
                    await Task.Delay(50);
                }

                double seconds = (DateTime.UtcNow - started).TotalSeconds;
                if (result == PttQueueGate.Result.Timeout)
                {
                    Log.Warning("PTT nicht eingeschaltet: {Seconds:0} s lang keine leere Queue (zuletzt {Queue} Frames)", seconds, TezukaMqtt.QueueFrames);
                    MessageBox.Show(this, "PTT was not switched on: the Tezuka did not empty its queue within " + (int)seconds + " s.",
                        "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                // the channel or the symbol rate may have been changed while waiting for the queue
                string bandPlan = BandPlanLock();
                if (bandPlan != null)
                {
                    Log.Warning("PTT nicht eingeschaltet: {Reason}", bandPlan);
                    return;
                }
                // the channel may have been taken while waiting for the queue
                string occupied = OccupiedChannel();
                if (occupied != null)
                {
                    Log.Warning("PTT nicht eingeschaltet: Kanal belegt, {Field}", occupied);
                    return;
                }
                Log.Information("PTT ein nach {Seconds:0.0} s Warten, Queue {Queue} Frames ({Result})", seconds, TezukaMqtt.QueueFrames, result);
                await SendPttAsync(true, wait.Token);
            }
            finally
            {
                if (_pttWait == wait)
                {
                    _pttWait = null;
                    ShowPttButtonNormal();
                }
                wait.Dispose();
            }
        }

        /// <summary>Schickt tx/mute und zieht Anzeige und Rahmen nach. MOX schaltet StationControl
        /// selbst, es folgt dem tx/mute der Box. Wird "ein" waehrend des Sendens abgebrochen, geht sofort wieder "aus" raus.</summary>
        private async Task SendPttAsync(bool on, CancellationToken abort)
        {
            _pttSending = true;
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                {
                    await TezukaMqtt.SetOnAirAsync(on, cts.Token);
                    if (on && abort.IsCancellationRequested)
                    {
                        await TezukaMqtt.SetOnAirAsync(false, cts.Token);
                        return;
                    }
                }
                _pttOn = on;
                // immer ins Log: womit wirklich gesendet wird (Marker = gewaehlter Kanal, Box = von ihr gemeldete Frequenz)
                if (on) AppLog.Always("PTT ein: SR {Sr}, Marker {Marker} MHz, Box {Device} Hz", CmbDatvSr.Text, _markerDownlinkMHz, _txFreqHz);
                SetToggleImage(btnPTT, _pttOn);
                UpdateTxFrame();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "PTT fehlgeschlagen");
                string reason = ex is OperationCanceledException ? "Pluto not reachable (timeout)." : ex.Message;
                MessageBox.Show(this, "PTT command failed:\n" + reason, "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _pttSending = false;
            }
        }

        private void CancelPttWait(string why)
        {
            if (_pttWait == null) return;
            _pttWait.Cancel();
            _pttWait = null;
            ShowPttButtonNormal();
            Log.Information("PTT-Warten abgebrochen: {Reason}", why);
        }

        private void ShowPttWaiting(double? etaSeconds)
        {
            if (btnPTT.Text != "wait") { btnPTT.Text = "wait"; btnPTT.ForeColor = Color.Orange; SetToggleImage(btnPTT, false); }
            string text = etaSeconds.HasValue ? "PTT in about " + (int)Math.Ceiling(etaSeconds.Value) + " s" : "PTT waiting";
            if (lblOnAir.Text != text) lblOnAir.Text = text;
            lblOnAir.ForeColor = ThemeAccent;
        }

        private void ShowPttButtonNormal()
        {
            btnPTT.Text = "PTT";
            btnPTT.ForeColor = Color.Red;
            lblOnAir.Text = _pttOn ? "● ON AIR" : "○ Standby";
            lblOnAir.ForeColor = _pttOn ? ThemeDanger : ThemeMuted;
        }

        // ---- PTT-Freigabe: Einschalten nur, wenn ffmpeg laeuft. Ausschalten ist IMMER moeglich - die Sperre darf
        // nie verhindern, dass ein laufender Sender abgeschaltet wird.
        private readonly System.Windows.Forms.Timer _pttGateTimer = new System.Windows.Forms.Timer { Interval = 250 };
        private readonly ToolTip _pttTip = new ToolTip();
        private bool _plutoReachable;
        // SR, fuer die der Benutzer ausdruecklich einen Kanal gewaehlt hat (null = keine Wahl).
        private string _channelChosenSr;

        /// <summary>Uebernimmt eine Kanalwahl in die Felder/Anzeigen (ohne zu senden).</summary>
        private void ApplyChannelSelectionToUi(PlutoChannelSelection sel)
        {
            cmbChannel.Text = sel.ComboValue ?? "Custom";
            txtFreq.Text = sel.UplinkMHz.ToString("0.000", CultureInfo.InvariantCulture);
            int fineTuneKHz = (int)Math.Round(sel.FineTuneKHz);
            tbFineFreqTune.Value = Math.Max(tbFineFreqTune.Minimum, Math.Min(tbFineFreqTune.Maximum, fineTuneKHz));
            lblFineFreqTuneValue.Text = tbFineFreqTune.Value + " kHz";
            lblDownlinkInfo.Text = $"Downlink: {sel.DownlinkMHz:0.000} MHz";
            lblUplinkInfo.Text = $"Uplink: {sel.UplinkMHz:0.000} MHz";
            _markerDownlinkMHz = sel.DownlinkMHz + fineTuneKHz / 1000.0;
            _markerChannelLabel = sel.ChannelLabel;
            UpdateSpectrumMarker();
            UpdateChannelInfo();
        }

        /// <summary>The field "Channel" names the chosen frequency in the grid of the selected symbol rate (#32).</summary>
        private void UpdateChannelInfo()
        {
            double.TryParse(CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr);
            _spectrumWidget?.SetSymbolRate(sr);
            if (_markerDownlinkMHz == null) return;
            string name = sr > 0 ? _spectrumWidget?.ChannelName(sr, _markerDownlinkMHz.Value) : null;
            lblChannelInfo.Text = "Channel: " + (name?.Replace("KS", "KS - CH ") ?? _markerChannelLabel);
        }

        private double? _markerDownlinkMHz;
        private string _markerChannelLabel;

        /// <summary>Senkrechter Marker im Spektrum: Downlink des gewaehlten Kanals, Breite = SR x 1.35.</summary>
        private void UpdateSpectrumMarker()
        {
            if (_spectrumWidget == null) return;
            _spectrumWidget.SetTxMarker(_markerDownlinkMHz, _markerChannelLabel);
        }

        /// <summary>Merkt die Kanalwahl pro SR (ueberlebt einen Neustart, siehe PushToPluto).</summary>
        private void RememberChannel(PlutoChannelSelection sel)
        {
            _localSettings.LastChannelBySr[CmbDatvSr.Text] = new LastChannelInfo
            {
                ComboValue = sel.ComboValue,
                UplinkMHz = sel.UplinkMHz,
                DownlinkMHz = sel.DownlinkMHz,
                FineTuneKHz = sel.FineTuneKHz,
                ChannelLabel = sel.ChannelLabel,
            };
            _localSettingsManager.SaveSettings(_localSettings);
        }

        private PlutoChannelSelection RecallChannel(string sr)
        {
            if (!_localSettings.LastChannelBySr.TryGetValue(sr, out var c) || c == null) return null;
            return new PlutoChannelSelection
            {
                ComboValue = c.ComboValue,
                UplinkMHz = c.UplinkMHz,
                DownlinkMHz = c.DownlinkMHz,
                FineTuneKHz = c.FineTuneKHz,
                ChannelLabel = c.ChannelLabel,
            };
        }

        private bool HasChosenChannel()
        {
            return _channelChosenSr != null && _channelChosenSr == CmbDatvSr.Text;
        }

        private bool PttGateOpen()
        {
            // Kanal- und VideoBuffer-Pruefung gibt es beim Tezuka nicht - hier genuegt ein laufender ffmpeg.
            return FfmpegActive && BandPlanLock() == null && OccupiedChannel() == null;
        }

        /// <summary>Ab 500 KS darf das Signal nicht ueber die gestrichelte Linie reichen (Mitte + halbe Symbolrate):
        /// 500KS9 auf 10496.75 geht noch, ab 500KS10 ist gesperrt. null = frei. Gilt nur fuer das Einschalten.</summary>
        private string BandPlanLock()
        {
            if (!(_markerDownlinkMHz is double mhz)) return null;
            if (!double.TryParse(CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr) || sr < 500) return null;
            double limit = PlutoSpectrumWidget.No500KsAboveMHz;
            return mhz + sr / 2000.0 > limit + 0.001
                ? "500 kS and more only below " + limit.ToString("0.0", CultureInfo.InvariantCulture) + " MHz"
                : null;
        }

        // #7: the red field of the reception spectrum which the chosen channel overlaps, null: free or not known.
        // Only asked before switching on - while transmitting the own signal is in the spectrum.
        private string OccupiedChannel()
        {
            if (_spectrumWidget == null || _markerDownlinkMHz == null) return null;
            if (!double.TryParse(CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr)) return null;
            return _spectrumWidget.OccupiedBy(_markerDownlinkMHz.Value, sr);
        }

        private bool ChannelNotReceived()
        {
            return _spectrumWidget != null && _markerDownlinkMHz != null
                && double.TryParse(CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr)
                && _spectrumWidget.NotReceived(_markerDownlinkMHz.Value, sr);
        }

        private string PttGateReason()
        {
            if (CurrentDevice()?.RxOnly == true) return "This device is \"RX only\" (tab Control)";
            if (!_plutoReachable) return "Tezuka not reachable (MQTT/callsign)";
            if (!FfmpegActive) return "PTT locked: ffmpeg is not running";
            if (BandPlanLock() != null) return "PTT locked: " + BandPlanLock();
            return "PTT locked: channel occupied, " + OccupiedChannel();
        }

        private void UpdatePttGate()
        {
            // Die Bandplan-Sperre gilt auch waehrend der Sendung: Profil, SR und Kanal lassen sich dabei im Hauptfenster
            // wechseln, dann geht PTT aus.
            if (_pttOn && !_pttSending && BandPlanLock() != null)
            {
                AppLog.Always("PTT aus: {Reason} (SR {Sr}, Marker {Marker} MHz)", BandPlanLock(), CmbDatvSr.Text, _markerDownlinkMHz);
                _ = SendPttAsync(false, CancellationToken.None);
            }

            bool allow = CurrentDevice()?.RxOnly != true && _plutoReachable && (_pttOn || _pttWait != null || PttGateOpen());
            if (btnPTT.Enabled != allow)
            {
                btnPTT.Enabled = allow;
                Log.Debug("PTT-Button {State} ({Reason})", allow ? "freigegeben" : "gesperrt", allow ? "ok" : PttGateReason());
            }
            _pttTip.SetToolTip(btnPTT, !allow ? PttGateReason()
                : _pttWait != null ? "waiting for the Tezuka to empty its queue\nClick: cancel"
                : !_pttOn && _spectrumWidget?.HasOccupancy != true ? "No reception spectrum: the channel is not checked"
                : !_pttOn && ChannelNotReceived() ? "The fallback receiver does not see this channel: it is not checked" : "");
        }

        private bool _onAirPollBusy;
        private bool _gainInitSent;
        private bool _applyingDevicePower;

        // Oszillator-Korrektur (Control > Configuration): Regler in Zehntel-ppm, Bereich +-200 ppm wie die Calibrate-Seite
        // des Tezuka-Dashboards. main/freq_correction und state/system/xo_correction tragen die Oszillator-Frequenz in Hz.
        private const double XoBaseHz = 40000000;
        private readonly System.Windows.Forms.Timer _ppmApplyDebounce = new System.Windows.Forms.Timer { Interval = 500 };
        private bool _applyingDevicePpm;
        private DateTime _lastPpmUserChange = DateTime.MinValue;

        private TextBox txtXoFreq, txtXoDeviation, txtXoCorr;
        private double _txFreqHz = double.NaN;   // state/tx/frequency: zuletzt eingestellte Sendefrequenz in Hz

        private void UpdateXoDeviation()
        {
            if (txtXoDeviation == null || txtXoCorr == null) return;
            // Oszillator-Frequenz laut Reglerstand: 40 MHz + ppm * 40 (entspricht main/freq_correction bzw. state/system/xo_correction)
            long xoHz = (long)Math.Round(XoBaseHz + tbFreqCorrection.Value / 10.0 * XoBaseHz / 1e6);
            double ppm = tbFreqCorrection.Value / 10.0;
            if (_plainDvb2Ui)   // PlutoDVB2: der gelesene Wert in Hz, ohne die Rasterung des Reglers
            {
                if (!_plainXoHz.HasValue) { txtXoCorr.Text = txtXoFreq.Text = txtXoDeviation.Text = "-"; return; }
                xoHz = _plainXoHz.Value;
                ppm = (xoHz - XoBaseHz) / (XoBaseHz / 1e6);
            }
            txtXoCorr.Text = xoHz.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') + " (" + (xoHz - (long)XoBaseHz).ToString("+0;-0;0", CultureInfo.InvariantCulture) + " Hz)";
            if (double.IsNaN(_txFreqHz)) { txtXoFreq.Text = "-"; txtXoDeviation.Text = "-"; return; }
            txtXoFreq.Text = _txFreqHz.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') + " Hz";
            double hz = _txFreqHz * ppm / 1e6;
            txtXoDeviation.Text = hz.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " Hz";
        }

        private static string FormatPpm(int tenthPpm)
        {
            return (tenthPpm / 10.0).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " ppm";
        }
        private DateTime _lastPowerUserChange = DateTime.MinValue;

        private async void TimerOnAir_Tick(object sender, EventArgs e)
        {
            if (_onAirPollBusy) return;
            _onAirPollBusy = true;
            try
            {
                    CheckPlainDvb2Restart();
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                    {
                        bool ready = await TezukaMqtt.EnsureReadyAsync(TimeSpan.FromSeconds(1), cts.Token);
                        // tx/mute kennt die Box nur, wenn sie es meldet oder wir es gesetzt haben -
                        // sonst lokalen PTT-Zustand beibehalten.
                        bool onAir = TezukaMqtt.OnAir ?? _pttOn;
                        if (_pttWait == null)   // waehrend des Wartens zeigt ShowPttWaiting() den Stand
                        {
                            lblOnAir.Text = ready ? (onAir ? "● ON AIR" : "○ Standby") : "○ Offline";
                            lblOnAir.ForeColor = ready && onAir ? ThemeDanger : ThemeMuted;
                        }
                        _pttOn = ready && onAir;
                        SetToggleImage(btnPTT, _pttOn);
                        UpdateTxFrame();
                        _plutoReachable = ready;
                        if (ready) UpdateDeviceCapabilities();
                        UpdatePttGate();
                        // Einmalig nach dem ersten Verbinden: Default-Power (-34 dBm) als tx/gain setzen.
                        if (ready && !_gainInitSent)
                        {
                            _gainInitSent = true;
                            _lastPowerUserChange = DateTime.UtcNow;
                            await PublishPowerLiveAsync();
                        }
                    }
            }
            catch
            {
                // Gerät nicht erreichbar - PTT blind lassen (deaktiviert), naechster Tick versucht's erneut
                _plutoReachable = false;
                UpdatePttGate();
                lblOnAir.Text = "○ Offline";
                lblOnAir.ForeColor = ThemeMuted;
            }
            finally
            {
                _onAirPollBusy = false;
            }
        }

        private Label lblTxClock;
        private DateTime? _txStarted;

        /// <summary>Sendedauer (Min:Sek) hinter ON AIR; in Standby bleibt die Dauer des letzten Durchgangs stehen.
        /// Ist der Tezuka kurz nicht erreichbar, laeuft die Zeit weiter - der Sender ist dann nicht sicher aus.</summary>
        private void UpdateTxClock()
        {
            double.TryParse(CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr);
            _spectrumWidget?.SetTransmit(_pttOn, sr);
            if (!_pttOn)
            {
                if (_plutoReachable) _txStarted = null;
                if (_txStarted == null) { lblTxClock.ForeColor = ThemeMuted; return; }
            }
            if (_txStarted == null) _txStarted = DateTime.UtcNow;

            TimeSpan t = DateTime.UtcNow - _txStarted.Value;
            string text = ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00");
            if (lblTxClock.Text != text) lblTxClock.Text = text;
            lblTxClock.ForeColor = _pttOn ? ThemeDanger : ThemeMuted;
        }
    }
}
