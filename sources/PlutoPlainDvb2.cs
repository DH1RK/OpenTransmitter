using Serilog;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace DH1RK
{
    /// <summary>Tab "Control" beim PlutoDVB2: Netzwerk, MAC, DNS und Oszillator-Korrektur meldet er nicht per MQTT.
    /// Sein Dateiserver (Port 7681) zeigt sie; sie werden nur gelesen und schreibgeschuetzt angezeigt.</summary>
    public partial class PlutoForm
    {
        private sealed class PlainDvb2Settings
        {
            public readonly Dictionary<string, string> Config = new Dictionary<string, string>();
            public string UsbMac = "", EthMac = "", Dns = "";
            public long? XoHz;
        }

        private bool _plainReadBusy;
        private DateTime _plainReadAt = DateTime.MinValue;
        private string _plainReadHost;
        private long? _plainXoHz;

        /// <summary>Vom Sekundentakt ueber UpdateDeviceCapabilities() aufgerufen; gelesen wird nur, solange der Tab offen ist.</summary>
        private async void PollPlainDvb2Settings()
        {
            string host = TezukaMqtt.Host;
            if (host != _plainReadHost)
            {
                _plainReadHost = host;
                _plainReadAt = DateTime.MinValue;
                ShowPlainDvb2Settings(new PlainDvb2Settings());   // nichts vom vorigen Geraet stehen lassen
            }
            if (_plainReadBusy || tabControlMain.SelectedTab != tabPageControl) return;
            if ((DateTime.UtcNow - _plainReadAt).TotalSeconds < 5) return;
            _plainReadBusy = true;
            try
            {
                var settings = await Task.Run(() => ReadPlainDvb2Settings(host));
                if (!IsDisposed && TezukaMqtt.IsPlainDvb2 && host == TezukaMqtt.Host) ShowPlainDvb2Settings(settings);
            }
            catch (Exception ex) { Log.Debug(ex, "Einstellungen (PlutoDVB2) nicht lesbar"); }
            finally
            {
                _plainReadAt = DateTime.UtcNow;
                _plainReadBusy = false;
            }
        }

        private static PlainDvb2Settings ReadPlainDvb2Settings(string host)
        {
            var result = new PlainDvb2Settings();
            string TryGet(string path)
            {
                try { return HttpGetSysfs(host, path); }
                catch (System.IO.IOException) { return ""; }   // Datei fehlt (z. B. eth0 ohne Netzwerkadapter)
            }

            // config.txt erzeugt die Box beim Start aus den U-Boot-Variablen; die Namen sind dieselben wie beim Tezuka.
            // Das WLAN-Passwort steht dort im Klartext und wird nicht uebernommen.
            foreach (var line in HttpGetSysfs(host, "/opt/config.txt").Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                string key = line.Substring(0, eq).Trim();
                if (key != "pwd_wlan") result.Config[key] = line.Substring(eq + 1).Trim();
            }
            result.UsbMac = TryGet("/sys/class/net/usb0/address");
            result.EthMac = TryGet("/sys/class/net/eth0/address");
            result.Dns = string.Join(", ", TryGet("/etc/resolv.conf").Split('\n')
                .Select(l => l.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                .Where(p => p.Length > 1 && p[0] == "nameserver").Select(p => p[1]));

            // der Ist-Wert des Oszillators (nicht der beim Start gespeicherte aus config.txt)
            const string phy = "/sys/bus/iio/devices/iio:device0/";
            if (TryGet(phy + "name") == "ad9361-phy" &&
                long.TryParse(TryGet(phy + "xo_correction"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long hz))
                result.XoHz = hz;
            return result;
        }

        private void ShowPlainDvb2Settings(PlainDvb2Settings settings)
        {
            foreach (var field in NetworkFields)
            {
                string value = settings.Config.TryGetValue(field.env, out var v) ? v : "";
                _netBoxes[field.env].Text = _netSynced[field.env] = value;
            }
            UpdateNetworkDirty();
            _netInfo["usb0/mac"] = settings.UsbMac;
            _netInfo["eth0/mac"] = settings.EthMac;
            _netInfo["dns"] = settings.Dns;
            UpdateNetworkInfo();

            _plainXoHz = settings.XoHz;
            int tenth = settings.XoHz.HasValue ? (int)Math.Round((settings.XoHz.Value - XoBaseHz) / (XoBaseHz / 1e6) * 10) : 0;
            _applyingDevicePpm = true;   // nichts an die Box zurueckschicken
            try { tbFreqCorrection.Value = Math.Max(tbFreqCorrection.Minimum, Math.Min(tbFreqCorrection.Maximum, tenth)); }
            finally { _applyingDevicePpm = false; }
            lblFreqCorrectionValue.Text = settings.XoHz.HasValue ? FormatPpm(tbFreqCorrection.Value) : "-";
            UpdateXoDeviation();
        }
    }
}
