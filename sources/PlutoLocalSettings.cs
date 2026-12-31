using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Serilog;

using System.Linq;
namespace DH1RK
{
    /// <summary>
    /// Generischer JSON-Settings-Speicher, 1:1 aus D:\repos\open_tuner\Utilities\SettingsManager.cs
    /// uebernommen (gleiche Konvention: "&lt;exe-Verzeichnis&gt;\settings\&lt;name&gt;.json", Newtonsoft.Json) -
    /// siehe [[project-datv-pluto-integration]]: open_tuner ist die Referenz, wenn dieses Projekt noch
    /// keinen eigenen Ansatz fuer etwas hat (hier: lokale, nicht auf den Pluto bezogene App-Einstellungen).
    /// </summary>
    public class SettingsManager<T>
    {
        private readonly string _settingsName;
        private readonly string _filenameBase;

        public SettingsManager(string settingsGroupName)
        {
            _settingsName = settingsGroupName;

            string dir = UserData.Settings;
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            _filenameBase = Path.Combine(dir, _settingsName + ".json");
        }

        public T LoadSettings(T defaultSettings)
        {
            if (!File.Exists(_filenameBase))
            {
                Log.Information("Settings file {Name}.json existiert nicht, lege neue mit Defaults an", _settingsName);
                SaveSettings(defaultSettings);
                return defaultSettings;
            }

            try
            {
                string json = File.ReadAllText(_filenameBase);
                var settings = JsonConvert.DeserializeObject<T>(json);
                return (object)settings != null ? settings : defaultSettings;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "SettingsManager.LoadSettings: {Name}.json fehlerhaft - Defaults werden verwendet", _settingsName);
                return defaultSettings;
            }
        }

