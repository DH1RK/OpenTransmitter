using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Client.Options;
using Serilog;

namespace DH1RK
{
    /// <summary>
    /// Alle Felder eines modulator_save.php-POSTs (siehe Pluto.md). Von Form1.PushToPluto()
    /// (Profil-Master) und PlutoForm (manuelles Nachjustieren der Pluto-Zusatzfelder) genutzt.
    /// </summary>
    public class PlutoModulatorFields
    {
        public string Power = "-10.0";
        public string Callsign = "";
        public string ProvName = "";
        public string Freq = "0";
        public string FineFreqTune = "0";
        /// <summary>Lokale, geraetespezifische Kalibrierung (siehe PlutoLocalSettings) - additiv zu
        /// FineFreqTune, beide zusammen ergeben den tatsaechlichen Frequenz-Offset auf "Freq".</summary>
        public string FrequencyCorrectionKHz = "0";
        public string Channel = "";
        public string Mode = "DVBS2";
        public string Modulation = "QPSK";
        public string SymbolRate = "500";
        public string Fec = "23";
        public string Pilots = "On";
        public string Frame = "LongFrame";
        public string Rolloff = "0.20";
    }

    /// <summary>
    /// MQTT-Client fuer den Tezuka (F5OEO pluto-ori-ps, Branch tezukadvb): anderes Schema als der
    /// F5OEO 2202 (plutodvb/...). Befehle gehen an cmd/pluto/&lt;call&gt;/&lt;pfad&gt;, Telemetrie kommt auf
    /// dt/pluto/&lt;call&gt;/&lt;pfad&gt;. &lt;call&gt; ist die u-boot-Variable "call" der Box (leer = "nocall") und wird
    /// aus dem ersten empfangenen dt/pluto/&lt;call&gt;/...-Topic gelernt. Bisher nur PTT (tx/mute: 0 = on air,
    /// 1 = stumm); siehe Tezuka.md.
    /// </summary>
    public static class TezukaMqtt
    {
        public const string DefaultHost = "192.168.2.1";   // Werkseinstellung eines Pluto am USB
        private static volatile string _host = DefaultHost;
        /// <summary>MQTT-Broker (= Box-IP), im Tab Control einstellbar (PlutoLocalSettings.MqttHost).</summary>
        public static string Host => _host;
        public const int DefaultPort = 1883;
        private static volatile int _port = DefaultPort;
        public static int Port => _port;

        /// <summary>Adressen der "RX only"-Geraete (Tab Control): an sie wird nichts gesendet, nur mitgehoert.</summary>
        private static volatile string[] _rxOnlyHosts = new string[0];
        public static void SetRxOnlyHosts(IEnumerable<string> hosts)
        {
            _rxOnlyHosts = hosts.Select(h => (h ?? "").Trim().ToLowerInvariant()).Where(h => h.Length > 0).Distinct().ToArray();
        }
        public static bool IsRxOnlyHost(string host) { return Array.IndexOf(_rxOnlyHosts, (host ?? "").Trim().ToLowerInvariant()) >= 0; }

        /// <summary>Die einzige Stelle, die etwas an eine Box schickt.</summary>
        private static Task SendAsync(MqttApplicationMessage msg, CancellationToken ct)
        {
            if (IsRxOnlyHost(Host))
            {
                Log.Information("RX only ({Host}): nicht gesendet: {Topic}", Host, msg.Topic);
                return Task.CompletedTask;
            }
            return _client.PublishAsync(msg, ct);
        }

        /// <summary>Wechselt den Broker: trennt eine bestehende Verbindung und vergisst Callsign/Mute der alten Box,
        /// die naechste Anfrage verbindet neu zum neuen Host.</summary>
        public static void SetHost(string host, int port)
        {
            host = (host ?? "").Trim();
            if (port < 1 || port > 65535) port = DefaultPort;
            if (host.Length == 0 || (host == _host && port == _port)) return;
            _host = host;
            _port = port;
            _call = null;
            _mute = null;
            _hasStateTopics = false;
            lock (CcErrorTimes) CcErrorTimes.Clear();
            QueueFrames = InputBitrate = TsBitrate = double.NaN;
            QueueAt = DateTime.MinValue;
            var c = _client;
            if (c != null && c.IsConnected)
            {
                try { c.DisconnectAsync().Wait(2000); } catch (Exception ex) { Log.Debug(ex, "Tezuka-MQTT Trennen beim Hostwechsel"); }
            }
            Log.Information("Tezuka-MQTT-Broker: {Host}:{Port}", host, port);
        }

