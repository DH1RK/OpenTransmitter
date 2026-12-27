using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Serilog;

namespace DH1RK
{
    /// <summary>"Compare" (Tab "Settings"): zwei Staende nebeneinander - gespeicherte Profile, ihre Standardwerte oder die
    /// Werte der Maske. Die Zeilen heissen wie in der Profildatei; Unterschiede sind farbig.</summary>
    public partial class PlutoForm
    {
        private sealed class CompareSource
        {
            public string Text;
            public string Sr;
            public string Encoder;
            /// <summary>Schluessel des gespeicherten Profils; null = nur lesen (Standardwerte, Maske).</summary>
            public string Key;
            /// <summary>Schluessel eines Standardwerts (Datei in defaults\profiles); sonst null.</summary>
            public string DefaultKey;
            public ProfileValues Values, Original;
            public bool Changed { get { return Key != null && !JToken.DeepEquals(JObject.FromObject(Values), JObject.FromObject(Original)); } }
            public override string ToString() { return Text; }
        }

        /// <summary>Alle waehlbaren Staende; first/second = Vorauswahl (gewaehltes Profil gegen seine Standardwerte).</summary>
        private List<CompareSource> CompareSources(out CompareSource first, out CompareSource second)
        {
            first = second = null;
            var sources = new List<CompareSource>();
            var defaults = PlutoProfileSettings.LoadDefaults();
            string encoder = CurrentTemplateKey();
            string active = encoder == null || _activeProfileMode == null ? null : PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, encoder);
            if (active != null) sources.Add(new CompareSource { Text = "Current values on screen", Sr = _activeProfileSr, Encoder = encoder, Values = ProfileValuesFromUi() });

            // sortiert nach Encoder, SR, Modulation; der Standardwert steht direkt unter seinem Profil
            var keys = _profileSettings.Profiles.Keys.Union(defaults.Keys)
                .Select(k => new { Key = k, Id = k.Split('|') })
                .OrderBy(k => Array.IndexOf(PlutoProfileSettings.Encoders, EncoderHardware.CodecOf(k.Id[2]))).ThenBy(k => EncoderHardware.Keys.ToList().IndexOf(k.Id[2]))
                .ThenBy(k => int.TryParse(k.Id[1], out int sr) ? sr : 0).ThenBy(k => k.Id[0])
                .ToList();
            CompareSource Entry(string[] id, ProfileValues v, string suffix)
            {
                // Titel wie auf dem Button: die gespeicherte Modulation (die Profil-ID behaelt die urspruengliche), auch beim Standardwert
                string mode = _profileSettings.Profiles.TryGetValue(string.Join("|", id), out var own) && own.Mode != null ? own.Mode : v.Mode ?? id[0];
                string name = id[2] + "  " + id[1] + " KS  " + mode, text = name + suffix;
                for (int n = 2; sources.Any(x => x.Text == text); n++) text = name + " #" + n + suffix;   // zwei Buttons mit gleicher Modulation
                return new CompareSource { Text = text, Sr = id[1], Encoder = id[2], Values = v };
            }
            foreach (var k in keys)
            {
                if (_profileSettings.Profiles.TryGetValue(k.Key, out var stored))
                {
                    var s = Entry(k.Id, stored, "");
                    s.Key = k.Key;
                    s.Original = stored;
                    sources.Add(s);
                    if (k.Key == active) first = s;
                }
                if (defaults.TryGetValue(k.Key, out var standard))
                {
                    var s = Entry(k.Id, standard, "  - default");
                    s.DefaultKey = k.Key;
                    sources.Add(s);
                    if (k.Key == active) second = s;
                }
            }

            if (first == null) first = sources.FirstOrDefault();
            if (second == null) second = sources.Skip(1).FirstOrDefault() ?? first;
            return sources;
        }