        public bool SaveSettings(T settings)
        {
            try
            {
                string json = JsonConvert.SerializeObject(settings, Formatting.Indented);
                File.WriteAllText(_filenameBase, json);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "SettingsManager.SaveSettings: {Name}.json konnte nicht gespeichert werden", _settingsName);
                return false;
            }
        }
    }

    /// <summary>
    /// Lokale, rechnerspezifische App-Einstellungen (NICHT auf dem Pluto gespeichert) - Callsign/
    /// Provider Name als Startwerte fuer den Control-Tab, die Frequenz-Korrektur (Live-Regler, siehe
    /// PlutoForm.PublishTunedFreqLiveAsync()), und die zuletzt geschlossene Fensterposition.
    /// </summary>
    public class PlutoLocalSettings
    {
        public string Callsign = "";
        /// <summary>So viele Prozessorkerne bleiben fuer den Rest des PCs frei; den Rest bekommt der Software-Encoder.</summary>
        public int CoresFree = 2;
        /// <summary>Zuletzt von einem Tezuka gemeldet; wird bei Geraeten ohne diese Angaben (PlutoDVB2) angezeigt.</summary>
        public string LastOperatorName = "", LastLocator = "";
        public string ProvName = "";
        public int FrequencyCorrectionKHz = 0;

        /// <summary>DirectShow-Eingabegeraete fuer ffmpeg (Tab "Control", Gruppe "Advanced"), Anzeigename.</summary>
        /// <summary>UDP-Ziele von ffmpeg (host:port); null/leer = Standard aus PlutoForm.</summary>
        public string PlutoIp = null;
        public string LocalIp = null;
        public string ReceiverIp = null;
        /// <summary>Ports auf diesem PC: EIT-Relais, AV1-Umweg zu tsp, Web-API von vMix (Tab Control).</summary>
        public int EitPort = 18310, TspPort = 18300, VMixPort = 8088;
        /// <summary>Used while the BATC server delivers no spectrum (#29), empty: none. Default: OpenReceiver on this PC.</summary>
        public string SpectrumFallbackUrl = "ws://127.0.0.1:8096/wb/fft";
        /// <summary>Button on "Reception Spectrum": "Auto", "BATC" or "Fallback" (#29).</summary>
        public string SpectrumSource = "Auto";
        /// <summary>Nur noch zur Migration alter Settings (MqttHost/PlutoIp) in die Geraeteliste.</summary>
        public string MqttHost = null;

        /// <summary>Bekannte Tezuka-/LibreSDR-Geraete (Tab Control, Gruppe "Device"); leer = wird beim Laden angelegt.</summary>
        public System.Collections.Generic.List<DeviceEntry> Devices = new System.Collections.Generic.List<DeviceEntry>();
        public string ActiveDevice = null;
        /// <summary>Encoder-Programme (Name -> exe), die eine Kommando-Vorlage als "Engine" nennt.</summary>
        public System.Collections.Generic.SortedDictionary<string, string> Engines = new System.Collections.Generic.SortedDictionary<string, string>
        {
            ["ffmpeg"] = ProgramFinder.Find("ffmpeg.exe", @"ffmpeg\bin", @"%ProgramW6432%\ffmpeg\bin", @"C:\ffmpeg\bin") ?? "ffmpeg.exe",
        };
        /// <summary>TSDuck (tsp.exe), nur fuer AV1; null = suchen (ProgramFinder).</summary>
        public string TspPath = null;
        /// <summary>Encoder-Hardware je Codec ("SW", "NVIDIA", "AMD", "Intel"), siehe EncoderHardware.</summary>
        public Dictionary<string, string> Hardware = new Dictionary<string, string>();
        /// <summary>Beyond Compare (BCompare.exe) fuer "Compare", optional; null = suchen (ProgramFinder).</summary>
        public string BeyondComparePath = null;
        /// <summary>Titel der eingeklappten Gruppen.</summary>
        public System.Collections.Generic.List<string> FoldedGroups = new System.Collections.Generic.List<string>();
        /// <summary>Die Profil-Buttons als "<Modulation>|<SR>"; null = die mitgelieferten.</summary>
        public System.Collections.Generic.List<string> ProfileButtons = null;
        /// <summary>Feld je Profil-Button ("<Modulation>|<SR>") im Raster der Gruppe "Profile".</summary>
        public Dictionary<string, int> ProfileCells = new Dictionary<string, int>();
        /// <summary>Die Profil-Buttons je Encoder ("H264", "HEVC", "VVC", "AV1") als "<Modulation>|<SR>"; jeder Encoder hat 4 x 7 Plaetze.
        /// Fehlt ein Encoder, startet er mit der frueheren gemeinsamen Liste (ProfileButtons).</summary>
        public Dictionary<string, System.Collections.Generic.List<string>> ProfileButtonsByEncoder = new Dictionary<string, System.Collections.Generic.List<string>>();
        /// <summary>Feld je Profil-Button und Encoder.</summary>
        public Dictionary<string, Dictionary<string, int>> ProfileCellsByEncoder = new Dictionary<string, Dictionary<string, int>>();
        /// <summary>Spaltenzahl des Rasters, zu dem ProfileCells gehoert.</summary>
        public int ProfileGridColumns = 0;
        /// <summary>Lage des Tezuka-Fensters {X, Y, Breite, Hoehe}, beim Schliessen gemerkt; null = Edge entscheidet.</summary>
        public int[] TezukaWindow = null;
        public string VideoDevice = null;
        public string AudioDevice = null;
        /// <summary>DirectShow-Alternativname dazu: geht an ffmpeg, weil Anzeigenamen mit Doppelpunkt nicht gehen.</summary>
        public string AudioDeviceAlt = null;

        /// <summary>Zuletzt ausdruecklich gewaehlter Kanal je Symbolrate (Schluessel = SR, z.B. "500") -
        /// wird nach einem Neustart fuer diese SR wiederhergestellt, siehe PlutoForm.PushToPluto().</summary>
        public System.Collections.Generic.Dictionary<string, LastChannelInfo> LastChannelBySr = new System.Collections.Generic.Dictionary<string, LastChannelInfo>();

        /// <summary>Gruppe "EIT" (Tab Programs): Text zum Bild, erste Zeile = Titel.</summary>
        public string EitText = "";
        public string EitTime = "";   // Uhrzeit, zu der er mit "Update" gesendet wurde
        public bool EitEnabled = true;   // aus = der Encoder sendet direkt an das Ziel, ohne das Relais in OT

        /// <summary>null = noch nie gespeichert -&gt; Form nutzt weiterhin StartPosition.CenterScreen.</summary>
        public int? WindowX = null;
        public int? WindowY = null;

        /// <summary>Kompaktansicht: zuletzt aktiv, "On Top" und Lage {X, Y, Breite, Hoehe des Inhalts}.</summary>
        public bool CompactView = false;
        public bool CompactOnTop = false;
        public int[] CompactWindow = null;
        /// <summary>Namen der bis zu drei Player (Gruppe "Player") in der Kompaktansicht; null = MPV, VLC, FFPL.</summary>
        public string[] CompactPlayers = null;
        /// <summary>DJ-Konsole Numark DJ2GO2 Touch fuer PTT und DRV (#22).</summary>
        public bool DjConsole = false;
        /// <summary>Zuletzt gewaehlter Encoder ("H264", "HEVC", "VVC", "AV1"); die Hardware dazu steht in Hardware.</summary>
        public string LastEncoder = null;
    }

    /// <summary>Sucht ein Programm: neben der App, in den ueblichen Ordnern, dann im PATH; null = nicht gefunden.</summary>
    public static class ProgramFinder
    {
        public static string Find(string exe, params string[] folders)
        {
            var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';');
            foreach (var folder in new[] { "." }.Concat(folders).Concat(path))
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(folder)) continue;
                    var file = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Environment.ExpandEnvironmentVariables(folder.Trim()), exe);
                    if (System.IO.File.Exists(file)) return System.IO.Path.GetFullPath(file);
                }
                catch (ArgumentException) { }   // ungueltiger Eintrag im PATH
            }
            return null;
        }
    }

    /// <summary>Ein Zielgeraet: Name (Anzeige), MqttHost (Broker = Box-IP, Steuerung/Telemetrie/Weboberflaeche),
    /// InputIp (UDP-Ziel "host:port" des TS-Streams).</summary>
    public class DeviceEntry
    {
        public string Name;
        public string MqttHost;
        public string InputIp;
        public int MqttPort = 1883;
        /// <summary>Nur Empfaenger: die App sendet ihm nichts (kein Profil, Pegel, PTT, Stream).</summary>
        public bool RxOnly;
        /// <summary>StationControl darf MOX dem tx/mute dieses Geraets folgen lassen. OpenTransmitter speichert das nur;
        /// ausgewertet wird es von StationControl, das diese Datei liest.</summary>
        public bool StationControl;
        /// <summary>Kommt auf den DRV jedes Profils (dB), siehe PlutoDrvDelta.cs.</summary>
        public decimal DrvDelta;
        /// <summary>Hoechster DRV, den ein Profil einstellt (dBm); 0 = keine Grenze.</summary>
        public decimal DrvMax;
        public override string ToString() { return RxOnly ? Name + "  (RX only)" : Name; }
    }

    /// <summary>Kanalwahl aus dem Reception-Spectrum (Spiegel von PlutoChannelSelection, die intern ist).
    /// ComboValue = null bedeutet Freihand-Klick.</summary>
    public class LastChannelInfo
    {
        public string ComboValue;
        public double UplinkMHz;
        public double DownlinkMHz;
        public double FineTuneKHz;
        public string ChannelLabel;
    }
}
