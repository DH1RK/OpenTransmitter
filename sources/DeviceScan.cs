using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace DH1RK
{
    /// <summary>Ein im Netz gefundenes SDR (Pluto, LibreSDR, PlutoSky ...).</summary>
    public class FoundDevice
    {
        public string Ip, HostName, Model, Serial;
        public bool Mqtt;   // Broker auf Port 1883: ohne ihn kann die App das Geraet nicht steuern
    }

    /// <summary>Sucht SDRs ueber den iiod-Dienst (Port 30431, derselbe, den libiio benutzt) in den lokalen Netzen.
    /// Nur lesend: "PRINT" liefert die Beschreibung des Geraets als XML. Keine libiio-DLL noetig.</summary>
    public static class DeviceScan
    {
        private const int IiodPort = 30431, MqttPort = 1883;

        /// <summary>Alle Adressen der lokalen IPv4-Netze, je Netz hoechstens die 254 um die eigene Adresse (/24).</summary>
        public static List<string> LocalHosts()
        {
            var hosts = new HashSet<string>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var a in nic.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] ip = a.Address.GetAddressBytes(), mask = a.IPv4Mask?.GetAddressBytes();
                    if (mask == null || ip[0] == 127 || (ip[0] == 169 && ip[1] == 254)) continue;
                    int first = mask[3] == 0 || mask[2] != 255 ? 1 : (ip[3] & mask[3]) + 1;
                    int last = mask[3] == 0 || mask[2] != 255 ? 254 : (ip[3] | (byte)~mask[3]) - 1;
                    for (int i = first; i <= last; i++)
                        if (i != ip[3]) hosts.Add(ip[0] + "." + ip[1] + "." + ip[2] + "." + i);
                }
            }
            return hosts.ToList();
        }

        public static async Task<List<FoundDevice>> ScanAsync(IEnumerable<string> hosts)
        {
            var found = await Task.WhenAll(hosts.Distinct().Select(ProbeAsync).ToList()).ConfigureAwait(false);
            // ein Geraet mit mehreren Anschluessen (Ethernet und USB) nur einmal
            return found.Where(f => f != null)
                .GroupBy(f => string.IsNullOrEmpty(f.Serial) ? f.Ip : f.Serial)
                .Select(g => g.OrderBy(f => f.Mqtt ? 0 : 1).First())
                .OrderBy(f => f.Ip).ToList();
        }

        private static async Task<bool> ConnectAsync(TcpClient client, string host, int port, int timeoutMs)
        {
            var connect = client.ConnectAsync(host, port);
            if (await Task.WhenAny(connect, Task.Delay(timeoutMs)).ConfigureAwait(false) != connect)
            {
                _ = connect.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return false;
            }
            await connect.ConfigureAwait(false);
            return true;
        }

        private static async Task<FoundDevice> ProbeAsync(string host)
        {
            try
            {
                FoundDevice device;
                using (var client = new TcpClient(AddressFamily.InterNetwork))
                {
                    if (!await ConnectAsync(client, host, IiodPort, 1000).ConfigureAwait(false)) return null;
                    var read = ReadDescriptionAsync(client.GetStream());
                    if (await Task.WhenAny(read, Task.Delay(3000)).ConfigureAwait(false) != read) return null;
                    device = Parse(await read.ConfigureAwait(false));
                }
                if (device == null) return null;
                device.Ip = host;
                using (var mqtt = new TcpClient(AddressFamily.InterNetwork))
                {
                    try { device.Mqtt = await ConnectAsync(mqtt, host, MqttPort, 1000).ConfigureAwait(false); }
                    catch (SocketException) { }
                }
                return device;
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException || ex is ObjectDisposedException || ex is XmlException)
            {
                return null;
            }
        }

        /// <summary>Antwort auf "PRINT": erste Zeile die Laenge, dann das XML.</summary>
        private static async Task<string> ReadDescriptionAsync(NetworkStream stream)
        {
            var command = Encoding.ASCII.GetBytes("PRINT\r\n");
            await stream.WriteAsync(command, 0, command.Length).ConfigureAwait(false);
            var one = new byte[1];
            var line = new StringBuilder();
            while (line.Length < 16 && await stream.ReadAsync(one, 0, 1).ConfigureAwait(false) == 1 && one[0] != '\n')
                line.Append((char)one[0]);
            if (!int.TryParse(line.ToString().Trim(), out int length) || length <= 0 || length > 4 * 1024 * 1024) return null;
            var data = new byte[length];
            int have = 0, n;
            while (have < length && (n = await stream.ReadAsync(data, have, length - have).ConfigureAwait(false)) > 0) have += n;
            return have < length ? null : Encoding.UTF8.GetString(data);
        }

        public static FoundDevice Parse(string xml)
        {
            if (xml == null) return null;
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(xml);
            var root = doc.DocumentElement;
            if (root == null || root.Name != "context") return null;
            string Attribute(string name) => root.SelectNodes("context-attribute").Cast<XmlElement>()
                .FirstOrDefault(e => e.GetAttribute("name") == name)?.GetAttribute("value");
            // "Linux <hostname> <kernel> ..."
            var words = root.GetAttribute("description").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return new FoundDevice
            {
                HostName = words.Length > 1 && words[0] == "Linux" && words[1] != "(none)" ? words[1] : "",
                Model = Attribute("hw_model") ?? "SDR",
                Serial = Attribute("hw_serial") ?? "",
            };
        }
    }
}
