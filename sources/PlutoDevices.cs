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
    /// <summary>Geraeteliste, Netzwerksuche, Ports und Eingabegeraete (Tab "Control").</summary>
    public partial class PlutoForm
    {
        /// <summary>Local IP (Player-Ziel) uebernehmen und lokal speichern. Leere Eingabe = bisheriger Wert.</summary>
        private void OnFfmpegTargetChanged()
        {
            string l = txtLocalIp.Text.Trim();
            if (l.Length > 0) Local_IP = l;
            txtLocalIp.Text = Local_IP;
            UpdateLocInfo();
            _localSettings.LocalIp = Local_IP;
            string r = txtReceiverIp.Text.Trim();
            if (r.Length > 0) ReceiverIp = r;
            txtReceiverIp.Text = ReceiverIp;
            _localSettings.ReceiverIp = ReceiverIp;
            _localSettingsManager.SaveSettings(_localSettings);
            Log.Information("FFMPEG-Ziel: Local={L}", Local_IP);
        }

        private void ShowPorts()
        {
            txtEitPort.Text = _localSettings.EitPort.ToString();
            txtTspPort.Text = _localSettings.TspPort.ToString();
            txtVMixPort.Text = _localSettings.VMixPort.ToString();
            txtTspPath.Text = _localSettings.TspPath ?? TspExe ?? "";
        }

        /// <summary>Leer = selbst suchen.</summary>
        private void SetTspPath(string path)
        {
            path = path.Trim().Trim('"');
            if (path == (_localSettings.TspPath ?? TspExe ?? "")) return;   // unveraendert: ein gefundener Pfad wird nicht festgeschrieben
            _localSettings.TspPath = path.Length == 0 ? null : path;
            _localSettingsManager.SaveSettings(_localSettings);
            ShowPorts();
            CheckTools();
        }

        private void BrowseTsp()
        {
            using (var dlg = new OpenFileDialog { Title = "tsp.exe (TSDuck)", Filter = "Programs (*.exe)|*.exe", FileName = txtTspPath.Text })
                if (dlg.ShowDialog(this) == DialogResult.OK) SetTspPath(dlg.FileName);
        }

        /// <summary>Ports uebernehmen; Unsinn wird durch den bisherigen Wert ersetzt. EIT-Relais und tsp lauschen: ihre Ports
        /// duerfen sich nicht gleichen und nicht der von "Local IP" oder "Receiver IP" sein (sonst Schleife bzw. belegt).</summary>
        private void OnPortsChanged()
        {
            int Read(TextBox box, int old) => int.TryParse(box.Text.Trim(), out int p) && p > 0 && p < 65536 ? p : old;
            var taken = new[] { PortOf(Local_IP), PortOf(ReceiverIp) };
            int eit = Read(txtEitPort, _localSettings.EitPort), tsp = Read(txtTspPort, _localSettings.TspPort);
            if (taken.Contains(eit) || taken.Contains(tsp) || eit == tsp)
            {
                eit = _localSettings.EitPort;
                tsp = _localSettings.TspPort;
                MessageBox.Show(this, "The ports for the EIT relay and AV1 tsp must differ from each other and from \"Local IP\" and \"Receiver IP\".", "Local ports", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            _localSettings.EitPort = eit;
            _localSettings.TspPort = tsp;
            _localSettings.VMixPort = Read(txtVMixPort, _localSettings.VMixPort);
            ShowPorts();
            _localSettingsManager.SaveSettings(_localSettings);
        }

        private static int PortOf(string address) => int.TryParse(address.Substring(address.LastIndexOf(':') + 1), out int p) ? p : -1;

        // ---- Geraeteliste (Tab Control, Gruppe "Device") ----

        private DeviceEntry CurrentDevice()
        {
            return _cmbDevice == null ? null : _cmbDevice.SelectedItem as DeviceEntry;
        }

        /// <summary>Beim Start: Liste aus den lokalen Settings laden (alte MqttHost/PlutoIp-Werte werden migriert),
        /// das aktive Geraet auswaehlen und anwenden.</summary>
        private void LoadDevices()
        {
            if (_localSettings.Devices == null) _localSettings.Devices = new List<DeviceEntry>();
            if (_localSettings.Devices.Count == 0)
            {
                string host = string.IsNullOrWhiteSpace(_localSettings.MqttHost) ? TezukaMqtt.DefaultHost : _localSettings.MqttHost.Trim();
                string input = string.IsNullOrWhiteSpace(_localSettings.PlutoIp) ? host + ":5004" : _localSettings.PlutoIp.Trim();
                _localSettings.Devices.Add(new DeviceEntry { Name = "Tezuka", MqttHost = host, InputIp = input });
            }
            _loadingDevice = true;
            _cmbDevice.Items.Clear();
            foreach (var d in _localSettings.Devices) _cmbDevice.Items.Add(d);
            var active = _localSettings.Devices.Find(d => d.Name == _localSettings.ActiveDevice) ?? _localSettings.Devices[0];
            _cmbDevice.SelectedItem = active;
            _deviceSelectedIndex = _cmbDevice.SelectedIndex;
            _loadingDevice = false;
            ApplyDevice(active, save: false);
        }

        /// <summary>Schaltet MQTT-Broker, TS-Ziel und Anzeige auf das Geraet um.</summary>
        private void ApplyDevice(DeviceEntry d, bool save)
        {
            CancelPttWait("Geraet geaendert");
            UpdateRxOnlyHosts();   // vor dem Umschalten: ab der ersten Meldung gesperrt
            TezukaMqtt.SetHost(d.MqttHost, d.MqttPort);
            Pluto_IP = d.InputIp;
            _localSettings.ActiveDevice = d.Name;
            txtDeviceName.Text = d.Name;
            txtMqttHost.Text = d.MqttHost;
            txtMqttPort.Text = d.MqttPort.ToString();
            txtPlutoIp.Text = d.InputIp;
            ShowRxOnly(d);
            ShowDrvSettings(d);
            ApplyDeviceDrv();
            UpdateLocInfo();
            if (save) _localSettingsManager.SaveSettings(_localSettings);
            Log.Information("Geraet: {Name} (MQTT {Host}, Stream {Input}{Rx})", d.Name, d.MqttHost, d.InputIp, d.RxOnly ? ", RX only" : "");
        }

        private int _deviceSelectedIndex = -1;

        private void OnDeviceSelected()
        {
            if (_loadingDevice) return;
            var d = CurrentDevice();
            if (d == null) return;
            // Waehrend On Air nicht umschalten: PTT/Telemetrie gehoeren sonst zu einer anderen Box.
            if (_pttOn)
            {
                MessageBox.Show(this, "The device cannot be changed while transmitting (switch PTT off).", "Device", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _loadingDevice = true;
                _cmbDevice.SelectedIndex = _deviceSelectedIndex >= 0 ? _deviceSelectedIndex : 0;
                _loadingDevice = false;
                return;
            }
            _deviceSelectedIndex = _cmbDevice.SelectedIndex;
            Log.Information("Geraet gewechselt: {Old} -> {New}", _localSettings.ActiveDevice, d.Name);
            ApplyDevice(d, save: true);
        }

        private static string HostOf(string address)
        {
            int colon = (address ?? "").LastIndexOf(':');
            return colon < 0 ? address : address.Substring(0, colon);
        }

        private void UpdateRxOnlyHosts()
        {
            TezukaMqtt.SetRxOnlyHosts(_localSettings.Devices.Where(x => x.RxOnly).SelectMany(x => new[] { x.MqttHost, HostOf(x.InputIp) }));
        }

        /// <summary>Haekchen im Tab Control und Geraetename unter der PTT-Taste (orange = RX only).</summary>
        private void ShowRxOnly(DeviceEntry d)
        {
            if (_chkRxOnly != null)
            {
                _loadingDevice = true;
                _chkRxOnly.Checked = d.RxOnly;
                _chkStationControl.Checked = d.StationControl;
                _loadingDevice = false;
            }
            if (_lblTxDevice != null)
            {
                _lblTxDevice.Text = d.RxOnly ? "RX only!" : d.Name;
                _lblTxDevice.ForeColor = d.RxOnly ? Color.Orange : Color.White;
            }
            UpdatePttGate();
        }

        private void OnStationControlChanged()
        {
            var d = CurrentDevice();
            if (_loadingDevice || d == null) return;
            d.StationControl = _chkStationControl.Checked;
            Log.Information("Geraet {Name}: StationControl = {Value}", d.Name, d.StationControl);
            _localSettingsManager.SaveSettings(_localSettings);
        }

        private void OnRxOnlyChanged()
        {
            var d = CurrentDevice();
            if (_loadingDevice || d == null) return;
            // nicht mitten in der Aussendung sperren, sonst kaeme auch das Abschalten nicht mehr an
            if (_pttOn || (_engineProcess != null && System.Diagnostics.Process.GetProcessesByName(_engineProcess).Length > 0))
            {
                MessageBox.Show(this, "Stop PTT and the encoder first.", "Device", MessageBoxButtons.OK, MessageBoxIcon.Information);
                ShowRxOnly(d);
                return;
            }
            d.RxOnly = _chkRxOnly.Checked;
            Log.Information("Geraet {Name}: RX only = {Value}", d.Name, d.RxOnly);
            OnDeviceFieldsChanged();   // Liste neu beschriften, speichern, anwenden
        }

        /// <summary>Name/MQTT Host/Input IP des gewaehlten Geraets uebernehmen; leere Eingabe = bisheriger Wert.</summary>
        private void OnDeviceFieldsChanged()
        {
            var d = CurrentDevice();
            if (d == null) return;
            string n = txtDeviceName.Text.Trim(), m = txtMqttHost.Text.Trim(), p = txtPlutoIp.Text.Trim();
            if (n.Length > 0 && !_localSettings.Devices.Exists(x => x != d && x.Name == n)) d.Name = n;
            if (m.Length > 0) d.MqttHost = m;
            if (p.Length > 0) d.InputIp = p;
            // Waehrend On Air bleibt der Broker, auch sein Port
            if (!_pttOn && int.TryParse(txtMqttPort.Text.Trim(), out int mqttPort) && mqttPort > 0 && mqttPort < 65536) d.MqttPort = mqttPort;
            _loadingDevice = true;
            int idx = _cmbDevice.SelectedIndex;
            _cmbDevice.Items[idx] = d;   // Anzeigename neu zeichnen
            _cmbDevice.SelectedIndex = idx;
            _loadingDevice = false;
            if (_pttOn && d.MqttHost != TezukaMqtt.Host)
            {
                // Waehrend On Air nicht den Broker wechseln - alten Wert wiederherstellen.
                d.MqttHost = TezukaMqtt.Host;
            }
            ApplyDevice(d, save: true);
        }

        private async void ScanDevices(Button button)
        {
            button.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                // auch die Adressen der bekannten Geraete (koennen hinter einem Router liegen)
                var hosts = DeviceScan.LocalHosts().Concat(_localSettings.Devices.Select(d => d.MqttHost)).ToList();
                var found = await DeviceScan.ScanAsync(hosts);
                if (IsDisposed) return;
                Cursor = Cursors.Default;
                MessageBox.Show(this, AddFoundDevices(found), "Device scan", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Geraetesuche fehlgeschlagen");
                MessageBox.Show(this, "The scan failed: " + ex.Message, "Device scan", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                button.Enabled = true;
            }
        }

        /// <summary>Neue Geraete an die Liste haengen (Name = Hostname, sonst Modell); vorhandene und die Auswahl bleiben.
        /// Rueckgabe: Text fuer den Anwender.</summary>
        private string AddFoundDevices(List<FoundDevice> found)
        {
            if (found.Count == 0)
                return "No device found.\n\nThe device must be switched on and in the same network (or connected by USB).";
            var lines = new List<string>();
            foreach (var f in found)
            {
                var known = _localSettings.Devices.FirstOrDefault(d => string.Equals(d.MqttHost, f.Ip, StringComparison.OrdinalIgnoreCase)
                    || (f.HostName.Length > 0 && string.Equals(d.MqttHost, f.HostName + ".local", StringComparison.OrdinalIgnoreCase)));
                string state;
                if (known != null) state = "already in the list as \"" + known.Name + "\"";
                else if (!f.Mqtt) state = "not added: no MQTT broker (needs the Tezuka or F5OEO firmware)";
                else
                {
                    string wanted = f.HostName.Length > 0 ? f.HostName : f.Model, name = wanted;
                    for (int i = 2; _localSettings.Devices.Exists(x => x.Name == name); i++) name = wanted + " " + i;
                    var device = new DeviceEntry { Name = name, MqttHost = f.Ip, InputIp = f.Ip + ":5004" };
                    _localSettings.Devices.Add(device);
                    _loadingDevice = true;
                    _cmbDevice.Items.Add(device);
                    _loadingDevice = false;
                    state = "added as \"" + name + "\"";
                }
                lines.Add(f.Ip + "   " + f.Model + "\n    " + state);
                Log.Information("Geraetesuche: {Ip} {Model} ({Host}), {State}", f.Ip, f.Model, f.HostName, state);
            }
            _localSettingsManager.SaveSettings(_localSettings);
            return string.Join("\n", lines);
        }

        private void NewDevice()
        {
            var cur = CurrentDevice();
            int i = 2;
            while (_localSettings.Devices.Exists(x => x.Name == "Device " + i)) i++;
            var d = new DeviceEntry { Name = "Device " + i, MqttHost = cur != null ? cur.MqttHost : TezukaMqtt.DefaultHost, InputIp = cur != null ? cur.InputIp : TezukaMqtt.DefaultHost + ":5004", MqttPort = cur != null ? cur.MqttPort : TezukaMqtt.DefaultPort };
            _localSettings.Devices.Add(d);
            _loadingDevice = true;
            _cmbDevice.Items.Add(d);
            _loadingDevice = false;
            _cmbDevice.SelectedItem = d;   // loest OnDeviceSelected aus
            txtDeviceName.Focus();
            txtDeviceName.SelectAll();
        }

        private void DeleteDevice()
        {
            var d = CurrentDevice();
            if (d == null || _localSettings.Devices.Count <= 1) return;
            if (MessageBox.Show(this, "Remove device \"" + d.Name + "\" from the list?", "Device", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _localSettings.Devices.Remove(d);
            _loadingDevice = true;
            _cmbDevice.Items.Remove(d);
            _loadingDevice = false;
            _cmbDevice.SelectedIndex = 0;  // loest OnDeviceSelected aus
        }

        private string SelectedVideoName()
        {
            var d = _cmbVideoDev == null ? null : _cmbVideoDev.SelectedItem as DshowDevice;
            return d != null ? d.Name : _localSettings.VideoDevice;
        }

        private string SelectedAudioValue()
        {
            var d = _cmbAudioDev == null ? null : _cmbAudioDev.SelectedItem as DshowDevice;
            if (d != null && (d.Alt != null || d.Name != _localSettings.AudioDevice)) return d.Alt ?? d.Name;
            return _localSettings.AudioDeviceAlt ?? _localSettings.AudioDevice;   // solange noch nicht gesucht wurde
        }

        private void OnInputDeviceChanged()
        {
            if (_populatingDevices) return;
            var v = _cmbVideoDev.SelectedItem as DshowDevice;
            var a = _cmbAudioDev.SelectedItem as DshowDevice;
            if (v != null) _localSettings.VideoDevice = v.Name;
            if (a != null)
            {
                _localSettings.AudioDeviceAlt = a.Alt ?? (a.Name == _localSettings.AudioDevice ? _localSettings.AudioDeviceAlt : null);
                _localSettings.AudioDevice = a.Name;
            }
            _localSettingsManager.SaveSettings(_localSettings);
            Log.Information("Eingabegeraete: Video='{V}', Audio='{A}'", _localSettings.VideoDevice, _localSettings.AudioDevice);
        }

        /// <summary>Fuellt die Geraete-Dropdowns. scanned = null: nur Vorgaben (vMix, OBS) + gespeicherte Auswahl.</summary>
        private void PopulateInputDevices(List<(DshowDevice dev, bool isVideo)> scanned)
        {
            if (_cmbVideoDev == null || _cmbAudioDev == null) return;
            _populatingDevices = true;
            try
            {
                var vids = new List<DshowDevice> { new DshowDevice { Name = "vMix Video" }, new DshowDevice { Name = "OBS Virtual Camera" } };
                var auds = new List<DshowDevice>();
                var test = new DshowDevice { Name = TestSignal.Name };   // von ffmpeg erzeugt, kein Geraet
                if (scanned != null)
                    foreach (var s in scanned)
                    {
                        var list = s.isVideo ? vids : auds;
                        var ex = list.FirstOrDefault(d => d.Name == s.dev.Name);
                        if (ex == null) list.Add(s.dev);
                        else if (ex.Alt == null) ex.Alt = s.dev.Alt;
                    }
                vids.Add(test);
                auds.Add(test);
                foreach (var pair in new[] { (_cmbVideoDev, vids, _localSettings.VideoDevice), (_cmbAudioDev, auds, _localSettings.AudioDevice) })
                {
                    if (pair.Item3 != null && !pair.Item2.Any(d => d.Name == pair.Item3))
                        pair.Item2.Add(new DshowDevice { Name = pair.Item3 });
                    pair.Item1.Items.Clear();
                    pair.Item1.Items.AddRange(pair.Item2.ToArray());
                    pair.Item1.SelectedIndex = pair.Item2.Count == 0 ? -1 : Math.Max(0, pair.Item2.FindIndex(d => d.Name == pair.Item3));
                }

                // den Alternativnamen der Auswahl merken (Suche beim Start)
                var audio = auds.FirstOrDefault(d => d.Name == _localSettings.AudioDevice);
                if (scanned != null && audio?.Alt != null && audio.Alt != _localSettings.AudioDeviceAlt)
                {
                    _localSettings.AudioDeviceAlt = audio.Alt;
                    _localSettingsManager.SaveSettings(_localSettings);
                }
            }
            finally { _populatingDevices = false; }
        }

        /// <summary>Liest die DirectShow-Geraete per "ffmpeg -list_devices true -f dshow -i dummy" (Ausgabe auf stderr).</summary>
        private async Task ScanInputDevicesAsync()
        {
            try
            {
                var found = await Task.Run(() =>
                {
                    var res = new List<(DshowDevice, bool)>();
                    using (var p = new Process())
                    {
                        p.StartInfo.FileName = _localSettings.Engines["ffmpeg"];
                        p.StartInfo.Arguments = "-hide_banner -list_devices true -f dshow -i dummy";
                        p.StartInfo.UseShellExecute = false;
                        p.StartInfo.RedirectStandardError = true;
                        p.StartInfo.CreateNoWindow = true;
                        p.Start();
                        string err = p.StandardError.ReadToEnd();
                        p.WaitForExit(5000);
                        DshowDevice cur = null;
                        foreach (var line in err.Split('\n'))
                        {
                            var m = System.Text.RegularExpressions.Regex.Match(line, "\"(.+)\" \\((video|audio)\\)");
                            if (m.Success) { cur = new DshowDevice { Name = m.Groups[1].Value }; res.Add((cur, m.Groups[2].Value == "video")); continue; }
                            var a = System.Text.RegularExpressions.Regex.Match(line, "Alternative name \"(.+)\"");
                            if (a.Success && cur != null) cur.Alt = a.Groups[1].Value;
                        }
                    }
                    return res;
                });
                if (found.Count > 0) PopulateInputDevices(found);
            }
            catch (Exception ex) { Log.Warning(ex, "DirectShow-Geraete konnten nicht gelesen werden"); }
        }
    }
}