        /// <summary>Die Box ist verstummt (Neustart, abgezogen): Zustand verwerfen und die Verbindung trennen, damit die naechste
        /// Anfrage neu verbindet und Callsign und tx/mute frisch lernt.</summary>
        public static void ForgetDeviceState()
        {
            _call = null;
            _mute = null;
            DeviceMute = null;
            var c = _client;
            if (c != null && c.IsConnected)
                _ = c.DisconnectAsync().ContinueWith(t => Log.Debug(t.Exception, "Tezuka-MQTT Trennen"), TaskContinuationOptions.OnlyOnFaulted);
        }

        private static readonly MqttFactory Factory = new MqttFactory();
        private static readonly SemaphoreSlim ConnectLock = new SemaphoreSlim(1, 1);
        private static IMqttClient _client;
        private static volatile string _call;
        private static volatile string _mute;   // letzter bekannter tx/mute-Wert ("0"/"1") oder null
        private static volatile bool _hasStateTopics;   // state/... kommt nur vom api_controller des Tezuka

        /// <summary>Box mit DVB-Daemon, aber ohne die state/- und cmd/operator-Topics des Tezuka (PlutoDVB2 von F5OEO). Der
        /// Versionsstring taugt nicht zur Unterscheidung: auch der Tezuka meldet "PlutoDVB2-...".</summary>
        public static bool IsPlainDvb2 => _call != null && !_hasStateTopics;

        /// <summary>Telemetrie (dt/pluto/&lt;call&gt;/tx/dvbs2/…), NaN = noch nicht empfangen. Queue = wartende
        /// BBframes (waechst bei stummem Sender immer), Input/Ts-Bitrate in bit/s.</summary>
        public static double QueueFrames { get; private set; } = double.NaN;
        public static double InputBitrate { get; private set; } = double.NaN;
        public static double TsBitrate { get; private set; } = double.NaN;

        // PlutoDVB2: tx/dvbs2/ts/ccerror kommt nur, wenn in der letzten Sekunde ein Continuity-Fehler im Eingangsstrom war
        // (Nutzdaten = PID des letzten Fehlers, keine Anzahl).
        private static readonly Queue<DateTime> CcErrorTimes = new Queue<DateTime>();

        /// <summary>Sekunden mit TS-Continuity-Fehlern in der letzten Minute.</summary>
        public static int CcErrorsLastMinute
        {
            get
            {
                lock (CcErrorTimes)
                {
                    while (CcErrorTimes.Count > 0 && (DateTime.UtcNow - CcErrorTimes.Peek()).TotalSeconds > 60) CcErrorTimes.Dequeue();
                    return CcErrorTimes.Count;
                }
            }
        }

        /// <summary>Zeitpunkt (UTC) der letzten Queue-Meldung (auch bei gleichem Wert), MinValue = noch nie.</summary>
        public static DateTime QueueAt { get; private set; } = DateTime.MinValue;

        /// <summary>Zeitpunkt (UTC), zu dem sich die Input-Bitrate zuletzt geaendert hat (MinValue = noch nie). Die Box
        /// meldet sie jede Sekunde, bei fehlendem Strom aber unveraendert den letzten Wert.</summary>
        public static DateTime InputBitrateAt { get; private set; } = DateTime.MinValue;

        /// <summary>Wird (auf einem Hintergrundthread) ausgeloest, wenn sich Queue, Bitrate oder tx/mute geaendert haben.</summary>
        public static event Action TelemetryChanged;

        /// <summary>Modulator-Einstellungen, die die Box unter dt/pluto/&lt;call&gt;/tx/dvbs2/… meldet (constel, sr, fec,
        /// pilots, frame, firfilter): (Pfad nach "tx/dvbs2/", Wert) bei jeder Meldung, auf einem Hintergrundthread.</summary>
        public static event Action<string, string> SettingReceived;

        /// <summary>U-Boot-Variablen mit den Netzwerk-Einstellungen (S40network der Box), gemeldet als state/system/env/&lt;name&gt;.</summary>
        private static readonly string[] NetworkEnvNames = { "hostname", "ipaddr", "ipaddr_host", "netmask", "ipaddr_eth", "netmask_eth", "gateway_eth", "ssid_wlan", "pwd_wlan", "ipaddr_wlan" };

