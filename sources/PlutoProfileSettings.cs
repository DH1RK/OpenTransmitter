using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Serilog;

namespace DH1RK
{
    /// <summary>Alle Werte eines Sendeprofils fuer EINEN Encoder (Gruppe "Einstellungen" im Tab "Profile"),
    /// gespeichert in einer eigenen Datei. Die Symbolrate steht im Dateikopf ("Button"), siehe
    /// <see cref="PlutoProfileSettings"/>.</summary>
    public class ProfileValues
    {
        /// <summary>Modulation + FEC dieses Profils (z.B. "QPSK 5/6") - aenderbar, z.B. auf "QPSK 9/10" oder
        /// "16APSK 5/6". Der Schluessel enthaelt dagegen die feste Profil-ID (Default-Modulation + SR).</summary>
        [JsonProperty("PRF_Mode")]
        public string Mode;
        [JsonProperty("PRF_AudioSampleRate")]
        public string AudioSr;
        [JsonProperty("PRF_AudioBitRate")]
        public string AudioBr;
        /// <summary>1 = Mono, 2 = Stereo.</summary>
        [JsonProperty("PRF_AudioChannels")]
        public int AudioChannels = 1;
        public const string DefaultAudioCodec = "AAC";
        /// <summary>Eintrag aus FfmpegArgs.AudioCodecs.</summary>
        [JsonProperty("PRF_AudioCodec")]
        public string AudioCodec = DefaultAudioCodec;
        [JsonProperty("PRF_VideoSize")]
        public string VideoSize;
        [JsonProperty("PRF_PixelFormat")]
        public string PixelFormat;
        public static readonly string[] States = { "New", "In work", "Review", "Released" };
        /// <summary>-preset des Video-Encoders (hevc_nvenc "p6", libvvenc "faster", libsvtav1 "10").</summary>
        [JsonProperty("PRF_Preset")]
        public string Preset;
        [JsonProperty("PRF_Rolloff")]
        public string Rolloff;
        [JsonProperty("PRF_Pilots")]
        public bool Pilots = true;
        [JsonProperty("PRF_ShortFrame")]
        public bool ShortFrame;
        [JsonProperty("PRF_DRV")]
        public decimal Drv;
        [JsonProperty("PRF_GOP")]
        public int Gop;
        [JsonProperty("PRF_VideoUsage")]
        public int VideoUsage;
        [JsonProperty("PRF_FPS")]
        public int Fps;
        [JsonProperty("PRF_PcrPeriod")]
        public int PcrPeriod;
        [JsonProperty("PRF_PatPeriod")]
        public decimal PatPeriod;
        [JsonProperty("PRF_Quantification")]
        public int Qf = 38;
        [JsonProperty("PRF_AudioDelay")]
        public decimal AudioDelay = DefaultAudioDelay;
        /// <summary>-max_delay in Sekunden.</summary>
        [JsonProperty("PRF_MaxDelay")]
        public decimal MaxDelay;

        // Nur beim jeweiligen Encoder vorhanden, sonst null (steht dann nicht in der Datei).
        /// <summary>H264/HEVC: -rc-lookahead in Frames. 0 = zusaetzlich "-delay 0".</summary>
        [JsonProperty("PRF_Lookahead", NullValueHandling = NullValueHandling.Ignore)]
        public int? Lookahead;
        /// <summary>H264/HEVC: VBV-Puffer (-bufsize) in Sekunden der Videorate.</summary>
        [JsonProperty("PRF_BufSize", NullValueHandling = NullValueHandling.Ignore)]
        public decimal? BufSize;
        /// <summary>VVC: libvvenc "gopsize" (16 oder 32). Nicht <see cref="Gop"/> (Abstand der Einstiegsbilder).</summary>
        [JsonProperty("PRF_VvcGopSize", NullValueHandling = NullValueHandling.Ignore)]
        public int? VvcGopSize;

        public const decimal DefaultMaxDelay = 1.5m, DefaultMaxDelayVvc = 3.0m, DefaultMaxDelayAv1 = 3.0m, DefaultBufSize = 2.0m;
        public const decimal DefaultAudioDelay = 1.0m;
        public const int DefaultVvcGopSize = 32;

        /// <summary>Bewertung durch den Benutzer, eines von <see cref="States"/>. Kein Sendewert (nicht in SameAs).</summary>
        [JsonProperty(Order = 1)]
        public string Status = "New";
        /// <summary>Freie Anmerkungen, eine Zeile je Eintrag (so zeigt ein Diff sie lesbar). Kein Sendewert.</summary>
        [JsonProperty(Order = 2)]
        public string[] Notes = new string[0];

