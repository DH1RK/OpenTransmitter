using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Serilog;

namespace DH1RK
{
    /// <summary>Ein Teil der Kommandozeile, z.B. Name "Threads", Text "-threads {Threads}".</summary>
    public class CommandPart
    {
        public string Name;
        public string Text;
        public bool Enabled = true;
        /// <summary>Ohne Leerzeichen an den vorigen Teil haengen, z.B. "udp://" + "{OUT_Host}" + ":" + "{OUT_Port}".</summary>
        public bool Attach;
        /// <summary>Die Ausgabe dieses Teils in Anfuehrungszeichen setzen.</summary>
        public bool Quote;

        /// <summary>Zeile der Liste: Name und Text in zwei Spalten (Schrift mit fester Breite).</summary>
        public override string ToString() { return ("[" + Name + "]").PadRight(22) + (Attach ? "+ " : "  ") + Text; }
    }

    /// <summary>
    /// Kommandozeile eines Encoders: Engine (Name aus den Einstellungen) und die Teile in ihrer Reihenfolge.
    /// templates\&lt;Encoder&gt;.json neben der exe; ohne eigene Datei gilt defaults\templates\.
    /// Platzhalter {Name}: ist der Wert leer, entfaellt der ganze Teil. {Name?}: wird durch nichts ersetzt,
    /// der Teil bleibt.
    /// </summary>
    public class CommandTemplate
    {
        public string Engine;
        public List<CommandPart> Parts = new List<CommandPart>();

        private static readonly Regex Placeholder = new Regex(@"\{(\w+)(\?)?\}");

        private static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public static string UserPath(string encoder) { return Path.Combine(UserData.Templates, encoder + ".json"); }
        public static string DefaultPath(string encoder) { return Path.Combine(BaseDir, "defaults", "templates", encoder + ".json"); }

        /// <summary>null = Datei fehlt oder ist fehlerhaft (steht im Log); dann wird nicht gesendet.</summary>
        public static CommandTemplate Load(string encoder)
        {
            return LoadFile(File.Exists(UserPath(encoder)) ? UserPath(encoder) : DefaultPath(encoder));
        }

        /// <summary>Nur die ausgelieferte Vorlage (defaults\templates), auch wenn es eine eigene gibt; null = fehlt.</summary>
        public static CommandTemplate LoadDefault(string encoder)
        {
            return File.Exists(DefaultPath(encoder)) ? LoadFile(DefaultPath(encoder)) : null;
        }

        private static CommandTemplate LoadFile(string path)
        {
            try
            {
                var t = JsonConvert.DeserializeObject<CommandTemplate>(File.ReadAllText(path));
                if (t?.Parts != null && t.Parts.All(p => p.Name != null && p.Text != null) && !string.IsNullOrEmpty(t.Engine))
                {
                    foreach (var p in t.Parts) p.Text = ParamNames.UpgradeText(p.Text);
                    return t;
                }
                Log.Error("Vorlage {Path} ist unvollstaendig", path);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Vorlage {Path} fehlt oder ist fehlerhaft", path);
            }
            return null;
        }

        public void Save(string encoder)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UserPath(encoder)));
            File.WriteAllText(UserPath(encoder), JsonConvert.SerializeObject(this, Formatting.Indented) + Environment.NewLine);
        }

        /// <summary>Platzhalter, deren Wert ein einzelnes Argument ist und Leerzeichen enthalten kann (Geraetenamen).</summary>
        private static readonly string[] QuotedValues = { "SRC_VideoDevice", "SRC_AudioDevice", "STA_Callsign", "STA_Provider", "STA_Locator", "DEV_Name" };

        /// <summary>Die Argumente (mit fuehrendem Leerzeichen); null + Meldung, wenn die Vorlage nicht verwendbar ist.
        /// Teile werden durch ein Leerzeichen getrennt, ausser bei <see cref="CommandPart.Attach"/>. Geraetenamen mit
        /// Leerzeichen werden in Anfuehrungszeichen gesetzt, wenn der Teil nicht selbst schon welche hat.</summary>
        /// <param name="spans">falls angegeben: Anfang und Laenge jedes ausgegebenen Teils in der Rueckgabe.</param>
        public string Render(IDictionary<string, string> values, out string error, IDictionary<CommandPart, Tuple<int, int>> spans = null)
        {
            error = null;
            var line = new System.Text.StringBuilder();
            // Gruppen: ein Teil mit allen Teilen, die an ihm haengen. Fehlt darin ein Wert, entfaellt die ganze Gruppe
            // (sonst bliebe z.B. "-i audio=" ohne Geraet stehen).
            var groups = new List<List<CommandPart>>();
            foreach (var part in Parts.Where(p => p.Enabled))
            {
                if (!part.Attach || groups.Count == 0) groups.Add(new List<CommandPart>());
                groups[groups.Count - 1].Add(part);
            }
            var dropped = new HashSet<CommandPart>();
            if (!TestSignal.Apply(Parts, ref values, out var texts))
            {
                error = "The " + TestSignal.Name + " needs the parts \"-i video=\" / \"-i audio=\" in the template.";
                return null;
            }
            dropped.UnionWith(texts.Where(t => t.Value.Length == 0).Select(t => t.Key));
            foreach (var group in groups)
                foreach (var part in group)
                    foreach (Match m in Placeholder.Matches(part.Text))
                    {
                        string name = m.Groups[1].Value;
                        if (!values.TryGetValue(name, out var value))
                        {
                            error = "Unbekannter Platzhalter {" + name + "} im Teil [" + part.Name + "].";
                            return null;
                        }
                        if (string.IsNullOrEmpty(value) && !m.Groups[2].Success) dropped.UnionWith(group);
                    }
            foreach (var part in Parts.Where(p => p.Enabled && !dropped.Contains(p)))
            {
                string text = texts.TryGetValue(part, out var replaced) ? replaced : part.Text;
                bool ownQuotes = part.Quote || text.Contains("\"");
                string token = Placeholder.Replace(text, m =>
                {
                    string value = values[m.Groups[1].Value] ?? "";
                    if (part.Quote || !QuotedValues.Contains(m.Groups[1].Value)) return value;   // Quote maskiert unten selbst
                    if (!ownQuotes && value.IndexOfAny(new[] { ' ', '\t', '"' }) >= 0) return Quoted(value);
                    return value.Replace("\"", "\\\"");
                });
                if (part.Quote) token = Quoted(token);
                if (line.Length == 0 || !part.Attach) line.Append(' ');
                if (spans != null) spans[part] = Tuple.Create(line.Length, token.Length);
                line.Append(token);
            }
            return line.ToString();
        }

        /// <summary>Ein Argument nach den Windows-Regeln (CommandLineToArgvW) in Anfuehrungszeichen.</summary>
        private static string Quoted(string s)
        {
            var sb = new System.Text.StringBuilder("\"");
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { slashes++; continue; }
                sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            return sb.Append('\\', slashes * 2).Append('"').ToString();
        }
    }
}