        /// <summary>Zeilen des Vergleichs: (Name, Wert A, Wert B) fuer alle Werte, die einer der beiden hat.</summary>
        private static List<Tuple<string, string, string>> CompareRows(ProfileValues a, ProfileValues b)
        {
            JObject ja = JObject.FromObject(a), jb = JObject.FromObject(b);
            string Show(JToken t)
            {
                if (t == null || t.Type == JTokenType.Null) return "-";
                if (t.Type == JTokenType.Array) return string.Join(" / ", t.Select(x => (string)x));
                // 1.5 und 1.50 sind derselbe Wert
                if (t.Type == JTokenType.Float) return t.Value<decimal>().ToString("0.###", CultureInfo.InvariantCulture);
                return Convert.ToString(((JValue)t).Value, CultureInfo.InvariantCulture);
            }
            return ja.Properties().Select(p => p.Name).Union(jb.Properties().Select(p => p.Name))
                .Select(n => Tuple.Create(n, Show(ja[n]), Show(jb[n])))
                .ToList();
        }

        private string BeyondCompare()
        {
            string set = _localSettings.BeyondComparePath;
            if (!string.IsNullOrWhiteSpace(set) && File.Exists(set)) return set;
            return ProgramFinder.Find("BCompare.exe", @"%ProgramW6432%\Beyond Compare 5", @"%ProgramW6432%\Beyond Compare 4",
                @"%ProgramFiles(x86)%\Beyond Compare 4", @"%LOCALAPPDATA%\Programs\Beyond Compare 5", @"%LOCALAPPDATA%\Programs\Beyond Compare 4");
        }

        /// <summary>Beide Staende als JSON (Namen wie in der Profildatei) nach %TEMP%; die Profildateien bleiben unberuehrt.</summary>
        private static string[] WriteCompareFiles(CompareSource a, CompareSource b)
        {
            string dir = Path.Combine(Path.GetTempPath(), "OpenTransmitter", "compare");
            Directory.CreateDirectory(dir);
            return new[] { Tuple.Create("A", a), Tuple.Create("B", b) }.Select(x =>
            {
                string name = string.Join(" ", x.Item2.Text.Split(Path.GetInvalidFileNameChars().Concat(new[] { ' ' }).ToArray(), StringSplitOptions.RemoveEmptyEntries));
                string file = Path.Combine(dir, x.Item1 + " " + name + ".json");
                File.WriteAllText(file, JsonConvert.SerializeObject(x.Item2.Values, Formatting.Indented));
                return file;
            }).ToArray();
        }

        /// <summary>Feste Auswahlwerte eines Parameters (wie in der Maske); null = freie Eingabe.</summary>
        private string[] CompareChoices(string name, string encoder)
        {
            encoder = EncoderHardware.CodecOf(encoder);   // der Stand heisst "HEVC_SW" usw., die Auswahl haengt nur vom Codec ab
            string[] Items(ComboBox c) => c.Items.Cast<object>().Select(o => o.ToString()).ToArray();
            switch (name)
            {
                case "PRF_Mode": return Items(CmbDatvMode);
                case "PRF_AudioSampleRate": return Items(CmbAudioSr);
                case "PRF_AudioBitRate": return Items(CmbAudioBr);
                case "PRF_AudioCodec": return Items(CmbAudioCodec);
                case "PRF_AudioChannels": return new[] { "1", "2" };
                case "PRF_VideoSize": return Items(CmbVideoSize);
                case "PRF_Rolloff": return Items(CmbDatvRolloff);
                case "PRF_PixelFormat": return encoder == "HEVC" ? PixFmtLabels : new[] { ProfileValues.DefaultPixelFormatFor(encoder) };
                case "PRF_Preset":
                    return EncoderHardware.UsesNvencFields(encoder) ? new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7" }
                        : encoder == "VVC" ? new[] { "faster", "fast", "medium", "slow", "slower" }
                        : Enumerable.Range(0, 14).Select(i => i.ToString()).ToArray();
                case "PRF_Pilots":
                case "PRF_ShortFrame": return new[] { "True", "False" };
                case "PRF_VvcGopSize": return new[] { "16", "32" };
                case "Status": return ProfileValues.States;
                default: return null;
            }
        }