        public ProfileValues Clone()
        {
            return JsonConvert.DeserializeObject<ProfileValues>(JsonConvert.SerializeObject(this));
        }

        public static decimal DefaultMaxDelayFor(string encoder)
        {
            return encoder == "VVC" ? DefaultMaxDelayVvc : encoder == "AV1" ? DefaultMaxDelayAv1 : DefaultMaxDelay;
        }

        public static string DefaultPresetFor(string encoder)
        {
            return encoder == "VVC" ? "faster" : encoder == "AV1" ? "9" : "p6";
        }

        /// <summary>VVC und AV1 kennen hier nur 4:2:0 10 Bit.</summary>
        public static string DefaultPixelFormatFor(string encoder)
        {
            return encoder == "VVC" || encoder == "AV1" ? "4:2:0 10 Bit" : "4:2:0 8 Bit";
        }

        public bool SameAs(ProfileValues o)
        {
            return o != null && Mode == o.Mode && AudioSr == o.AudioSr && AudioBr == o.AudioBr && AudioChannels == o.AudioChannels && AudioCodec == o.AudioCodec
                && VideoSize == o.VideoSize && PixelFormat == o.PixelFormat && Preset == o.Preset && Rolloff == o.Rolloff
                && Pilots == o.Pilots && ShortFrame == o.ShortFrame && Drv == o.Drv && Gop == o.Gop
                && VideoUsage == o.VideoUsage && Fps == o.Fps && PcrPeriod == o.PcrPeriod
                && PatPeriod == o.PatPeriod && Qf == o.Qf && AudioDelay == o.AudioDelay
                && MaxDelay == o.MaxDelay && Lookahead == o.Lookahead && BufSize == o.BufSize && VvcGopSize == o.VvcGopSize;
        }
    }

    /// <summary>
    /// Eine Datei je Profil und Encoder, z.B. profiles\HEVC_500KS_QPSK_56.json neben der exe; die Standardwerte
    /// liegen gleich aufgebaut unter defaults\profiles\ (im Repo: sources\defaults\profiles\). Im Speicher unter
    /// "Profil-ID|Encoder" (z.B. "QPSK 5/6|500|AV1"). Die Zuordnung steht in der Datei ("Encoder", "Button");
    /// der Dateiname folgt der gespeicherten Modulation und dient nur dem Menschen. Kein Rueckfall zwischen
    /// Encodern und keiner auf Standardwerte: fehlt eine Datei oder ein Wert, gibt es das Profil nicht.
    /// </summary>
    public class PlutoProfileSettings
    {
        public static readonly string[] Encoders = { "H264", "HEVC", "VVC", "AV1" };

        public SortedDictionary<string, ProfileValues> Profiles = new SortedDictionary<string, ProfileValues>(StringComparer.Ordinal);

        public static string Key(string modeText, string sr, string encoder)
        {
            return modeText + "|" + sr + "|" + encoder;
        }

        private static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public static string UserDir { get { return UserData.Profiles; } }
        public static string DefaultsDir { get { return Path.Combine(BaseDir, "defaults", "profiles"); } }

        /// <summary>Defaults im Repo, falls die App aus dem Entwicklungsverzeichnis laeuft (sources\bin\x64\...) - sonst null.</summary>
        public static string RepoDefaultsDir
        {
            get
            {
                string p = Path.GetFullPath(Path.Combine(BaseDir, "..", "..", "..", "defaults", "profiles"));
                return Directory.Exists(p) ? p : null;
            }
        }

