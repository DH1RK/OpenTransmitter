using Serilog;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Die Profil-Buttons (Tab "Profile"): Start/Stop und per Rechtsklick anlegen, aendern, loeschen.
    /// Ein Button ist "&lt;Modulation&gt;|&lt;SR&gt;"; dazu gehoert je Encoder eine Profildatei.</summary>
    public partial class PlutoForm
    {
        private static readonly string[] ShippedProfileButtons =
        {
            "16APSK 9/10|20", "16APSK 5/6|25", "16APSK 5/6|33", "8PSK 5/6|66", "8PSK 3/4|125", "16APSK 2/3|125",
            "QPSK 5/6|250", "8PSK 2/3|250", "QPSK 2/3|333", "QPSK 4/5|333", "8PSK 2/3|333", "QPSK 3/4|500",
            "QPSK 5/6|500", "QPSK 2/3|1000", "QPSK 2/3|1500",
        };

        /// <summary>Encoder, dessen Buttons gerade im Raster stehen.</summary>
        private string _shownButtonEncoder;

        private string ProfileButtonEncoder { get { return CurrentTemplateKey() ?? "HEVC"; } }   // Variante: Codec und Hardware

        /// <summary>Die gespeicherte Liste des Encoders ohne ungueltige und doppelte Eintraege. Ohne eigene Liste startet der
        /// Encoder mit der frueheren gemeinsamen Liste (sonst den mitgelieferten Buttons) und deren Plaetzen.</summary>
        private List<string> ProfileButtonIds(string encoder)
        {
            if (!_localSettings.ProfileButtonsByEncoder.TryGetValue(encoder, out var ids) || ids == null)
            {
                // neue Variante (Codec + Hardware): Liste und Plaetze der Standard-Variante des Codecs, sonst die fruehere gemeinsame Liste
                string codec = EncoderHardware.CodecOf(encoder);
                bool copy = encoder != codec && _localSettings.ProfileButtonsByEncoder.TryGetValue(codec, out var basis) && basis != null;
                ids = copy ? _localSettings.ProfileButtonsByEncoder[codec].ToList() : (_localSettings.ProfileButtons ?? ShippedProfileButtons.ToList()).ToList();
                _localSettings.ProfileButtonsByEncoder[encoder] = ids;
                _localSettings.ProfileCellsByEncoder[encoder] = new Dictionary<string, int>(copy ? ProfileCellsOf(codec) : _localSettings.ProfileCells);
                if (encoder != codec) CopyProfilesToVariant(ids, codec, encoder);
            }
            return ids.Where(id => id != null && id.Split('|').Length == 2 && int.TryParse(id.Split('|')[1], out _))
                .Distinct().Take(ProfileColumns * ProfileRows).ToList();
        }

        /// <summary>Neue Variante: fehlende Profile als Kopie der Standard-Variante des Codecs (Status "New", ohne Notizen);
        /// der Preset bleibt in der Form des Codecs, die Umrechnung auf die Hardware macht EncoderHardware.Preset beim Senden.</summary>
        private void CopyProfilesToVariant(List<string> ids, string codec, string variant)
        {
            if (_profileSettings == null) return;
            foreach (var id in ids)
            {
                var parts = id.Split('|');
                string from = PlutoProfileSettings.Key(parts[0], parts[1], codec), to = PlutoProfileSettings.Key(parts[0], parts[1], variant);
                if (_profileSettings.Profiles.ContainsKey(to) || !_profileSettings.Profiles.TryGetValue(from, out var values)) continue;
                var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<ProfileValues>(Newtonsoft.Json.JsonConvert.SerializeObject(values));
                copy.Status = ProfileValues.States[0];
                copy.Notes = new string[0];
                try { PlutoProfileSettings.Save(PlutoProfileSettings.UserDir, to, copy); _profileSettings.Profiles[to] = copy; }
                catch (Exception ex) { Log.Error(ex, "Profil {Key} konnte nicht angelegt werden", to); }
            }
        }

        private Dictionary<string, int> ProfileCellsOf(string encoder)
        {
            if (!_localSettings.ProfileCellsByEncoder.TryGetValue(encoder, out var cells) || cells == null)
                _localSettings.ProfileCellsByEncoder[encoder] = cells = new Dictionary<string, int>();
            return cells;
        }

        /// <summary>Raster auf die Buttons des gewaehlten Encoders umbauen (ohne Beschriften; das macht ShowProfileButtons).</summary>
        private void BuildProfileButtons(string encoder)
        {
            foreach (var old in _srProfileButtons.ToList())
            {
                if (old == _activeProfileButton) _activeProfileButton = null;
                old.Parent?.Controls.Remove(old);
                old.ContextMenuStrip = null;
                _slowTip.SetToolTip(old, null);
                old.Dispose();
            }
            _srProfileButtons.Clear();
            _shownButtonEncoder = encoder;
            foreach (var id in ProfileButtonIds(encoder))
            {
                var parts = id.Split('|');
                var button = AddSrProfileButton(_profileGrid, parts[0], parts[1]);
                button.ContextMenuStrip = ProfileButtonMenu(button);
            }
            // gespeicherte Felder zuerst, die uebrigen auf die naechsten freien
            var cells = ProfileCellsOf(encoder);
            var used = new HashSet<int>();
            var rest = new List<Button>();
            foreach (var b in _srProfileButtons)
                if (cells.TryGetValue((string)b.Tag, out int cell) && cell >= 0 && cell < ProfileColumns * ProfileRows && used.Add(cell)) _profileGrid.Place(b, cell);
                else rest.Add(b);
            int next = 0;
            foreach (var b in rest)
            {
                while (used.Contains(next)) next++;
                used.Add(next);
                _profileGrid.Place(b, next);
            }
            _profileGrid.Arrange();
            FitSrButtons();
        }

        /// <summary>Nach einem Encoder-Wechsel: die Buttons dieses Encoders zeigen und beschriften.</summary>
        private void ShowProfileButtons()
        {
            string encoder = ProfileButtonEncoder;
            if (encoder == _shownButtonEncoder) return;
            BuildProfileButtons(encoder);
            RefreshProfileLabels();
        }

        /// <summary>Ein/Aus: der aktive Button stoppt, jeder andere loest den aktiven ab.</summary>
        private void ProfileButtonClicked(Button button)
        {
            if (_activeProfileButton == button)
            {
                _activeProfileButton = null;
                SetToggleImage(button, false);
                Call_FFMPEG(false);
                return;
            }
            if ((ModifierKeys & Keys.Control) != 0 && !_programmaticClick)
            {
                LoadProfileOnly(button);
                return;
            }
            var id = ((string)button.Tag).Split('|');
            if (WarnIfEncoderSettingsMissing(id[0], id[1])) return;
            DeactivatePreviousProfile(button);
            SetToggleImage(button, true);
            ApplyProfile(id[0], id[1]);
            bool failed = Call_FFMPEG(true);
            PushToPluto();
            if (failed) SetToggleImage(button, false);
        }

        /// <summary>Nur laden (Werte, Notizen, Basis fuer die gelbe Markierung): nichts starten und nichts an die Box schicken.
        /// Strg+Klick auf den Button oder Eintrag im Rechtsklick-Menue.</summary>
        private void LoadProfileOnly(Button button)
        {
            if (_activeProfileButton != null)
            {
                MessageBox.Show(this, "A profile is running - stop it first, then you can load another one without starting.", "Profile", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var id = ((string)button.Tag).Split('|');
            if (WarnIfEncoderSettingsMissing(id[0], id[1])) return;
            ApplyProfile(id[0], id[1]);
            RefreshProfileLabels();
            FlashButtonActive(button);
            Log.Information("Profil {Mode} {Sr} KS geladen (nicht gestartet)", id[0], id[1]);
        }

        private ContextMenuStrip ProfileGridMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Add...", null, (s, e) => EditProfileButton(null));
            menu.Items.Add("Reorga", null, (s, e) => SetReorga(_profileGrid, _btnProfileReorga, true));
            return menu;
        }

        private ContextMenuStrip ProfileButtonMenu(Button button)
        {
            var menu = new ContextMenuStrip();
            var load = new ToolStripMenuItem("Load w/o engine start", null, (s, e) => LoadProfileOnly(button)) { ShortcutKeyDisplayString = "Ctrl+Button" };
            menu.Items.Add(load);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Edit...", null, (s, e) => EditProfileButton(button));
            menu.Items.Add("Add...", null, (s, e) => EditProfileButton(null, button));
            menu.Items.Add("Delete", null, (s, e) => DeleteProfileButton(button));
            menu.Items.Add("Reorga", null, (s, e) => SetReorga(_profileGrid, _btnProfileReorga, true));
            return menu;
        }

        private bool ProfileButtonBusy(Button button)
        {
            if (button != _activeProfileButton) return false;
            MessageBox.Show(this, "This profile is running - stop it first.", "Profile", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        private void SaveProfileButtons()
        {
            _localSettings.ProfileButtonsByEncoder[_shownButtonEncoder ?? ProfileButtonEncoder] = _srProfileButtons.Select(b => (string)b.Tag).ToList();
            SaveProfileCells();
        }

        /// <summary>Das Profil des Buttons ist nicht mehr gewaehlt (Button geaendert oder geloescht).</summary>
        private void ForgetActiveProfile(string id)
        {
            if (_activeProfileMode == null || _activeProfileMode + "|" + _activeProfileSr != id) return;
            SaveNote();
            _activeProfileMode = _activeProfileSr = null;
            RefreshNotes();
        }

        /// <summary>Nimmt nur den Button weg; die Profildateien bleiben und gelten wieder, wenn er neu angelegt wird.</summary>
        private void DeleteProfileButton(Button button)
        {
            if (ProfileButtonBusy(button)) return;
            if (MessageBox.Show(this, "Delete the button \"" + button.Text + "\"?\nIts stored settings stay on disk; adding the same symbol rate and mode again brings them back.",
                    "Profile", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            ForgetActiveProfile((string)button.Tag);
            _srProfileButtons.Remove(button);
            button.Parent.Controls.Remove(button);
            button.ContextMenuStrip = null;
            button.Dispose();
            SaveProfileButtons();
            RefreshProfileLabels();
        }

        /// <summary>button null = neuer Button (Vorgabe "Copy from": near bzw. das gewaehlte Profil).</summary>
        private void EditProfileButton(Button button, Button near = null)
        {
            if (button != null && ProfileButtonBusy(button)) return;
            if (button == null && _srProfileButtons.Count >= ProfileColumns * ProfileRows)
            {
                MessageBox.Show(this, "All " + ProfileColumns * ProfileRows + " places are taken - delete a button first.", "Profile", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (button == null && near == null)
                near = _srProfileButtons.FirstOrDefault(b => (string)b.Tag == _activeProfileMode + "|" + _activeProfileSr) ?? _srProfileButtons.FirstOrDefault();

            string oldId = button == null ? null : (string)button.Tag;
            var shown = ((string)(button ?? near)?.Tag ?? "QPSK 3/4|500").Split('|');
            // Edit zeigt die Modulation, die der Button gerade sendet (gespeichert), nicht nur seine Kennung
            string encoder = ProfileButtonEncoder;
            if (_profileSettings.Profiles.TryGetValue(PlutoProfileSettings.Key(shown[0], shown[1], encoder), out var current) && !string.IsNullOrEmpty(current.Mode))
                shown[0] = current.Mode;

            string sr, mode, source;
            using (var f = new Form { Text = button == null ? "New profile button" : "Edit profile button", ClientSize = new Size(360, button == null ? 186 : 146), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false })
            {
                FlexComboBox Row(string caption, int top, object[] items, string selected)
                {
                    f.Controls.Add(new Label { Text = caption, Left = 12, Top = top + 3, AutoSize = true });
                    var box = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 140, Top = top, Width = 205 };
                    box.Items.AddRange(items);
                    box.SelectedItem = selected;
                    f.Controls.Add(box);
                    return box;
                }
                var cmbSr = Row("Symbol rate [KS]", 12, CmbDatvSr.Items.Cast<object>().ToArray(), shown[1]);
                var cmbMode = Row("DATV mode", 46, DatvModeItems.Cast<object>().ToArray(), shown[0]);
                FlexComboBox cmbSource = null;
                var sources = _srProfileButtons.ToList();
                if (button == null)
                {
                    cmbSource = Row("Copy settings from", 80, sources.Select(b => (object)b.Text).ToArray(), null);
                    cmbSource.SelectedIndex = near == null ? -1 : sources.IndexOf(near);
                }
                var ok = new FlexButton { Text = "OK", Left = 175, Top = f.ClientSize.Height - 40, Width = 80, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new FlexButton { Text = "Cancel", Left = 265, Top = ok.Top, Width = 80, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { ok, cancel });
                // Doppelte Buttons schon im Dialog sperren, nicht erst nach OK melden
                var taken = new Label { Left = 12, Top = ok.Top - 28, AutoSize = true };
                f.Controls.Add(taken);
                void Check(object s = null, EventArgs e = null)
                {
                    string chosen = cmbMode.SelectedItem + "|" + cmbSr.SelectedItem;
                    bool exists = _srProfileButtons.Any(b => b != button && (string)b.Tag == chosen);
                    taken.Text = exists ? "This button already exists - pick another rate or mode." : "";
                    ok.Enabled = !exists && cmbSr.SelectedItem != null && cmbMode.SelectedItem != null;
                }
                cmbSr.SelectedIndexChanged += Check;
                cmbMode.SelectedIndexChanged += Check;
                Check();
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                DarkTheme.ApplyDialog(f);
                taken.ForeColor = Color.Orange;
                if (f.ShowDialog(this) != DialogResult.OK || cmbSr.SelectedItem == null || cmbMode.SelectedItem == null) return;
                sr = cmbSr.SelectedItem.ToString();
                mode = cmbMode.SelectedItem.ToString();
                source = button != null ? oldId : cmbSource.SelectedIndex < 0 ? null : (string)sources[cmbSource.SelectedIndex].Tag;
            }

            string id = mode + "|" + sr;
            // nur die Modulation geaendert, die der Button ohnehin sendet: nichts zu tun
            if (button != null && sr == shown[1] && mode == shown[0]) return;
            bool stored = id != oldId && _profileSettings.Profiles.ContainsKey(PlutoProfileSettings.Key(mode, sr, encoder));
            if (button != null && stored && MessageBox.Show(this, "There are stored settings for " + sr + " KS " + mode + " from an earlier button.\nOverwrite them?",
                    "Profile", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            try
            {
                if (button != null) ForgetActiveProfile(oldId);
                if (source != null) CopyProfile(source, mode, sr, button != null, encoder);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Profil {Id} konnte nicht angelegt werden", id);
                MessageBox.Show(this, "The profile could not be stored:\n" + ex.Message, "Profile", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (button == null)
            {
                button = AddSrProfileButton(_profileGrid, mode, sr);
                button.ContextMenuStrip = ProfileButtonMenu(button);
                int free = Enumerable.Range(0, ProfileColumns * ProfileRows).First(c => _srProfileButtons.All(b => b == button || _profileGrid.CellOf(b) != c));
                _profileGrid.Place(button, free);
                _profileGrid.Arrange();   // Place merkt nur das Feld; ohne Arrange liegt der Button verdeckt links oben
            }
            else button.Tag = id;
            SaveProfileButtons();
            RefreshProfileLabels();
        }

        /// <summary>Das Profil des Encoders von "source" unter der neuen Kennung speichern (jeder Encoder hat eigene Buttons).
        /// move = Edit (die alte Datei entfaellt, eine vorhandene am Ziel wird ersetzt); sonst bleibt eine vorhandene am Ziel unveraendert.</summary>
        private void CopyProfile(string source, string mode, string sr, bool move, string encoder)
        {
            var from = source.Split('|');
            foreach (var codec in new[] { encoder })
            {
                string oldKey = PlutoProfileSettings.Key(from[0], from[1], codec), key = PlutoProfileSettings.Key(mode, sr, codec);
                if (!move && _profileSettings.Profiles.ContainsKey(key)) continue;
                if (!_profileSettings.Profiles.TryGetValue(oldKey, out var values)) continue;

                var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<ProfileValues>(Newtonsoft.Json.JsonConvert.SerializeObject(values));
                copy.Mode = mode;
                if (!move) { copy.Status = ProfileValues.States[0]; copy.Notes = new string[0]; }   // ungeprueft
                else if (mode != values.Mode || sr != from[1]) copy.Status = ProfileValues.States[1];

                PlutoProfileSettings.Save(PlutoProfileSettings.UserDir, key, copy);
                _profileSettings.Profiles[key] = copy;
                if (move && oldKey != key)
                {
                    PlutoProfileSettings.Delete(PlutoProfileSettings.UserDir, oldKey);
                    _profileSettings.Profiles.Remove(oldKey);
                }
            }
        }
    }
}