        /// <summary>Zahlenfelder: Grenzen wie in der Maske, Faktor = Einheit der Datei je Einheit der Maske.</summary>
        private bool CompareRange(string name, out decimal min, out decimal max, out bool integer)
        {
            NumericUpDown nud = name == "PRF_DRV" ? NudDrv : name == "PRF_GOP" ? NudGop : name == "PRF_VideoUsage" ? NudVideoUsage
                : name == "PRF_FPS" ? NudFps : name == "PRF_PcrPeriod" ? NudPcrPeriod : name == "PRF_PatPeriod" ? NudPatPeriod
                : name == "PRF_AudioDelay" ? NudAudioDelay : name == "PRF_Quantification" ? NudQf
                : name == "PRF_MaxDelay" ? NudMaxDelay : name == "PRF_Lookahead" ? NudLookahead : name == "PRF_BufSize" ? NudBufSize : null;
            min = max = 0;
            integer = false;
            if (nud == null) return false;
            decimal factor = name == "PRF_AudioDelay" || name == "PRF_PatPeriod" ? 0.001m : 1m;   // Maske in ms, Datei in s
            min = nud.Minimum * factor;
            max = nud.Maximum * factor;
            integer = name != "PRF_DRV" && name != "PRF_PatPeriod" && name != "PRF_AudioDelay" && name != "PRF_MaxDelay" && name != "PRF_BufSize";
            return true;
        }

        /// <summary>Setzt einen Wert, wenn er zu Parameter und Encoder passt; sonst bleibt alles, wie es ist, und error sagt warum.</summary>
        private bool TrySetCompareValue(CompareSource s, string name, string text, out string error)
        {
            error = null;
            text = (text ?? "").Trim();
            var json = JObject.FromObject(s.Values);
            // Werte, die der Encoder nicht hat (z.B. Lookahead bei AV1)
            if (json[name] == null) { error = name + " does not exist for " + s.Encoder; return false; }
            var choices = CompareChoices(name, s.Encoder);
            if (name == "Notes") json[name] = new JArray(text == "-" || text.Length == 0 ? new string[0] : text.Split(new[] { " / " }, StringSplitOptions.RemoveEmptyEntries));
            else if (choices != null)
            {
                if (!choices.Contains(text)) { error = "\"" + text + "\" is not possible for " + name + " (" + s.Encoder + ")"; return false; }
                json[name] = text;
            }
            else if (CompareRange(name, out decimal min, out decimal max, out bool integer))
            {
                if (!decimal.TryParse(text.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
                    || value < min || value > max || (integer && value != Math.Truncate(value)))
                {
                    error = name + ": " + (integer ? "whole " : "") + "number from " + min.ToString("0.###", CultureInfo.InvariantCulture) + " to " + max.ToString("0.###", CultureInfo.InvariantCulture);
                    return false;
                }
                json[name] = integer ? new JValue((long)value) : new JValue(value);
            }
            else { error = name + " cannot be changed here"; return false; }
            s.Values = json.ToObject<ProfileValues>(new JsonSerializer { ObjectCreationHandling = ObjectCreationHandling.Replace });
            return true;
        }

        /// <summary>Schreibt die geaenderten Profile; wie "Store Profile" wird der Status bei neuen Sendewerten "In work".</summary>
        private bool StoreCompareChanges(List<CompareSource> sources)
        {
            bool ok = true, reload = false;
            string encoder = CurrentTemplateKey();
            string active = encoder == null || _activeProfileMode == null ? null : PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, encoder);
            foreach (var s in sources.Where(x => x.Changed))
            {
                var values = s.Values.Clone();
                if (values.Status == s.Original.Status && !values.SameAs(s.Original)) values.Status = ProfileValues.States[1];
                if (!StoreProfile(s.Key, values)) { ok = false; continue; }
                Log.Information("Profil {Key} aus dem Vergleich gespeichert", s.Key);
                s.Values = values;
                s.Original = values.Clone();
                reload |= s.Key == active;
            }
            RefreshProfileLabels();
            if (reload)
            {
                ApplyProfile(_activeProfileMode, _activeProfileSr);   // Maske zeigt die neuen Werte
                ShowStoredNote();
            }
            return ok;
        }

