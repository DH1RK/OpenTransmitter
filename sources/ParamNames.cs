using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace DH1RK
{
    /// <summary>Namensregel: Praefix nach Herkunft. Hier die Umsetzung der frueheren Namen ohne Praefix,
    /// damit aeltere Profildateien und Vorlagen lesbar bleiben.</summary>
    public static class ParamNames
    {
        /// <summary>Profildatei: frueherer Schluessel -> heutiger.</summary>
        private static readonly Dictionary<string, string> ProfileKeys = new Dictionary<string, string>
        {
            { "SymbolRate", "PRF_SymbolRate" }, { "Mode", "PRF_Mode" }, { "AudioSr", "PRF_AudioSampleRate" }, { "AudioBr", "PRF_AudioBitRate" },
            { "AudioChannels", "PRF_AudioChannels" }, { "AudioCodec", "PRF_AudioCodec" }, { "VideoSize", "PRF_VideoSize" },
            { "PixelFormat", "PRF_PixelFormat" }, { "Preset", "PRF_Preset" }, { "Rolloff", "PRF_Rolloff" }, { "Pilots", "PRF_Pilots" },
            { "ShortFrame", "PRF_ShortFrame" }, { "Drv", "PRF_DRV" }, { "Gop", "PRF_GOP" }, { "VideoUsage", "PRF_VideoUsage" }, { "Fps", "PRF_FPS" },
            { "PcrPeriod", "PRF_PcrPeriod" }, { "PatPeriod", "PRF_PatPeriod" }, { "Qf", "PRF_Quantification" },
            { "VideoSync", "PRF_AudioDelay" }, { "PRF_VideoSync", "PRF_AudioDelay" }, { "MaxDelay", "PRF_MaxDelay" }, { "Lookahead", "PRF_Lookahead" }, { "BufSize", "PRF_BufSize" },
            { "VvcGopSize", "PRF_VvcGopSize" },
        };

        /// <summary>Vorlagen: frueherer Platzhalter -> heutiger.</summary>
        private static readonly Dictionary<string, string> Placeholders = new Dictionary<string, string>
        {
            { "VideoDevice", "SRC_VideoDevice" }, { "AudioDevice", "SRC_AudioDevice" }, { "VideoSync", "PRF_AudioDelay" },
            { "PRF_VideoSync", "PRF_AudioDelay" },
            { "VideoSize", "PRF_VideoSize" }, { "VideoRate", "CAL_VideoRate" }, { "MaxRate", "CAL_MaxRate" }, { "MuxRate", "CAL_MuxRate" },
            { "Fps", "PRF_FPS" }, { "Gop", "PRF_GOP" }, { "Threads", "CAL_Threads" }, { "PRF_Threads", "CAL_Threads" }, { "Preset", "PRF_Preset" },
            { "PixelFormat", "PRF_PixelFormat" }, { "CodecProfile", "CAL_CodecProfile" }, { "Lookahead", "PRF_Lookahead" },
            { "ZeroDelay", "CAL_ZeroDelay" }, { "BufSizeBits", "PRF_BufSize" }, { "GopSizeParam", "CAL_VvcGopSizeParam" },
            { "AudioFilter", "CAL_AudioFilter" }, { "AudioEncoder", "CAL_AudioEncoder" }, { "AudioProfile", "CAL_AudioProfile" },
            { "AudioStrict", "CAL_AudioStrict" }, { "AudioChannels", "PRF_AudioChannels" }, { "AudioBitRate", "PRF_AudioBitRate" },
            { "AudioSampleRate", "PRF_AudioSampleRate" }, { "MaxDelayUs", "PRF_MaxDelay" }, { "PcrPeriod", "PRF_PcrPeriod" },
            { "PatPeriod", "PRF_PatPeriod" }, { "Host", "OUT_Host" }, { "Port", "OUT_Port" }, { "PacingRate", "CAL_PacingRate" },
        };

        /// <summary>Alte Schluessel im Dateiinhalt umbenennen; true = es gab welche.</summary>
        public static bool UpgradeProfile(JObject o)
        {
            bool changed = false;
            if ((string)o["Status"] == "Working") { o["Status"] = "In work"; changed = true; }   // Status umbenannt
            foreach (var p in o.Properties().ToList())
                if (ProfileKeys.TryGetValue(p.Name, out var name))
                {
                    if (o[name] == null) p.Replace(new JProperty(name, p.Value)); else p.Remove();
                    changed = true;
                }
            return changed;
        }

        public static string UpgradeText(string text)
        {
            foreach (var p in Placeholders)
                text = text.Replace("{" + p.Key + "}", "{" + p.Value + "}").Replace("{" + p.Key + "?}", "{" + p.Value + "?}");
            return text;
        }
    }
}
