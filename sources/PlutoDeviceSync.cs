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
    /// <summary>Abgleich mit dem SDR ueber MQTT: Werte lesen und senden.</summary>
    public partial class PlutoForm
    {
        private PlutoModulatorFields BuildModulatorFieldsFromUi()
        {
            return new PlutoModulatorFields
            {
                Power = (tbPower.Value / 10.0).ToString("0.0", CultureInfo.InvariantCulture),
                Callsign = _localSettings.Callsign,
                ProvName = _localSettings.ProvName,
                Freq = txtFreq.Text,
                FineFreqTune = tbFineFreqTune.Value.ToString(CultureInfo.InvariantCulture),
                Channel = cmbChannel.Text,
                Mode = _currentMode,
                Modulation = _currentModulation,
                SymbolRate = _currentSr,
                Fec = _currentFec,
                Pilots = cmbPilots.Text,
                Frame = cmbFrame.Text,
                Rolloff = cmbModRolloff.Text,
            };
        }

        /// <summary>Sendet den kompletten aktuellen UI-Stand der Modulator-Felder an modulator_save.php -
        /// gemeinsam genutzt vom "Apply Modulator"-Button, dem Kanal-Klick im Reception-Spectrum und dem
        /// Power-Regler, damit beide Wege wirklich live beim Geraet ankommen (nicht nur im Textfeld).</summary>
        /// <summary>Schickt die Modulator-Felder an das gewaehlte DATV-Geraet: F5OEO 2202 per
        /// modulator_save.php, Tezuka per MQTT (TezukaMqtt.ApplyModulatorAsync).</summary>
        private Task<bool> SendModulatorToDeviceAsync(PlutoModulatorFields fields)
        {
            return TezukaMqtt.ApplyModulatorAsync(fields, Pluto_IP);
        }

        private async Task ApplyModulatorAsync()
        {
            bool ok = await SendModulatorToDeviceAsync(BuildModulatorFieldsFromUi());
            if (!ok)
                MessageBox.Show(this, "The modulator settings could not be sent (see console).", "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private string _infoDevice = "", _infoFw = "", _infoDvb = "";

        /// <summary>Plattform und Firmware-Version der Box oben rechts in der Tab-Zeile (dt/pluto/&lt;call&gt;/system/device,
        /// state/main/fw_version). PlutoDVB2 hat keine fw_version: dort steht die DVB-Daemon-Version (dt/pluto/&lt;call&gt;/system/version).</summary>
        private void UpdateDeviceInfo()
        {
            if (_tabStrip == null) return;
            _tabStrip.InfoText = string.Join("\n", new[] { _infoDevice, TezukaMqtt.IsPlainDvb2 ? _infoDvb : _infoFw }.Where(s => !string.IsNullOrEmpty(s)));
        }

        private string _devConstel, _devFec;

        // Nach einem Profilklick bzw. einer Eingabe uebernimmt die App fuer kurze Zeit keine von der Box gemeldeten Modulator-Werte:
        // die Box meldet jede Sekunde ihren (noch alten) Stand und wuerde die gerade gesetzten Werte sofort ueberschreiben.
        private DateTime _settingsGuardUntil = DateTime.MinValue;

        // Grundeinstellung nach dem Start der App: Profil "333 2/3 8P" (8PSK 2/3 @ 333 KS) ohne Zutun des Nutzers an die Box senden,
        // damit der Tezuka grundsaetzlich bereit ist. Ohne ffmpeg-Start (das Profil wird nur uebernommen und gesendet, nicht aktiviert).
        private bool _initialProfilePending = true;
        private const string InitialProfileMode = "8PSK 2/3", InitialProfileSr = "333";

        private void TryApplyInitialProfile()
        {
            if (!_initialProfilePending) return;
            if (CurrentEncoderName() == null) return;                              // erst nach der automatischen Encoderwahl (Startup-Timer)
            if (!TezukaMqtt.IsReady || TezukaMqtt.DeviceMute == null) return;      // erst wenn die Box erreichbar ist und ihren Zustand gemeldet hat
            _initialProfilePending = false;
            Log.Information("Grundeinstellung: Profil {Mode} @ {Sr} KS", InitialProfileMode, InitialProfileSr);
            _ = ApplyBaseProfileAsync(InitialProfileMode, InitialProfileSr);
        }

        /// <summary>Profil-Werte in "Settings" laden und an die Box senden (ohne ein Profil zu aktivieren). Meldet die Box on air (nach einem Reset
        /// ist tx/mute = 0), wird zuerst PTT ausgeschaltet. Das Senden wird nach 5 s einmal wiederholt: direkt nach dem Hochfahren hat der Daemon
        /// die Befehle (QoS 0) evtl. noch nicht angenommen; die Wiederholung mit denselben Werten schadet nicht.</summary>
        private async Task ApplyBaseProfileAsync(string mode, string sr)
        {
            if (TezukaMqtt.DeviceMute == "0")
            {
                Log.Information("Box meldet on air - PTT wird vor dem Senden der Einstellungen ausgeschaltet");
                DateTime lastSend = DateTime.MinValue;
                await WaitUntilAsync(() =>
                {
                    if ((DateTime.UtcNow - lastSend).TotalSeconds >= 1.5) { lastSend = DateTime.UtcNow; _ = GuardPttOffAsync(); }
                    return TezukaMqtt.DeviceMute == "1";
                }, 6000);
            }
            ApplyProfile(mode, sr);
            PushToPluto();
            await Task.Delay(5000);
            PushToPluto();
            Log.Information("Profil {Mode} @ {Sr} KS gesendet (2x)", mode, sr);
        }

        // Die Box startet nach einem Reset mit ihren Werkseinstellungen (Passthrough, QPSK 1/4, ...) und meldet die - die Oberflaeche
        // wuerde sie uebernehmen. Erkennt die App den Neustart (Uptime sinkt), sendet sie wieder die Grundeinstellung (ApplyProfileAfterRestartAsync).
        private double _lastUptime = -1;
        private bool _reapplyPending;

        // PlutoDVB2 meldet keine Uptime, sendet aber laufend Telemetrie: Pause = Neustart (oder abgezogen).
        private const int SilentBoxSeconds = 5;
        private string _silentHost;      // Box, die verstummt ist, sonst null
        private bool _silentBoxBack;     // sie meldet sich wieder, tx/mute ist aber noch nicht bekannt

        private void CheckPlainDvb2Restart()
        {
            double quiet = (DateTime.UtcNow - TezukaMqtt.LastMessageUtc).TotalSeconds;
            if (_silentHost != null && _silentHost != TezukaMqtt.Host) { _silentHost = null; _silentBoxBack = false; }
            if (_silentHost == null)
            {
                if (!TezukaMqtt.IsPlainDvb2 || quiet < SilentBoxSeconds) return;
                _silentHost = TezukaMqtt.Host;
                _silentBoxBack = false;
                Log.Information("Box {Host} meldet sich nicht mehr", _silentHost);
                TezukaMqtt.ForgetDeviceState();
            }
            else if (!_silentBoxBack)
            {
                if (quiet >= 2) return;
                _silentBoxBack = true;
                _pttGuardUntil = DateTime.UtcNow.AddSeconds(90);   // nach dem Booten sendet sie (tx/mute = 0): PTT aus
                Log.Information("Box {Host} ist wieder da - PTT wird ausgeschaltet", _silentHost);
            }
            else if (TezukaMqtt.DeviceMute != null)
            {
                _silentHost = null;
                _silentBoxBack = false;
                GuardSettingsFromDevice();
                _ = ApplyProfileAfterRestartAsync();
            }
        }
        private void GuardSettingsFromDevice() { _settingsGuardUntil = DateTime.UtcNow.AddSeconds(6); }

        /// <summary>Uebernimmt einen von der Box gemeldeten Wert (dt/pluto/&lt;call&gt;/tx/dvbs2/&lt;key&gt;) in die
        /// Profile-Tab-Controls. Die Controls loesen dabei keinen Rueckversand aus (der laeuft nur ueber
        /// SelectionChangeCommitted/Click = Nutzeraktion).</summary>
        private void ApplyDeviceSetting(string key, string value)
        {
            value = (value ?? "").Trim();
            if (key.StartsWith("env_", StringComparison.Ordinal)) { ApplyNetworkField(key.Substring(4), value); return; }
            if (key.StartsWith("net_", StringComparison.Ordinal)) { _netInfo[key.Substring(4)] = value; UpdateNetworkInfo(); return; }
            if (key == "uptime")
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double up))
                {
                    if (_lastUptime > 0 && up + 5 < _lastUptime) { _reapplyPending = true; _pttGuardUntil = DateTime.UtcNow.AddSeconds(90); Log.Information("Box neu gestartet (Uptime {Old} -> {New} s) - Grundeinstellung wird erneut gesendet", _lastUptime, up); }
                    _lastUptime = up;
                }
                return;
            }
            if (key == "constel" && _reapplyPending)
            {
                _reapplyPending = false;   // der DVB-Daemon der Box laeuft wieder (er meldet Telemetrie)
                GuardSettingsFromDevice();
                _ = ApplyProfileAfterRestartAsync();
                return;
            }
            if (DateTime.UtcNow < _settingsGuardUntil && (key == "constel" || key == "fec" || key == "fecmode" || key == "sr" || key == "pilots" || key == "frame" || key == "firfilter" || key == "streammode")) return;
            switch (key)
            {
                case "op_name": _localSettings.LastOperatorName = value; ApplyOperatorField(txtOpName, ref _opNameSynced, value); break;
                case "op_callsign": ApplyOperatorField(txtOpCall, ref _opCallSynced, value); break;
                case "op_locator": _localSettings.LastLocator = value; ApplyOperatorField(txtOpLocator, ref _opLocatorSynced, value); break;
                case "tssourceaddress":
                    if (txtTsAddr != null)
                    {
                        if (txtTsAddr.Text == _tsAddrSynced || !txtTsAddr.Focused) txtTsAddr.Text = value;   // nicht ueberschreiben, solange der Nutzer tippt
                        _tsAddrSynced = value;
                    }
                    break;
                case "fpgatemp":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fpgaT)) traceFpgaTemp.SetValue(true, fpgaT);
                    break;
                case "adtemp":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double adT)) traceAdcTemp.SetValue(true, adT);
                    break;
                case "txoverload": _txClipping = value == "1"; _ledClipping?.Invalidate(); break;
                case "txdma": if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long dma)) { _txDma = dma; _dmaBar?.Invalidate(); } break;
                case "txunderflow": _txUnderflow = value == "1"; _ledUnderflow?.Invalidate(); break;
                case "txfreq":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fHz)) { _txFreqHz = fHz; UpdateXoDeviation(); }
                    break;
                case "xo":
                    {
                        // state/system/xo_correction = Oszillator in Hz -> ppm; nicht waehrend/kurz nach eigener Bedienung uebernehmen
                        if ((DateTime.UtcNow - _lastPpmUserChange).TotalSeconds < 3 || _ppmApplyDebounce.Enabled) break;
                        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz)) break;
                        int tenth = (int)Math.Round((hz - XoBaseHz) / (XoBaseHz / 1e6) * 10);
                        tenth = Math.Max(tbFreqCorrection.Minimum, Math.Min(tbFreqCorrection.Maximum, tenth));
                        if (tenth == tbFreqCorrection.Value) break;
                        _applyingDevicePpm = true;
                        try { tbFreqCorrection.Value = tenth; }
                        finally { _applyingDevicePpm = false; }
                        break;
                    }
                case "device": _infoDevice = value; UpdateDeviceInfo(); break;
                case "fwversion": _infoFw = value; UpdateDeviceInfo(); break;
                case "dvbversion": _infoDvb = value; UpdateDeviceInfo(); break;
                case "gain":
                    {
                        // "-34.000000 dB" -> Power-Regler nachfuehren (ohne Rueckversand). Waehrend der Nutzer selbst
                        // am Regler/DRV dreht (bzw. kurz danach) nicht ueberschreiben - die Box meldet sonst noch den alten Wert.
                        // Erst nach dem einmaligen Default-Senden (-34 dBm) zuhoeren, sonst ueberschreibt der Startwert der Box den Default.
                        bool blocked = !_gainInitSent || (DateTime.UtcNow - _lastPowerUserChange).TotalSeconds < 3 || _powerApplyDebounce.Enabled;
                        if (blocked)
                        {
                            Log.Information("state/tx/gain={Value} nicht uebernommen (initSent={Init}, sekSeitBedienung={Sec:0.0}, debounce={Deb})",
                                value, _gainInitSent, (DateTime.UtcNow - _lastPowerUserChange).TotalSeconds, _powerApplyDebounce.Enabled);
                            break;
                        }
                        string num = value.Split(' ')[0];
                        if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double g)) break;
                        int v = Math.Max(tbPower.Minimum, Math.Min(tbPower.Maximum, (int)Math.Round(g * 10)));
                        if (v == tbPower.Value) break;
                        Log.Information("state/tx/gain={Value} uebernommen: Power {Old} -> {New}", value, tbPower.Value / 10.0, v / 10.0);
                        _applyingDevicePower = true;
                        try
                        {
                            tbPower.Value = v;
                            DRV = g;
                            NudDrv.Value = Math.Max(NudDrv.Minimum, Math.Min(NudDrv.Maximum, (decimal)g));
                        }
                        finally { _applyingDevicePower = false; }
                        break;
                    }
                case "streammode":
                    int mi = Array.IndexOf(StreamModeValues, value);
                    if (mi >= 0) { CmbStreamMode.SelectedIndex = mi; _currentMode = value == "dvbs" ? "DVBS" : "DVBS2"; }
                    break;
                case "constel": _devConstel = value.ToUpperInvariant(); ApplyDeviceMode(); break;
                case "fec": _devFec = value; ApplyDeviceMode(); break;
                case "sr":
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr))
                    {
                        string k = ((long)Math.Round(sr / 1000.0)).ToString(CultureInfo.InvariantCulture);
                        if (CmbDatvSr.Items.Contains(k)) { CmbDatvSr.SelectedItem = k; _currentSr = k; }
                    }
                    break;
                case "pilots": ChkPilots.Checked = value == "1" || value.Equals("on", StringComparison.OrdinalIgnoreCase) || value.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "fecmode": ChkVariable.Checked = value.Equals("variable", StringComparison.OrdinalIgnoreCase); break;
                case "frame": ChkShortFrame.Checked = value.IndexOf("short", StringComparison.OrdinalIgnoreCase) >= 0; break;
                case "firfilter":
                    CmbDatvRolloff.SelectedItem = value == "1" ? "0.15" : "0.20";
                    cmbModRolloff.Text = CmbDatvRolloff.Text;
                    break;
            }
        }

        private void ApplyDeviceMode()
        {
            if (string.IsNullOrEmpty(_devConstel) || string.IsNullOrEmpty(_devFec)) return;
            string item = _devConstel + " " + _devFec;
            if (CmbDatvMode.Items.Contains(item))
            {
                CmbDatvMode.SelectedItem = item;
                _currentModulation = _devConstel;
                _currentFec = _devFec.Replace("/", "");
            }
        }

        /// <summary>Nach dem Neustart der Box: Grundeinstellung wie beim Start der App (Profil 333 2/3 8P). Laeuft gerade ein Profil (ffmpeg),
        /// wird stattdessen dieses wieder gesendet - der Encoder laeuft ja mit dessen Werten. Es wird kein Profil aktiviert, ffmpeg nicht gestartet.</summary>
        private async Task ApplyProfileAfterRestartAsync()
        {
            await Task.Delay(2000);   // dem Daemon kurz Zeit geben
            string mode = InitialProfileMode, sr = InitialProfileSr;
            if (_activeProfileButton != null && _activeProfileMode != null) { mode = _activeProfileMode; sr = _activeProfileSr; }
            Log.Information("Nach dem Neustart der Box: Profil {Mode} @ {Sr} KS", mode, sr);
            await ApplyBaseProfileAsync(mode, sr);
        }

        private async Task PublishDatvModeLiveAsync()
        {
            GuardSettingsFromDevice();
            string[] parts = (CmbDatvMode.Text ?? "").Split(' ');
            if (parts.Length != 2) return;
            _currentModulation = parts[0];
            _currentFec = parts[1].Replace("/", "");
            await TezukaMqtt.SetAsync("tx/dvbs2/constel", parts[0].ToLowerInvariant());
            ChkVariable.Checked = false;
            await TezukaMqtt.SetAsync("tx/dvbs2/fecmode", "fixed");
            await TezukaMqtt.SetAsync("tx/dvbs2/fec", parts[1]);
        }

        private async Task PublishDatvSrLiveAsync()
        {
            GuardSettingsFromDevice();
            if (!double.TryParse(CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double srK)) return;
            _currentSr = CmbDatvSr.Text;
            await TezukaMqtt.SetAsync("tx/dvbs2/sr", ((long)Math.Round(srK * 1000)).ToString(CultureInfo.InvariantCulture));
        }

        private async Task PublishDatvRolloffLiveAsync()
        {
            GuardSettingsFromDevice();
            cmbModRolloff.Text = CmbDatvRolloff.Text;
            await TezukaMqtt.SetAsync("tx/dvbs2/firfilter", CmbDatvRolloff.Text == "0.15" ? "1" : "0");
        }

        /// <summary>Live-Power-Aenderung ueber MQTT statt ueber ApplyModulatorAsync()/modulator_save.php -
        /// letzteres schreibt settings.txt komplett neu und reprogrammiert dabei den ganzen Modulator
        /// (empirisch bestaetigt: kurzer Leistungsabfall bei jeder Profil-/Power-Aenderung ueber diesen
        /// Weg, wie es die eigene Pluto-Weboberflaeche fuer den Power-Regler NICHT tut). PlutoMqtt.
        /// PublishFieldAsync() bildet stattdessen exakt deren eigenen Live-Update-Pfad nach (siehe
        /// PlutoApi.PlutoMqtt-Dokumentation).</summary>
        private async Task PublishPowerLiveAsync()
        {
            string power = (tbPower.Value / 10.0).ToString("0.0", CultureInfo.InvariantCulture);
            if (TezukaMqtt.TryGainDb(power, out string gain)) await TezukaMqtt.SetAsync("tx/gain", gain);
        }

        /// <summary>Live-Fine-Tune-Aenderung ueber MQTT - gleicher Grund wie PublishPowerLiveAsync():
        /// modulator_save.php wuerde den ganzen Modulator neu programmieren statt nur die Frequenz
        /// sanft nachzuziehen. WICHTIG (live am Geraet bestaetigt): reines Publizieren von "finefreqtune"
        /// alleine bewegt die Frequenz NICHT - das Pluto-Backend reagiert fuers Live-Retuning nur auf
        /// das absolute "freq"-Feld. pluto.php's eigenes update_slider_finefreqtune() macht das genauso:
        /// es setzt "freq" = f-central + finefreqtune*0.001 UND loest darauf explizit ein .change() aus,
        /// was den globalen MQTT-Change-Handler zusaetzlich fuer "freq" feuert. Deshalb hier beide Felder
        /// publizieren, nicht nur finefreqtune. txtFreq (die stabile Basis/"f-central") bleibt dabei
        /// unveraendert. "Frequency correction" (Tab Control, Gruppe Configuration) ist ein zweiter,
        /// unabhaengiger Live-Offset auf derselben Basis - Summe aus Fine Tune + Frequency Correction
        /// ergibt den tatsaechlich gesendeten Offset. Beide Regler rufen dieselbe Methode auf, damit
        /// immer beide Werte zusammen neu berechnet/gesendet werden, egal welcher gerade bewegt wurde.</summary>
        private async Task PublishTunedFreqLiveAsync()
        {
            string fineTune = tbFineFreqTune.Value.ToString(CultureInfo.InvariantCulture);

            var f = new PlutoModulatorFields { Freq = txtFreq.Text, FineFreqTune = fineTune };
            if (TezukaMqtt.TryTunedFreqHz(f, out long hz)) await TezukaMqtt.SetAsync("tx/frequency", hz.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Leitet das aktuell im Tab "Profile" gewaehlte DATV-Profil an den Pluto-Modulator weiter
        /// per MQTT. Wird von jedem SR-Profil-Button direkt nach Call_FFMPEG(true)
        /// aufgerufen.
        /// </summary>
        internal async void PushToPluto()
        {
            // LOC = reiner Monitor der Einstellungen: ffmpeg sendet nur an Local_IP (VLC/MPV/FFplay), der Pluto bleibt unberuehrt.
            if (Btn_Status_LOCAL)
            {
                Log.Information("LOC aktiv - Modulator-Push zum Pluto uebersprungen");
                return;
            }
            try
            {
                string modeText = CmbDatvMode.Text; // z.B. "8PSK 5/6"
                var parts = modeText.Split(new[] { ' ' }, 2);
                if (parts.Length != 2) return;

                string modulation = parts[0];
                string fecCode = parts[1].Replace("/", "");
                string sr = CmbDatvSr.Text;
                string rolloff = CmbDatvRolloff.Text;
                string power = ((double)NudDrv.Value).ToString("0.0", CultureInfo.InvariantCulture);

                // Kanal NUR aus einer ausdruecklichen Wahl des Benutzers (Klick im Reception-Spectrum) fuer
                // genau diese SR - in dieser Sitzung oder als zuletzt genutzter Kanal dieser SR aus einer
                // frueheren Sitzung. Frueher sprang hier ohne Wahl ein Preset aus info\latest.pluto (z.B.
                // "QPSK 5/6 @ 500" -> CH7) bzw. der erste Kanal der SR ein - dadurch sendete PTT nach dem
                // Neustart ungefragt auf einem Kanal, den niemand gewaehlt hatte. Ohne Wahl wird der
                // Modulator NICHT gesendet und PTT bleibt gesperrt (siehe HasChosenChannel/PttGateOpen).
                if (_channelChosenSr != sr)
                {
                    _channelChosenSr = null;
                    var last = RecallChannel(sr);
                    if (last != null)
                    {
                        ApplyChannelSelectionToUi(last);
                        _channelChosenSr = sr;
                        Log.Information("Letzter Kanal fuer SR {Sr} wiederhergestellt: {Channel}", sr, last.ComboValue ?? "Freihand");
                    }
                }
                bool channelChosen = _channelChosenSr != null;
                string channel = channelChosen ? cmbChannel.Text : "";

                // Freq/FineTune MUESSEN zum gewaehlten "channel" passen (per DevTools am echten Geraet
                // verifiziert, siehe info/ModulatorSave.png: die Seite sendet beim Waehlen eines Kanal-
                // Presets immer eine dazu passende Freq). Deshalb bei Listenkanaelen aus der echten
                // Kanal-Liste ableiten; bei Freihand-Wahl die Werte aus dem Klick (txtFreq/Fine Tune).
                string channelListPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "pluto_channels.txt");
                var matchingChannel = channelChosen ? PlutoChannelList.Load(channelListPath).FirstOrDefault(c => c.ComboValue == channel) : null;
                string freq, fineFreqTune;
                if (matchingChannel != null)
                {
                    freq = matchingChannel.UplinkMHz.ToString("0.000", CultureInfo.InvariantCulture);
                    fineFreqTune = "0";
                }
                else if (channelChosen)
                {
                    freq = txtFreq.Text;
                    fineFreqTune = tbFineFreqTune.Value.ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    freq = "0";          // wird nicht gesendet, nur angezeigt
                    fineFreqTune = "0";
                }

                var fields = new PlutoModulatorFields
                {
                    Power = power,
                    // IMMER aus _localSettings (Control-Tab "Configuration"), NIE aus dem per-Profil
                    // gespeicherten info\latest.pluto-Export - Callsign/Providername sind Operator-
                    // Stammdaten, keine SR/Modulation-spezifischen Presets. Frueher per Get("callsign", ...)
                    // faelschlich aus latest.pluto uebernommen, was die Configuration-Felder bei jedem
                    // Profil-Klick mit dem eingefrorenen Export-Wert ueberschrieb (siehe ShowProfileFields()).
                    Callsign = _localSettings.Callsign,
                    ProvName = _localSettings.ProvName,
                    Freq = freq,
                    FineFreqTune = fineFreqTune,
                    Channel = channel,
                    Mode = "DVBS2",
                    Modulation = modulation,
                    SymbolRate = sr,
                    Fec = fecCode,
                    Pilots = cmbPilots.Text,      // aktueller Stand (Checkbox/Box), nicht das alte F5OEO-Preset
                    Frame = cmbFrame.Text,
                    Rolloff = rolloff,
                };

                ShowProfileFields(fields);

                // Ohne Kanalwahl geht die Frequenz nicht mit (freq = 0 wird in ApplyModulatorAsync uebersprungen), aber Konstellation, FEC, SR,
                // Rolloff usw. des Profils sehr wohl - sonst blieben die Werte der Box stehen und die Anzeige wuerde wieder darauf zurueckfallen.
                if (!channelChosen)
                    Log.Information("PushToPluto: kein Kanal gewaehlt - Frequenz nicht gesendet, Profilwerte schon");

                await SendModulatorToDeviceAsync(fields);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "PushToPluto fehlgeschlagen");
            }
        }
    }
}
