using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DH1RK
{
    /// <summary>
    /// LipSync-Testsignal (#11), waehlbar wie ein Video- bzw. Audiogeraet: alle 2 s gleichzeitig ein Blitz (obere
    /// Bildhaelfte weiss, 0,1 s) und ein Piep (0,1 s). Zum Zuordnen zaehlt beides 0..7 mit: die drei Felder darunter
    /// binaer (links 4, rechts 1), der Ton mit 1000 Hz + 200 Hz je Schritt. ffmpeg erzeugt es selbst (lavfi), die
    /// Vorlage bleibt unveraendert: beim Ausgeben wird aus "-f dshow -i video=" ein "-f lavfi -i".
    /// Darunter Logo und Name, weil das Signal auch ueber den Satelliten geht.
    /// Gemessen wird damit Encoder und Muxer samt Audio Delay, nicht das DirectShow-Capture.
    /// </summary>
    internal static class TestSignal
    {
        public const string Name = "LipSync test signal";

        private const string T = "t+0.00001";   // sonst faellt bei t = 2,4,6 ... durch Rundung ein Bild heraus

        private const string Font = @"fontfile='C\:/Windows/Fonts/arial.ttf':fontcolor=white";

        private static string Video(string size, string fps, string callsign)
        {
            var graph = "color=c=black:s=" + size + ":r=" + fps + Logo(size)
                + ",drawbox=w=iw:h=ih/2:color=white:t=fill:enable='lt(mod(" + T + ",2),0.1)'"
                // Name neben dem Logo; beides zusammen ist etwa 1,09 x Bildhoehe breit
                + ",drawtext=" + Font + ":fontsize=h/9:x=(w-h*1.09)/2+h*0.24:y=h*0.63-th/2:text='OpenTransmitter'";
            foreach (var bit in new[] { new[] { 2, 3 }, new[] { 1, 7 }, new[] { 0, 11 } })   // Bit, Position in 1/16 Breite
                graph += ",drawbox=x=iw*" + bit[1] + "/16:y=ih*0.76:w=iw/8:h=ih/10:color=white:t=fill:enable='gte(mod(" + T + ","
                    + (4 << bit[0]) + ")," + (2 << bit[0]) + ")'";
            // Rufzeichen (Kennung, falls gesendet wird) und Laufzeit; nur Zeichen, die im Filter nichts bedeuten
            var call = new string((callsign ?? "").Where(c => char.IsLetterOrDigit(c) || c == '/' || c == '-' || c == ' ').ToArray());
            return graph + ",drawtext=" + Font + @":fontsize=h/14:x=(w-tw)/2:y=h*0.89:text='" + call + @"  %{pts\:hms}'";
        }

        /// <summary>Das Programm-Logo links vom Namen; "" ohne die Datei (oder wenn ihr Pfad im Filter nicht geht).</summary>
        private static string Logo(string size)
        {
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "defaults", "OpenTransmitter.png");
            if (!File.Exists(file) || file.Contains("'") || !int.TryParse(size.Split('x').Last(), out int height)) return "";
            return "[bg];movie=filename='" + file.Replace('\\', '/').Replace(":", @"\:") + "',scale=-2:" + height / 5
                + "[logo];[bg][logo]overlay=x=(W-H*1.09)/2:y=H*0.53";
        }

        private static string Audio(string sampleRate)
        {
            return "aevalsrc=exprs='0.5*sin(2*PI*(1000+200*mod(floor((" + T + ")/2),8))*t)*lt(mod(" + T + ",2),0.1)':s=" + sampleRate;
        }

        /// <summary>Stellt die Teile der gewaehlten Test-Eingaenge auf lavfi um: texts = neuer Text je Teil ("" =
        /// Teil entfaellt), in values kommen die Filter anstelle der Geraetenamen. false = die Vorlage hat den Eingang nicht.</summary>
        public static bool Apply(IEnumerable<CommandPart> parts, ref IDictionary<string, string> values, out Dictionary<CommandPart, string> texts)
        {
            texts = new Dictionary<CommandPart, string>();
            bool video = values.TryGetValue("SRC_VideoDevice", out var v) && v == Name;
            bool audio = values.TryGetValue("SRC_AudioDevice", out var a) && a == Name;
            if (!video && !audio) return true;

            var copy = new Dictionary<string, string>(values);
            string Value(string key, string fallback) => copy.TryGetValue(key, out var s) && !string.IsNullOrEmpty(s) ? s : fallback;
            if (video) copy["SRC_VideoDevice"] = Video(Value("PRF_VideoSize", "1280x720"), Value("PRF_FPS", "25"), Value("STA_Callsign", ""));
            if (audio) copy["SRC_AudioDevice"] = Audio(Value("PRF_AudioSampleRate", "48000"));
            values = copy;

            // Die Teile vor einem "-i" gehoeren zu diesem Eingang
            var before = new List<CommandPart>();
            foreach (var part in parts.Where(p => p.Enabled))
            {
                string text = part.Text.Trim();
                bool isVideo = text == "-i video=", isAudio = text == "-i audio=";
                if (!isVideo && !isAudio) { before.Add(part); continue; }
                if (isVideo ? video : audio)
                {
                    texts[part] = "-i ";
                    foreach (var p in before)
                    {
                        // der Video-Eingang hat sein "-re" in der Vorlage, der Audio-Eingang braucht es fuer das Echtzeit-Tempo auch
                        if (p.Text.Trim() == "-f dshow") texts[p] = isAudio ? "-re -f lavfi" : "-f lavfi";
                        else if (p.Text.Contains("-rtbufsize")) texts[p] = "";
                    }
                    if (isVideo) video = false; else audio = false;
                }
                before.Clear();
            }
            return !video && !audio;
        }
    }
}