        /// <summary>Die Profile des Benutzers. Beim ersten Start wird der Ordner angelegt: aus den Standardwerten,
        /// darueber die Werte der frueheren Sammeldatei (bleibt unveraendert liegen).</summary>
        public static PlutoProfileSettings LoadUser()
        {
            try
            {
                if (!Directory.Exists(UserDir) || !Directory.EnumerateFiles(UserDir, "*.json").Any())
                {
                    var initial = LoadDefaults();
                    string old = Path.Combine(UserData.Settings, "opentransmitter_profiles_tezuka.json");
                    if (File.Exists(old))
                    {
                        foreach (var kv in ReadOldFile(old)) initial[kv.Key] = kv.Value;
                        Log.Information("Profile aus {Old} uebernommen", old);
                    }
                    foreach (var kv in initial) Save(UserDir, kv.Key, kv.Value);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Profilordner {Dir} konnte nicht angelegt werden", UserDir);
            }
            var profiles = Load(UserDir);
            UpgradeFiles(UserDir, profiles);
            AddNewVariants(profiles);
            return new PlutoProfileSettings { Profiles = profiles };
        }

        /// <summary>Nach einem Update mit neuem Codec: Standardwerte der Varianten uebernehmen, zu denen der Benutzer noch
        /// kein einziges Profil hat. Vorhandene Varianten bleiben unveraendert.</summary>
        private static void AddNewVariants(SortedDictionary<string, ProfileValues> profiles)
        {
            var present = new HashSet<string>(profiles.Keys.Select(k => k.Split('|')[2]));
            foreach (var kv in LoadDefaults().Where(d => !present.Contains(d.Key.Split('|')[2])))
            {
                try { Save(UserDir, kv.Key, kv.Value); profiles[kv.Key] = kv.Value; }
                catch (Exception ex) { Log.Error(ex, "Profil {Key} konnte nicht angelegt werden", kv.Key); }
            }
        }

        /// <summary>Profildateien mit frueheren Namen (ohne Praefix) einmalig neu schreiben.</summary>
        private static void UpgradeFiles(string dir, SortedDictionary<string, ProfileValues> profiles)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    var o = JObject.Parse(File.ReadAllText(file));
                    string key = KeyOf(o);
                    if (ParamNames.UpgradeProfile(o) && key != null && profiles.TryGetValue(key, out var values)) Save(dir, key, values);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Profildatei {File} konnte nicht umgestellt werden", file);
                }
            }
        }

        /// <summary>Standardwerte frisch von der Platte (neue Objekte bei jedem Aufruf).</summary>
        public static SortedDictionary<string, ProfileValues> LoadDefaults()
        {
            return Load(DefaultsDir);
        }

        public static SortedDictionary<string, ProfileValues> Load(string dir)
        {
            var result = new SortedDictionary<string, ProfileValues>(StringComparer.Ordinal);
            if (!Directory.Exists(dir))
            {
                Log.Error("Profilordner {Dir} fehlt", dir);
                return result;
            }
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var o = JObject.Parse(File.ReadAllText(file));
                    ParamNames.UpgradeProfile(o);
                    string key = KeyOf(o);
                    var missing = Required((string)o["Encoder"]).Where(n => o[n] == null || o[n].Type == JTokenType.Null || o[n].ToString().Length == 0).ToList();
                    if (key == null || missing.Count > 0)
                    {
                        Log.Error("Profildatei {File} unvollstaendig, es fehlt: {Missing}", file, key == null ? "Encoder/Button" : string.Join(", ", missing));
                        continue;
                    }
                    var values = o.ToObject<ProfileValues>();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(values.Preset, "^[a-z0-9]+$"))
                    {
                        Log.Error("Profildatei {File}: ungueltiges Preset", file);
                        continue;
                    }
                    if (result.ContainsKey(key)) Log.Warning("Profil {Key} ist doppelt vorhanden, es gilt {File}", key, file);
                    result[key] = values;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Profildatei {File} ist fehlerhaft", file);
                }
            }
            return result;
        }

        /// <summary>Alle Werte sind Pflicht; die letzten drei nur beim jeweiligen Encoder.</summary>
        private static IEnumerable<string> Required(string encoder)
        {
            var names = new List<string> { "PRF_Mode", "PRF_AudioSampleRate", "PRF_AudioBitRate", "PRF_AudioChannels", "PRF_AudioCodec", "PRF_VideoSize", "PRF_PixelFormat", "PRF_Preset",
                "PRF_Rolloff", "PRF_Pilots", "PRF_ShortFrame", "PRF_DRV", "PRF_GOP", "PRF_VideoUsage", "PRF_FPS", "PRF_PcrPeriod", "PRF_PatPeriod", "PRF_Quantification", "PRF_AudioDelay", "PRF_MaxDelay" };
            if (EncoderHardware.UsesNvencFields(encoder)) names.AddRange(new[] { "PRF_Lookahead", "PRF_BufSize" });
            if (encoder == "VVC") names.Add("PRF_VvcGopSize");
            return names;
        }

        private static string KeyOf(JObject o)
        {
            // Schluessel: Button + Variante (Codec, bei nicht-Standard-Hardware mit Hardware, z.B. "HEVC_SW"); der Kopf hat "Encoder" = Codec und ggf. "Hardware"
            string encoder = (string)o["Encoder"], button = (string)o["Button"], hardware = (string)o["Hardware"];
            if (!Encoders.Contains(encoder) || button == null || button.Split('|').Length != 2) return null;
            if (string.IsNullOrEmpty(hardware)) hardware = EncoderHardware.Default(encoder);
            return EncoderHardware.FfmpegName(encoder, hardware) == null ? null : button + "|" + EncoderHardware.Key(encoder, hardware);
        }

        /// <summary>Vorhandene Dateien eines Profils in einem Ordner (auch unvollstaendige).</summary>
        private static List<string> FilesOf(string dir, string key)
        {
            var list = new List<string>();
            if (!Directory.Exists(dir)) return list;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                try { if (KeyOf(JObject.Parse(File.ReadAllText(file))) == key) list.Add(file); }
                catch (Exception ex) { Log.Debug(ex, "Profildatei {File} nicht lesbar", file); }
            }
            return list;
        }

        /// <summary>Schreibt das Profil in seine Datei; hat sich die Modulation geaendert, wird sie umbenannt.
        /// Rueckgabe: Pfad; wirft bei Schreibfehlern.</summary>
        public static string Save(string dir, string key, ProfileValues values)
        {
            var id = key.Split('|');   // Modulation FEC | SR | Variante (Codec oder Codec_Hardware)
            string codec = EncoderHardware.CodecOf(id[2]), hardware = EncoderHardware.HardwareOf(id[2]);
            var o = new JObject { ["Encoder"] = codec, ["Button"] = id[0] + "|" + id[1], ["PRF_SymbolRate"] = int.Parse(id[1]) };
            if (hardware != EncoderHardware.Default(codec)) o["Hardware"] = hardware;
            o.Merge(JObject.FromObject(values));

            Directory.CreateDirectory(dir);
            var old = FilesOf(dir, key);
            string name = id[2] + "_" + id[1] + "KS_" + values.Mode.Replace("/", "").Replace(" ", "_");
            string path = Path.Combine(dir, name + ".json");
            // Zwei Buttons koennen auf dieselbe Modulation gestellt sein - dann nicht ueberschreiben.
            for (int n = 2; File.Exists(path) && !old.Contains(path, StringComparer.OrdinalIgnoreCase); n++)
                path = Path.Combine(dir, name + "_" + n + ".json");

            File.WriteAllText(path, o.ToString(Formatting.Indented) + Environment.NewLine);
            foreach (var f in old)
                if (!string.Equals(f, path, StringComparison.OrdinalIgnoreCase)) File.Delete(f);
            return path;
        }

        public static void Delete(string dir, string key)
        {
            foreach (var f in FilesOf(dir, key)) File.Delete(f);
        }

        /// <summary>Neuer Default: neben der exe und - falls vorhanden - im Repo.</summary>
        public static List<string> SaveDefaultEntry(string key, ProfileValues values)
        {
            var written = new List<string> { Save(DefaultsDir, key, values) };
            string repo = RepoDefaultsDir;
            if (repo != null) written.Add(Save(repo, key, values));
            return written;
        }

        /// <summary>Fruehere Sammeldatei ("Mode|SR|HEVC" bzw. "|VVC") in das neue Format: fehlende Werte werden mit dem
        /// gefuellt, was bisher galt. AV1 nutzte die HEVC-Eintraege und bekommt daraus eigene (Delay aus Av1MaxDelay).</summary>
        public static SortedDictionary<string, ProfileValues> ReadOldFile(string path)
        {
            var result = new SortedDictionary<string, ProfileValues>(StringComparer.Ordinal);
            foreach (var p in ((JObject)JObject.Parse(File.ReadAllText(path))["Profiles"]).Properties())
            {
                var id = p.Name.Split('|');
                if (id.Length != 3) continue;
                var o = (JObject)p.Value;
                foreach (var encoder in id[2] == "HEVC" ? new[] { "HEVC", "AV1" } : new[] { id[2] })
                {
                    var v = new ProfileValues
                    {
                        Mode = id[0],
                        PixelFormat = ProfileValues.DefaultPixelFormatFor(encoder),
                        Preset = ProfileValues.DefaultPresetFor(encoder),
                        MaxDelay = ProfileValues.DefaultMaxDelayFor(encoder),
                    };
                    var source = (JObject)o.DeepClone();
                    foreach (var empty in source.Properties().Where(x => x.Value.Type == JTokenType.Null).ToList()) empty.Remove();
                    if (string.IsNullOrEmpty((string)source["Mode"])) source.Remove("Mode");
                    if (encoder == "AV1")
                    {
                        source.Remove("MaxDelay");
                        if (source["Av1MaxDelay"] != null) source["MaxDelay"] = source["Av1MaxDelay"];
                    }
                    ParamNames.UpgradeProfile(source);
                    JsonConvert.PopulateObject(source.ToString(), v);
                    v.Lookahead = encoder == "HEVC" ? v.Lookahead ?? v.Fps : (int?)null;
                    v.BufSize = encoder == "HEVC" ? v.BufSize ?? ProfileValues.DefaultBufSize : (decimal?)null;
                    v.VvcGopSize = encoder == "VVC" ? v.VvcGopSize ?? ProfileValues.DefaultVvcGopSize : (int?)null;
                    result[Key(id[0], id[1], encoder)] = v;
                }
            }
            return result;
        }
    }
}