        private void BtnCompareProfiles_Click(object sender, EventArgs e)
        {
            SaveNote();   // eine offene Notiz gehoert zum verglichenen Stand
            var sources = CompareSources(out var first, out var second);
            if (sources.Count == 0) return;
            using (var f = CompareDialog(sources, first, second))
                f.ShowDialog(this);
        }

        private Form CompareDialog(List<CompareSource> sources, CompareSource first, CompareSource second)
        {
            var f = new Form { Text = "Compare profiles", ClientSize = new Size(760, 640), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, ShowInTaskbar = false };
            var a = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 34, Top = 12, Width = 289 };
            var b = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 415, Top = 12, Width = 277 };
            var sameSr = new FlexCheckBox { Text = "Same SR", Left = 12, Top = 44, AutoSize = true, Checked = false };
            var sameEnc = new FlexCheckBox { Text = "Same Encoder", Left = 98, Top = 44, AutoSize = true, Checked = false };
            var onlyDiff = new FlexCheckBox { Text = "Only differences", Left = 214, Top = 44, AutoSize = true, Checked = false };
            var summary = new Label { Left = 586, Top = 46, Width = 94, Height = 20, TextAlign = ContentAlignment.MiddleRight };
            var grid = new DataGridView
            {
                Left = 12, Top = 74, Width = 736, Height = 518, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                EnableHeadersVisualStyles = false, BorderStyle = BorderStyle.FixedSingle, BackgroundColor = DarkTheme.Input, GridColor = DarkTheme.Surface,
            };
            foreach (var style in new[] { grid.DefaultCellStyle, grid.ColumnHeadersDefaultCellStyle })
            {
                style.BackColor = style.SelectionBackColor = DarkTheme.Input;
                style.ForeColor = style.SelectionForeColor = Color.White;
            }
            grid.DefaultCellStyle.SelectionBackColor = DarkTheme.Surface;
            grid.Columns.Add("name", "Parameter");
            grid.Columns.Add("a", "A");
            grid.Columns.Add("b", "B");
            foreach (DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;

            var toB = new FlexButton { Text = "A \u2192 B", Left = 458, Top = 41, Width = 60, Height = 26 };
            var toA = new FlexButton { Text = "A \u2190 B", Left = 522, Top = 41, Width = 60, Height = 26 };
            var store = new FlexButton { Text = "Store", Left = 682, Top = 41, Width = 66, Height = 26, Enabled = false };
            var delA = new FlexButton { Text = "Delete", Left = 327, Top = 11, Width = 52, Height = 26, Enabled = false };
            var delB = new FlexButton { Text = "Delete", Left = 696, Top = 11, Width = 52, Height = 26, Enabled = false };
            var hint = new ToolTip();
            hint.SetToolTip(delA, "Delete A: a stored profile (file in userdata) or, when run from the development folder, a shipped default");
            hint.SetToolTip(delB, "Delete B: a stored profile (file in userdata) or, when run from the development folder, a shipped default");
            hint.SetToolTip(toB, "Copy the selected rows from A to B");
            hint.SetToolTip(toA, "Copy the selected rows from B to A");
            hint.SetToolTip(store, "Write the changed profiles (changed values are green)");
            f.Disposed += (s, ev) => hint.Dispose();
            LightWhenEnabled(toB, toA, store, delA, delB);
            var message = new Label { Left = 12, Top = 598, Width = 736, Height = 36, Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, ForeColor = Color.Orange };

            // kopieren geht, wenn eine markierte Zeile sich unterscheidet und das Ziel ein gespeichertes Profil ist
            void UpdateCopyButtons()
            {
                bool differs = grid.SelectedRows.Cast<DataGridViewRow>().Any(r => Convert.ToString(r.Cells[1].Value) != Convert.ToString(r.Cells[2].Value));
                toB.Enabled = differs && (b.SelectedItem as CompareSource)?.Key != null;
                toA.Enabled = differs && (a.SelectedItem as CompareSource)?.Key != null;
            }
            grid.SelectionChanged += (s, ev) => UpdateCopyButtons();

            void Fill()
            {
                if (!(a.SelectedItem is CompareSource x) || !(b.SelectedItem is CompareSource y)) return;
                var rows = CompareRows(x.Values, y.Values);
                var selected = new HashSet<string>(grid.SelectedRows.Cast<DataGridViewRow>().Select(r => (string)r.Cells[0].Value));
                int firstRow = grid.FirstDisplayedScrollingRowIndex;
                int different = rows.Count(r => r.Item2 != r.Item3);
                grid.Rows.Clear();
                foreach (var r in rows.Where(r => !onlyDiff.Checked || r.Item2 != r.Item3))
                {
                    int i = grid.Rows.Add(r.Item1, r.Item2, r.Item3);
                    var row = grid.Rows[i];
                    if (r.Item2 != r.Item3) row.DefaultCellStyle.ForeColor = row.DefaultCellStyle.SelectionForeColor = Color.Orange;
                    row.Cells[0].ReadOnly = true;
                    for (int column = 1; column <= 2; column++)
                    {
                        var source = column == 1 ? x : y;
                        string value = column == 1 ? r.Item2 : r.Item3;
                        var original = source.Original == null ? null : CompareRows(source.Original, source.Original).FirstOrDefault(o => o.Item1 == r.Item1);
                        bool changed = source.Key != null && (original?.Item2 ?? "-") != value;
                        var choices = CompareChoices(r.Item1, source.Encoder);
                        if (source.Key != null && choices != null && value != "-")
                        {
                            var combo = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
                            combo.Items.AddRange(choices.Union(new[] { value }).ToArray<object>());
                            combo.Value = value;
                            row.Cells[column] = combo;
                        }
                        row.Cells[column].ReadOnly = source.Key == null || value == "-" && r.Item1 != "Notes";
                        if (changed) row.Cells[column].Style.BackColor = row.Cells[column].Style.SelectionBackColor = Color.FromArgb(48, 96, 56);
                    }
                }
                grid.ClearSelection();
                foreach (DataGridViewRow row in grid.Rows) row.Selected = selected.Contains((string)row.Cells[0].Value);
                if (firstRow > 0 && firstRow < grid.Rows.Count) grid.FirstDisplayedScrollingRowIndex = firstRow;
                UpdateCopyButtons();
                store.Enabled = sources.Any(s => s.Changed);
                // Standardwerte lassen sich nur loeschen, wenn OT aus dem Entwicklungsordner laeuft (Repo-Dateien)
                bool repo = PlutoProfileSettings.RepoDefaultsDir != null;
                delA.Enabled = x.Key != null || x.DefaultKey != null && repo;
                delB.Enabled = y.Key != null || y.DefaultKey != null && repo;
                summary.Text = different == 0 ? "No differences" : different + (different == 1 ? " difference" : " differences");
            }

            string bcExe = BeyondCompare();
            var bc = new FlexButton { Text = "Beyond Compare", Left = 345, Top = 41, Width = 110, Height = 26, Visible = bcExe != null };
            bc.Click += (s, ev) =>
            {
                if (!(a.SelectedItem is CompareSource x) || !(b.SelectedItem is CompareSource y)) return;
                try
                {
                    var files = WriteCompareFiles(x, y);
                    System.Diagnostics.Process.Start(bcExe, "\"" + files[0] + "\" \"" + files[1] + "\"")?.Dispose();
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Beyond Compare konnte nicht gestartet werden");
                    MessageBox.Show(f, "Beyond Compare could not be started: " + ex.Message, "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            a.Items.AddRange(sources.ToArray());
            b.Items.AddRange(sources.ToArray());
            a.SelectedItem = first;
            b.SelectedItem = second;
            // "Same SR" / "Same Encoder": die Liste von target zeigt nur Staende, die zu other passen (in beide Richtungen);
            // vorgewaehlt bleibt target, sonst der erste andere Stand (z.B. der Standard)
            bool filtering = false;
            void Refilter(FlexComboBox target, FlexComboBox otherBox)
            {
                if (!(otherBox.SelectedItem is CompareSource x)) return;
                var keep = target.SelectedItem as CompareSource;
                var items = sources.Where(s => !sameSr.Checked || s.Sr == x.Sr).Where(s => !sameEnc.Checked || s.Encoder == x.Encoder).ToList();
                filtering = true;
                target.Items.Clear();
                target.Items.AddRange(items.ToArray());
                target.SelectedItem = keep != null && items.Contains(keep) ? keep : items.FirstOrDefault(s => s != x) ?? x;
                filtering = false;
            }
            void Copy(bool aToB)
            {
                if (!(a.SelectedItem is CompareSource x) || !(b.SelectedItem is CompareSource y)) return;
                CompareSource from = aToB ? x : y, to = aToB ? y : x;
                var values = CompareRows(from.Values, to.Values);
                var names = grid.SelectedRows.Cast<DataGridViewRow>().Select(r => (string)r.Cells[0].Value).ToList();
                var skipped = new List<string>();
                foreach (var r in values.Where(r => names.Contains(r.Item1) && r.Item2 != r.Item3))
                    if (!TrySetCompareValue(to, r.Item1, r.Item2, out string error)) skipped.Add(error);
                message.Text = names.Count == 0 ? "Select the rows to copy first." : skipped.Count == 0 ? "" : "Not copied: " + string.Join("; ", skipped);
                Fill();
            }
            // Gespeichertes Profil loeschen (Datei in userdata); ein Standardwert gilt danach wieder
            void ReloadSources()
            {
                var fresh = CompareSources(out var nf, out var ns);
                if (fresh.Count == 0) { f.Close(); return; }
                sources.Clear();
                sources.AddRange(fresh);
                a.Items.Clear();
                a.Items.AddRange(sources.ToArray());
                a.SelectedItem = nf;   // die Auswahl von A filtert B
                b.SelectedItem = ns;
            }
            void DeleteStored(FlexComboBox box)
            {
                if (!(box.SelectedItem is CompareSource d) || d.Key == null && d.DefaultKey == null) return;
                if (sources.Any(x => x.Changed)) { message.Text = "Store the changed profiles first."; return; }
                if (d.Key == null)
                {
                    // Standardwert: Datei im Repo und die Kopie neben der exe
                    if (MessageBox.Show(f, "Delete the shipped default \"" + d.Text + "\" (" + d.DefaultKey + ")?\nThe file leaves sources\\defaults\\profiles; git shows the deletion.\nA stored profile with the same key stays.",
                            "Delete default", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    try
                    {
                        PlutoProfileSettings.Delete(PlutoProfileSettings.RepoDefaultsDir, d.DefaultKey);
                        PlutoProfileSettings.Delete(PlutoProfileSettings.DefaultsDir, d.DefaultKey);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Standardwert {Key} konnte nicht geloescht werden", d.DefaultKey);
                        message.Text = "The default could not be deleted (see log).";
                        return;
                    }
                    Log.Information("Standardwert {Key} aus dem Vergleich geloescht", d.DefaultKey);
                    RefreshProfileLabels();
                    ReloadSources();
                    message.Text = "Deleted: " + d.Text;
                    return;
                }
                var defaults = PlutoProfileSettings.LoadDefaults();
                bool hasButton = ProfileButtonIds(d.Encoder).Any(id => id + "|" + d.Encoder == d.Key);
                string question = "Delete the stored profile \"" + d.Text + "\" (" + d.Key + ")?"
                    + (defaults.ContainsKey(d.Key) ? "\nThe default of this profile applies again." : "")
                    + (hasButton ? "\nIts profile button stays and shows red until a profile is stored again." : "");
                if (MessageBox.Show(f, question, "Delete profile", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                if (!StoreProfile(d.Key, null)) { message.Text = "The profile could not be deleted (see log)."; return; }
                Log.Information("Profil {Key} aus dem Vergleich geloescht", d.Key);
                RefreshProfileLabels();
                ReloadSources();
                message.Text = "Deleted: " + d.Text;
            }
            delA.Click += (s, ev) => DeleteStored(a);
            delB.Click += (s, ev) => DeleteStored(b);
            toB.Click += (s, ev) => Copy(true);
            toA.Click += (s, ev) => Copy(false);
            store.Click += (s, ev) =>
            {
                message.Text = StoreCompareChanges(sources) ? "" : "A profile could not be stored (see log).";
                Fill();
            };
            grid.CurrentCellDirtyStateChanged += (s, ev) => { if (grid.CurrentCell is DataGridViewComboBoxCell && grid.IsCurrentCellDirty) grid.EndEdit(); };
            grid.DataError += (s, ev) => ev.ThrowException = false;
            grid.CellEndEdit += (s, ev) =>
            {
                if (ev.ColumnIndex < 1 || !((ev.ColumnIndex == 1 ? a : b).SelectedItem is CompareSource source)) return;
                string name = (string)grid.Rows[ev.RowIndex].Cells[0].Value, text = Convert.ToString(grid.Rows[ev.RowIndex].Cells[ev.ColumnIndex].Value);
                var before = CompareRows(source.Values, source.Values).First(r => r.Item1 == name).Item2;
                if (text == before) return;
                message.Text = TrySetCompareValue(source, name, text, out string error) ? "" : error;
                // erst nach dem Ereignis neu fuellen (das Raster steckt noch in der Zelle)
                f.BeginInvoke((Action)Fill);
            };
            f.FormClosing += (s, ev) =>
            {
                grid.EndEdit();
                if (!sources.Any(x => x.Changed)) return;
                var answer = MessageBox.Show(f, "Store the changed profiles?", "Pluto", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel || answer == DialogResult.Yes && !StoreCompareChanges(sources)) ev.Cancel = true;
            };
            a.SelectedIndexChanged += (s, ev) => { if (filtering) return; Refilter(b, a); Fill(); };
            b.SelectedIndexChanged += (s, ev) => { if (filtering) return; Refilter(a, b); Fill(); };
            sameSr.CheckedChanged += (s, ev) => { Refilter(b, a); Refilter(a, b); Fill(); };
            sameEnc.CheckedChanged += (s, ev) => { Refilter(b, a); Refilter(a, b); Fill(); };
            onlyDiff.CheckedChanged += (s, ev) => Fill();

            f.Controls.AddRange(new Control[] { new Label { Text = "A", Left = 12, Top = 15, AutoSize = true }, a, delA, sameSr, sameEnc, new Label { Text = "B", Left = 393, Top = 15, AutoSize = true }, b, delB, onlyDiff, bc, summary, grid, toB, toA, store, message });
            DarkTheme.ApplyDialog(f);
            Fill();
            f.Shown += (s, ev) => grid.ClearSelection();
            return f;
        }
    }
}
