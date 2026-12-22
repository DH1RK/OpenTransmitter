using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Fruehere Sammeldatei der Notizen (settings\opentransmitter_notes.json, RTF) - nur noch zur Uebernahme
    /// in die Profildateien, siehe MigrateNotes().</summary>
    public class ProfileNotes
    {
        /// <summary>Schluessel "Profil-ID|SR|Codec" (AV1 hat eigene Notizen), Wert = RTF.</summary>
        public SortedDictionary<string, string> Notes = new SortedDictionary<string, string>(StringComparer.Ordinal);
    }

    public partial class PlutoForm
    {
        private ComboBox _cmbStatus;
        private bool _showingStatus;
        private Button btnNotes;
        private Panel _notesPanel;
        private Label _notesTitle;
        private RichTextBox _notesBox;
        private string _notesKey;        // Schluessel des angezeigten Textes, null = noch kein Profil gewaehlt
        private bool _notesChanged;

        /// <summary>Freie Notizen und Status je Profil und Encoder stehen in der Profildatei. Button "REM" auf dem Rahmen von "Profile" und das Textfeld ueber dem Spektrum.</summary>
        private void InitNotes(Button rightOfRem)
        {
            btnNotes = AddSettingsActionButton("REM", rightOfRem.Left - ButtonMinWidth - 6, rightOfRem.Top, ButtonMinWidth, (s, e) => ToggleNotes());

            _notesPanel = new Panel { Left = _grpSpectrum.Left, Top = _grpSpectrum.Top + 20, Width = _grpSpectrum.Width, Height = _grpSpectrum.Height - 20, BackColor = _grpSpectrum.BackColor, BorderStyle = BorderStyle.FixedSingle, Visible = false };
            _notesTitle = new Label { Dock = DockStyle.Top, Height = 20, ForeColor = ThemeAccent, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            _notesBox = new RichTextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(48, 48, 48), ForeColor = ThemeText, Font = new Font(Font.FontFamily, 9.5f), DetectUrls = false, AcceptsTab = true };
            _notesBox.TextChanged += (s, e) => _notesChanged = true;
            _notesBox.Leave += (s, e) => SaveNote();
            _notesPanel.Controls.Add(_notesBox);
            _notesPanel.Controls.Add(_notesTitle);
            panelProfile.Controls.Add(_notesPanel);

            // Status des Profils auf dem oberen Rahmen von "Settings", links neben "Store Profile"; wird sofort gespeichert.
            _cmbStatus = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Left = btnSaveProfile.Left - 116, Top = btnSaveProfile.Top, Enabled = false };
            _cmbStatus.Items.AddRange(ProfileValues.States);
            _cmbStatus.SelectedIndexChanged += (s, e) =>
            {
                if (!_showingStatus) UpdateStoredProfile(_notesKey, p => p.Status = _cmbStatus.Text);
            };
            panelSettings.Controls.Add(_cmbStatus);
            _cmbStatus.Top += (btnSaveProfile.Height - _cmbStatus.Height) / 2;   // mittig zu den Buttons
            _cmbStatus.BringToFront();

            FormClosing += (s, e) => SaveNote();
            RefreshNotes();
        }

        private void ToggleNotes()
        {
            if (!_notesPanel.Visible && IsFolded(_grpSpectrum)) ToggleFold(_grpSpectrum);
            bool show = !_notesPanel.Visible;
            if (!show) SaveNote();
            _notesPanel.Visible = show;
            SetToggleImage(btnNotes, show);
            if (show)
            {
                _notesPanel.BringToFront();
                _notesBox.Focus();
            }
        }

        /// <summary>Nur Status oder Notiz eines gespeicherten Profils aendern - ungespeicherte Werte in der Maske bleiben aussen vor.</summary>
        private bool UpdateStoredProfile(string key, Action<ProfileValues> change)
        {
            if (key == null || !_profileSettings.Profiles.TryGetValue(key, out var stored)) return false;
            var copy = stored.Clone();
            change(copy);
            return StoreProfile(key, copy);
        }

        /// <summary>Uebernimmt die Notizen der frueheren Sammeldatei einmalig in die Profildateien und benennt sie um.</summary>
        private void MigrateNotes()
        {
            string path = System.IO.Path.Combine(UserData.Settings, "opentransmitter_notes.json");
            if (!System.IO.File.Exists(path)) return;
            try
            {
                var old = Newtonsoft.Json.JsonConvert.DeserializeObject<ProfileNotes>(System.IO.File.ReadAllText(path));
                bool all = true;
                using (var box = new RichTextBox())
                    foreach (var kv in old.Notes)
                    {
                        box.Rtf = kv.Value;
                        var lines = NoteLines(box.Text);
                        all &= UpdateStoredProfile(kv.Key, p => p.Notes = p.Notes.Concat(lines).ToArray());
                    }
                if (all) System.IO.File.Move(path, path + ".migrated");
                else Serilog.Log.Warning("Nicht alle Notizen aus {Path} uebernommen (Profil fehlt)", path);
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Notizen aus {Path} konnten nicht uebernommen werden", path);
            }
        }

        private static string[] NoteLines(string text)
        {
            text = text.Replace("\r", "").TrimEnd();
            return text.Length == 0 ? new string[0] : text.Split('\n');
        }

        private string NotesCodec()
        {
            return CurrentTemplateKey() ?? "-";   // Notizen gehoeren zum Profil der Variante
        }

        /// <summary>Nach Profil- oder Encoder-Wechsel: bisherigen Text sichern, den passenden laden.</summary>
        private void RefreshNotes()
        {
            if (_notesPanel == null) return;   // beim Aufbau der Maske noch nicht angelegt

            string key = _activeProfileMode == null ? null : PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, NotesCodec());
            if (key != _notesKey || key == null)
            {
                SaveNote();
                _notesKey = key;
                ShowStoredNote();
                _notesTitle.Text = key == null ? "REM: pick a profile first"
                    : "REM  " + _activeProfileMode + "  " + _activeProfileSr + " KS  " + (NotesCodec() == "-" ? "" : NotesCodec());
                _notesChanged = false;
            }
            MarkNotes();
        }

        /// <summary>Notiz und Status des angezeigten Profils aus dem Speicher in die Maske.</summary>
        private void ShowStoredNote()
        {
            ProfileValues stored = null;
            if (_notesKey != null) _profileSettings.Profiles.TryGetValue(_notesKey, out stored);
            _notesBox.Text = stored == null ? "" : string.Join("\n", stored.Notes);
            _notesBox.ReadOnly = stored == null;
            _showingStatus = true;
            _cmbStatus.SelectedItem = stored?.Status;
            if (stored == null) _cmbStatus.SelectedIndex = -1;
            _cmbStatus.Enabled = stored != null;
            _showingStatus = false;
        }

        private void SaveNote()
        {
            if (_notesKey == null || !_notesChanged) return;
            var lines = NoteLines(_notesBox.Text);
            if (!UpdateStoredProfile(_notesKey, p => p.Notes = lines)) return;
            _notesChanged = false;
            MarkNotes();
        }

        /// <summary>"REM" in Akzentfarbe: zu diesem Profil gibt es eine Notiz.</summary>
        private void MarkNotes()
        {
            btnNotes.ForeColor = _notesKey != null && _profileSettings.Profiles.TryGetValue(_notesKey, out var p) && p.Notes.Length > 0 ? ThemeAccent : Color.White;
        }
    }
}