        private static readonly string[] SettingPaths ={ "constel", "sr", "fec", "fecmode", "pilots", "frame", "firfilter", "tssourceaddress" };

        private static void StoreTelemetry(string path, string payload)
        {
            if (path == "system/device" || path == "system/version")
            {
                SettingReceived?.Invoke(path == "system/device" ? "device" : "dvbversion", payload);
                return;
            }
            // PlutoDVB2: AD9361-Temperatur in Tausendstel Grad (der Tezuka meldet sie als state/main/temp in Grad)
            if (path == "temperature_ad")
            {
                if (IsPlainDvb2 && double.TryParse(payload, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double milli))
                    SettingReceived?.Invoke("adtemp", (milli / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture));
                return;
            }
            if (path == "tx/dvbs2/ts/ccerror" || path == "tx/dvbs/ts/ccerror")
            {
                lock (CcErrorTimes) CcErrorTimes.Enqueue(DateTime.UtcNow);
                Log.Warning("TS continuity error at the modulator input, PID {Pid}", payload);
                TelemetryChanged?.Invoke();
                return;
            }
            if (path == "tx/stream/mode")
            {
                SettingReceived?.Invoke("streammode", payload);
                return;
            }
            if (path.StartsWith("tx/dvbs2/", StringComparison.Ordinal))
            {
                string key = path.Substring("tx/dvbs2/".Length);
                if (Array.IndexOf(SettingPaths, key) >= 0)
                {
                    Log.Debug("Tezuka dt {Path}={Value}", path, payload);
                    SettingReceived?.Invoke(key, payload);
                    return;
                }
            }

            double v;
            bool numeric = double.TryParse(payload, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
            switch (path)
            {
                case "tx/dvbs2/queue": if (numeric) { QueueFrames = v; QueueAt = DateTime.UtcNow; } else return; break;
                case "tx/dvbs2/ts/inputbitrate": if (numeric)
                    {
                        // Die Box wiederholt den letzten Messwert jede Sekunde, auch wenn kein Strom mehr ankommt - ein echter
                        // Strom schwankt dagegen. Nur eine Aenderung gilt als frische Messung.
                        if (!double.IsNaN(InputBitrate) && v != InputBitrate) InputBitrateAt = DateTime.UtcNow;
                        InputBitrate = v;
                    }
                    else return;
                    break;
                case "tx/dvbs2/ts/bitrate": if (numeric) TsBitrate = v; else return; break;
                case "tx/mute": break;
                default: return;
            }
            TelemetryChanged?.Invoke();
        }

        /// <summary>Zeitpunkt (UTC) der zuletzt empfangenen MQTT-Meldung der Box (irgendein Topic) - die Box sendet laufend, auch im Ruhezustand.</summary>
        public static DateTime LastMessageUtc { get; private set; } = DateTime.MinValue;

        /// <summary>Verbunden und Callsign (Topic-Wurzel) bekannt - PTT kann gesendet werden.</summary>
        public static bool IsReady => _client != null && _client.IsConnected && _call != null;

        /// <summary>Letzter von der Box selbst gemeldeter tx/mute-Wert ("0" = on air, "1" = stumm), null = noch nicht gemeldet.
        /// Anders als <see cref="OnAir"/> nicht durch eigene Befehle vorbelegt - bestaetigt also, dass die Box wirklich umgeschaltet hat.</summary>
        public static volatile string DeviceMute;

        /// <summary>true = on air (tx/mute 0), null = unbekannt (noch keine dt-Meldung/kein Befehl).</summary>
        public static bool? OnAir => _mute == null ? (bool?)null : _mute == "0";

        public static string Call => _call;

        private static async Task<IMqttClient> GetConnectedClientAsync(CancellationToken ct)
        {
            if (_client != null && _client.IsConnected) return _client;

            await ConnectLock.WaitAsync(ct);
            try
            {
                if (_client != null && _client.IsConnected) return _client;
                if (_client == null)
                {
                    _client = Factory.CreateMqttClient();
                    _client.UseApplicationMessageReceivedHandler(e =>
                    {
                        LastMessageUtc = DateTime.UtcNow;
                        string[] parts = e.ApplicationMessage.Topic.Split('/');
                        if (parts[0] == "state") _hasStateTopics = true;
                        // state/net/{dns,gateway,hostname,<iface>/{ip,mask,mac}} (Ist-Zustand der Schnittstellen)
                        if (parts.Length >= 3 && parts[0] == "state" && parts[1] == "net")
                        {
                            SettingReceived?.Invoke("net_" + string.Join("/", parts, 2, parts.Length - 2), Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        if (parts.Length == 4 && parts[0] == "state" && parts[1] == "system" && parts[2] == "env" && Array.IndexOf(NetworkEnvNames, parts[3]) >= 0)
                        {
                            SettingReceived?.Invoke("env_" + parts[3], Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "tx" && parts[2] == "frequency")
                        {
                            SettingReceived?.Invoke("txfreq", Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "system" && parts[2] == "xo_correction")
                        {
                            SettingReceived?.Invoke("xo", Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "main" && parts[2] == "uptime")
                        {
                            SettingReceived?.Invoke("uptime", Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        // state/main/fpga_temp (XADC, Grad C) und state/main/temp (AD9361, Grad C)
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "main" && (parts[2] == "fpga_temp" || parts[2] == "temp"))
                        {
                            SettingReceived?.Invoke(parts[2] == "fpga_temp" ? "fpgatemp" : "adtemp", Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "main" && parts[2] == "fw_version")
                        {
                            SettingReceived?.Invoke("fwversion", Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "operator")
                        {
                            SettingReceived?.Invoke("op_" + parts[2], Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        // state/tx/gain = "-34.000000 dB" (api_controller der Box, auch wenn jemand im Dashboard aendert)
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "tx" && parts[2] == "gain")
                        {
                            SettingReceived?.Invoke("gain", Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        // state/tx/overload (Clipping) und state/tx/underflow: "0"/"1" wie die LEDs im Dashboard
                        if (parts.Length == 3 && parts[0] == "state" && parts[1] == "tx" && (parts[2] == "overload" || parts[2] == "underflow" || parts[2] == "dma_transfer"))
                        {
                            SettingReceived?.Invoke(parts[2] == "dma_transfer" ? "txdma" : "tx" + parts[2], Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim());
                            return;
                        }
                        // dt/pluto/<call>/<pfad...>
                        if (parts.Length < 4 || parts[0] != "dt" || parts[1] != "pluto") return;
                        _call = parts[2];
                        string payload = Encoding.UTF8.GetString(e.ApplicationMessage.Payload ?? new byte[0]).Trim();
                        if (parts.Length == 5 && parts[3] == "tx" && parts[4] == "mute")
                        {
                            _mute = payload;
                            DeviceMute = payload;
                        }
                        StoreTelemetry(string.Join("/", parts, 3, parts.Length - 3), payload);
                    });
                }

                var options = new MqttClientOptionsBuilder()
                    .WithTcpServer(Host, Port)
                    .WithClientId("OpenTransmitter-tezuka-" + Environment.MachineName)
                    .Build();

                await _client.ConnectAsync(options, ct);
                await _client.SubscribeAsync("dt/pluto/#");
                await _client.SubscribeAsync("state/tx/gain");
                await _client.SubscribeAsync("state/main/fw_version");
                await _client.SubscribeAsync("state/main/uptime");
                await _client.SubscribeAsync("state/main/fpga_temp");
                await _client.SubscribeAsync("state/main/temp");
                await _client.SubscribeAsync("state/system/xo_correction");
                await _client.SubscribeAsync("state/tx/frequency");
                await _client.SubscribeAsync("state/tx/overload");
                await _client.SubscribeAsync("state/tx/underflow");
                await _client.SubscribeAsync("state/tx/dma_transfer");
                await _client.SubscribeAsync("state/net/#");
                foreach (string name in NetworkEnvNames)
                    await _client.SubscribeAsync("state/system/env/" + name);

                // Die U-Boot-Variablen veroeffentlicht die Box nur auf Anfrage (cmd/system/getenv, retained) - nach einem Neustart
                // der Box ist der Broker leer. Deshalb bei jedem (Wieder-)Verbinden alle anfordern ("all" wie das Dashboard; einzelne
                // Anfragen kurz hintereinander gingen auf der Box teilweise verloren, z.B. ipaddr).
                var req = new MqttApplicationMessageBuilder().WithTopic("cmd/system/getenv").WithPayload("all").Build();
                await SendAsync(req, ct);
                await _client.SubscribeAsync("state/operator/#");
                Log.Debug("Tezuka-MQTT verbunden ({Host}:{Port})", Host, Port);
                return _client;
            }
            finally
            {
                ConnectLock.Release();
            }
        }

        /// <summary>Verbindet (falls noetig) und wartet bis zu timeout auf das erste dt/pluto/&lt;call&gt;-Topic.</summary>
        public static async Task<bool> EnsureReadyAsync(TimeSpan timeout, CancellationToken ct)
        {
            await GetConnectedClientAsync(ct);
            var until = DateTime.UtcNow + timeout;
            while (_call == null && DateTime.UtcNow < until)
                await Task.Delay(100, ct);
            return IsReady;
        }

        /// <summary>PTT: tx/mute 0 = senden, 1 = stumm. Nicht retained (sonst loest die Box den Befehl
        /// bei jedem neuen Abo erneut aus). Wirft, wenn Broker/Callsign nicht verfuegbar.</summary>
        public static async Task SetOnAirAsync(bool onAir, CancellationToken ct)
        {
            if (IsRxOnlyHost(Host))
            {
                if (onAir) throw new InvalidOperationException("This device is \"RX only\" (tab Control): PTT is blocked.");
                return;   // es wurde nie getastet, also gibt es auch nichts zurueckzunehmen
            }
            if (!await EnsureReadyAsync(TimeSpan.FromSeconds(3), ct))
                throw new InvalidOperationException("Tezuka: callsign unknown (no dt/pluto/<call>/… message received).");
            string value = onAir ? "0" : "1";
            await PublishAsync("tx/mute", value, ct);
            _mute = value;   // optimistisch - die Box meldet tx/mute nicht zwingend zurueck
            Log.Information("Tezuka PTT {State} (cmd/pluto/{Call}/tx/mute={Value})", onAir ? "ON" : "OFF", _call, value);
        }

        /// <summary>Publiziert cmd/pluto/&lt;call&gt;/&lt;path&gt; (nicht retained, QoS 0). Setzt voraus, dass
        /// EnsureReadyAsync() erfolgreich war.</summary>
        private static async Task PublishAsync(string path, string value, CancellationToken ct)
        {
            // Alles (auch tx/gain, tx/frequency) geht wie beim Dashboard an den DVB-Daemon unter cmd/pluto/<call>/…;
            // die Box meldet das Ergebnis danach als state/tx/… zurueck.
            string topic = "cmd/pluto/" + _call + "/" + path;
            var msg = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(value)
                .Build();
            await SendAsync(msg, ct);
            Log.Debug("Tezuka MQTT {Topic}={Value}", topic, value);
        }

        /// <summary>Befehl an den api_controller der Box (cmd/&lt;path&gt;, ohne Callsign), z.B. operator/name.
        /// Die Box antwortet mit state/&lt;path&gt;.</summary>
        public static async Task<bool> SetGlobalAsync(string path, string value)
        {
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
                {
                    await GetConnectedClientAsync(cts.Token);
                    var msg = new MqttApplicationMessageBuilder().WithTopic("cmd/" + path).WithPayload(value).Build();
                    await SendAsync(msg, cts.Token);
                    Log.Information("Tezuka-MQTT gesendet: cmd/{Path}={Value}", path, value);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Tezuka-MQTT cmd/{Path}={Value} fehlgeschlagen", path, value);
                return false;
            }
        }

        /// <summary>Einzelner Live-Wert (z.B. Power-/Fine-Tune-Regler).</summary>
        public static async Task SetAsync(string path, string value)
        {
            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
                {
                    if (!await EnsureReadyAsync(TimeSpan.FromSeconds(3), cts.Token))
                    {
                        Log.Warning("Tezuka-MQTT {Path}={Value} nicht gesendet: nicht verbunden / Callsign unbekannt", path, value);
                        return;
                    }
                    await PublishAsync(path, value, cts.Token);
                    Log.Information("Tezuka-MQTT gesendet: {Path}={Value}", path, value);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Tezuka-MQTT {Path}={Value} fehlgeschlagen", path, value);
            }
        }

        /// <summary>Entspricht modulator_save.php beim F5OEO: schickt Modus, SR, Konstellation, FEC,
        /// Pilots, Frame, Rolloff, TS-Quelle (UDP, Zieladresse = unser ffmpeg-Ziel), Frequenz und Gain
        /// in der Reihenfolge des Tezuka-Dashboards. Power/DRV wird 1:1 als tx/gain (dB, -80...0)
        /// uebernommen - die Skalen sind nicht kalibriert gleich. Frequenz = Basis + Fine Tune +
        /// Frequency Correction (kHz) in Hz.</summary>
        public static async Task<bool> ApplyModulatorAsync(PlutoModulatorFields f, string udpTarget)
        {
            try
            {
                var inv = CultureInfo.InvariantCulture;
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6)))
                {
                    if (!await EnsureReadyAsync(TimeSpan.FromSeconds(3), cts.Token))
                        throw new InvalidOperationException("Tezuka: callsign unknown (no dt/pluto/<call>/… message received).");

                    string mode = f.Mode == "DVBS" ? "dvbs" : "dvbs2-ts";
                    await PublishAsync("tx/stream/mode", mode, cts.Token);

                    if (double.TryParse(f.SymbolRate, NumberStyles.Float, inv, out double srK))
                        await PublishAsync("tx/dvbs2/sr", ((long)Math.Round(srK * 1000)).ToString(inv), cts.Token);
                    if (!string.IsNullOrEmpty(f.Modulation))
                        await PublishAsync("tx/dvbs2/constel", f.Modulation.ToLowerInvariant(), cts.Token);
                    await PublishAsync("tx/dvbs2/pilots", string.Equals(f.Pilots, "On", StringComparison.OrdinalIgnoreCase) ? "1" : "0", cts.Token);
                    await PublishAsync("tx/dvbs2/frame", (f.Frame ?? "").IndexOf("short", StringComparison.OrdinalIgnoreCase) >= 0 ? "short" : "long", cts.Token);
                    await PublishAsync("tx/dvbs2/firfilter", f.Rolloff == "0.15" ? "1" : "0", cts.Token);

                    string fec = FecWithSlash(f.Fec);
                    if (fec != null)
                    {
                        await PublishAsync("tx/dvbs2/fecmode", "fixed", cts.Token);
                        await PublishAsync("tx/dvbs2/fec", fec, cts.Token);
                    }

                    await PublishAsync("tx/dvbs2/tssourcemode", "0", cts.Token);
                    await PublishAsync("tx/dvbs2/tssourceaddress", udpTarget, cts.Token);

                    if (TryTunedFreqHz(f, out long hz))
                        await PublishAsync("tx/frequency", hz.ToString(inv), cts.Token);
                    if (TryGainDb(f.Power, out string gain))
                        await PublishAsync("tx/gain", gain, cts.Token);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Tezuka-MQTT Modulator-Push fehlgeschlagen");
                return false;
            }
        }

        /// <summary>"23" -> "2/3", "910" -> "9/10".</summary>
        public static string FecWithSlash(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            if (code.Length == 2) return code[0] + "/" + code[1];
            if (code.Length == 3) return code[0] + "/" + code.Substring(1);
            return code;
        }

        public static bool TryTunedFreqHz(PlutoModulatorFields f, out long hz)
        {
            hz = 0;
            var inv = CultureInfo.InvariantCulture;
            if (!double.TryParse(f.Freq, NumberStyles.Float, inv, out double baseMHz) || baseMHz <= 0) return false;
            double.TryParse(f.FineFreqTune, NumberStyles.Float, inv, out double fineKHz);
            double.TryParse(f.FrequencyCorrectionKHz, NumberStyles.Float, inv, out double corrKHz);
            hz = (long)Math.Round((baseMHz + fineKHz / 1000.0 + corrKHz / 1000.0) * 1e6);
            return true;
        }

        /// <summary>DRV/Power -> tx/gain in dB, 1:1 (der Tezuka hat eigene Profile mit eigenem DRV, siehe
        /// PlutoForm.LoadProfileSettingsForDevice), begrenzt auf -80...0.</summary>
        public static bool TryGainDb(string power, out string gain)
        {
            gain = null;
            if (!double.TryParse(power, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return false;
            p = Math.Max(-80, Math.Min(0, Math.Round(p * 4) / 4));   // AD936x: Schritt 0.25 dB (state/caps/tx/gain)
            gain = p.ToString("0.00", CultureInfo.InvariantCulture);
            return true;
        }
    }
}
