using NAudio.CoreAudioApi;
using Serilog;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace DH1RK
{
    /// <summary>Profile anwenden, speichern, zuruecksetzen; geaenderte Werte markieren.</summary>
    public partial class PlutoForm
    {
        /// <summary>Sorgt dafuer, dass immer nur ein Sendeprofil aktiv ist: war beim Klick auf
        /// <paramref name="clicked"/> ein anderes Profil aktiv, wird dessen Button per PerformClick()
        /// nochmal geklickt - das laeuft exakt durch den normalen Stop-Zweig des jeweiligen Handlers
        /// (Flag zuruecksetzen, Toggle-Bild aus, Call_FFMPEG(false)), bevor das neue Profil startet.</summary>
        private void DeactivatePreviousProfile(Button clicked)
        {
            if (_activeProfileButton != null && _activeProfileButton != clicked)
                ClickProfileButton(_activeProfileButton);

            _activeProfileButton = clicked;
        }

        /// <summary>Kennung des aktiven Encoders ("H264"/"HEVC"/"VVC"/"AV1") als Teil des Profil-Schluessels in
        /// <see cref="PlutoProfileSettings"/>; null, wenn keiner gewaehlt ist. Jeder Encoder hat eigene
        /// Profile, nichts wird geteilt.</summary>
        private string CurrentEncoderName()
        {
            if (Btn_Status_H264) return "H264";
            if (Btn_Status_HEVC) return "HEVC";
            if (Btn_Status_VVC) return "VVC";
            if (Btn_Status_AV1) return "AV1";
            return null;
        }

        // Profil-ID (Default-Modulation + SR, siehe PlutoProfileSettings) des zuletzt geklickten Profils -
        // Ziel von "Save". Wird bei jedem Profilklick gesetzt, damit Save/DEF nie ein anderes Profil treffen.
        private string _activeProfileMode, _activeProfileSr;

        /// <summary>Waehlt das Profil (ID = Default-Modulation + SR) und uebernimmt Modulation/FEC und die
        /// Werte aus der Profildatei des aktiven Encoders in
        /// "Einstellungen" (danach gelten sie als Basis fuer die gelbe Aenderungs-Markierung, siehe
        /// CaptureProfileBaseline). Fehlt dort ein Eintrag (siehe WarnIfEncoderSettingsMissing), gilt die ID-Modulation und die uebrigen Felder bleiben.</summary>
        private void ApplyProfile(string modeText, string sr)
        {
            _activeProfileMode = modeText;
            _activeProfileSr = sr;
            RefreshNotes();
            if (_btnSetDrvDelta != null) _btnSetDrvDelta.Enabled = true;
            GuardSettingsFromDevice();
            if (_keepUiValues) { Init_Paramaters(); return; }

            string encoder = CurrentEncoderName();
            ProfileValues p = null;
            if (encoder != null)
                _profileSettings.Profiles.TryGetValue(PlutoProfileSettings.Key(modeText, sr, CurrentTemplateKey()), out p);

            CmbDatvMode.SelectedItem = !string.IsNullOrEmpty(p?.Mode) ? p.Mode : modeText;
            CmbDatvSr.SelectedItem = sr;

            if (p != null)
            {
                CmbAudioSr.SelectedItem = p.AudioSr;
                CmbAudioBr.SelectedItem = p.AudioBr;
                CmbVideoSize.SelectedItem = p.VideoSize;
                CmbDatvRolloff.SelectedItem = p.Rolloff;
                SetNud(NudDrv, EffectiveDrv(p.Drv));
                SetNud(NudGop, p.Gop);
                SetNud(NudVideoUsage, p.VideoUsage);
                SetNud(NudFps, p.Fps);
                SetNud(NudPcrPeriod, p.PcrPeriod);
                SetNud(NudPatPeriod, SecToMs(p.PatPeriod));
                SetNud(NudAudioDelay, SecToMs(p.AudioDelay));
                SetNud(NudQf, p.Qf);
                ChkPilots.Checked = p.Pilots;
                ChkShortFrame.Checked = p.ShortFrame;
            }

            ChkStereo.Checked = p?.AudioChannels == 2;   // wie die Latenz-Werte: ohne Eintrag Mono
            CmbAudioCodec.SelectedItem = p?.AudioCodec ?? ProfileValues.DefaultAudioCodec;
            ApplyLatencyValues(p, encoder);   // immer (nach FPS), auch ohne Eintrag
            ApplyEncoderFormat(p, encoder);

            Init_Paramaters();
            CaptureProfileBaseline();
            UpdateAudioChoices();   // nach der Basis: ein unpassender Profilwert wird rot
        }

        /// <summary>Latenz-Felder aus dem Profil-Eintrag setzen; ohne Eintrag bzw. ohne Wert gilt der Standard des Encoders,
        /// nicht der Wert des vorigen Profils oder Encoders.</summary>
        private void ApplyLatencyValues(ProfileValues p, string encoder)
        {
            SetNud(NudLookahead, p?.Lookahead ?? (int)NudFps.Value);
            bool av1 = encoder == "AV1";   // eigenes Feld fuer AV1
            SetNud(NudMaxDelay, av1 ? ProfileValues.DefaultMaxDelay : p?.MaxDelay ?? ProfileValues.DefaultMaxDelayFor(encoder));
            SetNud(NudAv1Delay, av1 ? p?.MaxDelay ?? ProfileValues.DefaultMaxDelayAv1 : ProfileValues.DefaultMaxDelayAv1);
            SetNud(NudBufSize, p?.BufSize ?? ProfileValues.DefaultBufSize);
            SetNud(NudVvcGopSize, (p?.VvcGopSize ?? ProfileValues.DefaultVvcGopSize) < 24 ? 16 : 32);
        }

        private string _profilePreset;   // -preset aus der Profildatei (kein Feld in der Maske)

        /// <summary>Pixelformat und Preset aus dem Profil, ohne Eintrag der Standard des Encoders. H264/VVC/AV1: Auswahl gesperrt.</summary>
        private void ApplyEncoderFormat(ProfileValues p, string encoder)
        {
            _profilePreset = p?.Preset ?? ProfileValues.DefaultPresetFor(encoder);
            if (_cmbPixFmt == null) return;
            UpdatePixelFormatChoices();
            bool fixedFormat = encoder == "H264" || encoder == "VVC" || encoder == "AV1";   // H.264 nur 4:2:0 8 Bit
            string format = fixedFormat ? null : p?.PixelFormat;
            int index = Array.IndexOf(PixFmtLabels, format ?? ProfileValues.DefaultPixelFormatFor(encoder));
            _cmbPixFmt.SelectedIndex = Math.Max(0, index < _cmbPixFmt.Items.Count ? index : index % 2);
            _cmbPixFmt.Enabled = !fixedFormat;
        }

        /// <summary>H264/HEVC (und ohne Encoder): Lookahead/Delay/Buffer; VVC: GopSize/Delay; AV1: eigenes Delay. Ausgeblendet statt
        /// gesperrt, weil gesperrte NumericUpDown im dunklen Design hell werden.</summary>
        private void UpdateLatencyRow()
        {
            RefreshNotes();   // Notizen sind je Codec
            ShowHardware();
            UpdateAudioChoices();
            void Show(NumericUpDown nud, bool visible) { nud.Visible = _latencyLabels[nud].Visible = visible; }
            bool nvencFields = !Btn_Status_VVC && !Btn_Status_AV1;
            Show(NudLookahead, nvencFields && HardwareFor(CurrentEncoderName() ?? "HEVC") == "NVIDIA");   // nur NVENC
            Show(NudBufSize, nvencFields);
            Show(NudVvcGopSize, Btn_Status_VVC);
            Show(NudMaxDelay, !Btn_Status_AV1);
            Show(NudAv1Delay, Btn_Status_AV1);
        }

        /// <summary>Wert in den Bereich des NumericUpDown klemmen - eine handeditierte JSON-Datei darf
        /// nicht per ArgumentOutOfRangeException den Profilklick abbrechen.</summary>
        private static decimal SecToMs(decimal seconds) => Math.Round(seconds * 1000m);

        private static void SetNud(NumericUpDown nud, decimal value)
        {
            nud.Value = Math.Max(nud.Minimum, Math.Min(nud.Maximum, value));
        }

        /// <summary>Aktuelle Werte aus "Einstellungen" als Profil-Eintrag (fuer Save und Default-Update).</summary>
        private ProfileValues ProfileValuesFromUi()
        {
            // Encoder-eigene Werte nur beim passenden Encoder (sonst null). Status und Notiz kommen aus dem gespeicherten Profil.
            SaveNote();
            string encoder = CurrentEncoderName();
            ProfileValues stored = null;
            if (encoder != null && _activeProfileMode != null)
                _profileSettings.Profiles.TryGetValue(PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, CurrentTemplateKey()), out stored);
            return new ProfileValues
            {
                Status = stored?.Status ?? ProfileValues.States[0],
                Notes = stored?.Notes ?? new string[0],
                Mode = CmbDatvMode.Text,
                AudioSr = CmbAudioSr.Text,
                AudioBr = CmbAudioBr.Text,
                AudioChannels = ChkStereo.Checked ? 2 : 1,
                AudioCodec = CmbAudioCodec.Text,
                VideoSize = CmbVideoSize.Text,
                PixelFormat = _cmbPixFmt.Text,
                Preset = _profilePreset ?? ProfileValues.DefaultPresetFor(encoder),
                Pilots = ChkPilots.Checked,
                ShortFrame = ChkShortFrame.Checked,
                Rolloff = CmbDatvRolloff.Text,
                Drv = ProfileDrv(stored),
                Gop = (int)NudGop.Value,
                VideoUsage = (int)NudVideoUsage.Value,
                Fps = (int)NudFps.Value,
                PcrPeriod = (int)NudPcrPeriod.Value,
                PatPeriod = NudPatPeriod.Value / 1000m,
                AudioDelay = NudAudioDelay.Value / 1000m,
                Qf = (int)NudQf.Value,
                MaxDelay = encoder == "AV1" ? NudAv1Delay.Value : NudMaxDelay.Value,
                Lookahead = EncoderHardware.UsesNvencFields(encoder) ? (int)NudLookahead.Value : (int?)null,
                BufSize = EncoderHardware.UsesNvencFields(encoder) ? NudBufSize.Value : (decimal?)null,
                VvcGopSize = encoder == "VVC" ? (int)NudVvcGopSize.Value : (int?)null,
            };
        }

        /// <summary>Button "Save" (links neben DEF): schreibt die aktuellen Werte aus "Einstellungen" -
        /// inkl. Modulation/FEC und Audio Delay - als Eintrag des zuletzt gewaehlten Profils fuer den
        /// aktiven Encoder in dessen Datei. Die SR bleibt fest (ID des Profil-Buttons).</summary>
        private void BtnSaveProfile_Click(object sender, EventArgs e)
        {
            string encoder = CurrentEncoderName();
            if (encoder == null || _activeProfileMode == null)
            {
                MessageBox.Show(this, "To store, pick a profile and an encoder (H264/HEVC/VVC/AV1) first.",
                    "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string key = PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, CurrentTemplateKey());
            // Save setzt "In work": bei neuen Profilen und immer, wenn sich Sendewerte geaendert haben
            // (sonst bliebe ein geaendertes Profil auf "Released" stehen).
            var values = ProfileValuesFromUi();
            if (!_profileSettings.Profiles.TryGetValue(key, out var previous) || previous.Status == ProfileValues.States[0] || !values.SameAs(previous))
                values.Status = ProfileValues.States[1];
            if (StoreProfile(key, values))
            {
                Log.Information("Profil {Key} gespeichert", key);
                ShowStoredNote();   // neu angelegtes Profil: Status und Notiz freigeben
                RefreshProfileLabels();
                CaptureProfileBaseline();
                FlashButtonActive((Button)sender);
                ShowStored();
            }
            else
            {
                MessageBox.Show(this, "The profile could not be stored (see log).",
                    "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>Profil im Speicher und in seiner Datei ersetzen; null = Datei loeschen.</summary>
        private bool StoreProfile(string key, ProfileValues values)
        {
            try
            {
                if (values == null)
                {
                    PlutoProfileSettings.Delete(PlutoProfileSettings.UserDir, key);
                    _profileSettings.Profiles.Remove(key);
                }
                else
                {
                    PlutoProfileSettings.Save(PlutoProfileSettings.UserDir, key, values);
                    _profileSettings.Profiles[key] = values;
                }
                ColorProfileButtons();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Profil {Key} konnte nicht gespeichert werden", key);
                return false;
            }
        }

        // SR-Profil-Buttons (Tag = "<ID-Modulation>|<SR>"): Beschriftung folgt der gespeicherten Modulation.
        private readonly List<Button> _srProfileButtons = new List<Button>();

        private Button AddSrProfileButton(ButtonGrid grid, string idMode, string sr)
        {
            // Beim Umordnen startet ein Mausklick nichts; "Stop" und "Apply + Start TX" loesen den Klick weiter aus.
            var btn = AddProfileButton(grid, ProfileLabel(idMode, sr), (s, e) => { if (!grid.Reorga || _programmaticClick) ProfileButtonClicked((Button)s); });
            btn.Tag = idMode + "|" + sr;
            _srProfileButtons.Add(btn);
            return btn;
        }

        /// <summary>"QPSK 5/6","500" -&gt; "500  5/6"; "8PSK 3/4","125" -&gt; "125 3/4 8P"; "16APSK ..." -&gt; "... 16A".</summary>
        private static string ProfileLabel(string modeText, string sr)
        {
            var parts = modeText.Split(new[] { ' ' }, 2);
            if (parts.Length != 2) return sr + " " + modeText;
            switch (parts[0])
            {
                case "QPSK": return sr + "  " + parts[1];
                case "8PSK": return sr + " " + parts[1] + " 8P";
                case "16APSK": return sr + " " + parts[1] + " 16A";
                default: return sr + " " + modeText;
            }
        }

        /// <summary>Beschriftet alle SR-Profil-Buttons mit der Modulation aus den Profil-Settings des aktiven
        /// Encoders (ohne Eintrag: ID-Modulation). Ein Stern markiert Profile, deren gespeicherte Werte vom
        /// Default (Defaults-Datei) abweichen. Nach Laden, Save, DEF und Encoder-Wechsel aufgerufen.</summary>
        private void RefreshProfileLabels()
        {
            string encoder = CurrentTemplateKey() ?? "HEVC";   // Variante: Codec und Hardware
            var defaults = PlutoProfileSettings.LoadDefaults();
            foreach (var btn in _srProfileButtons)
            {
                var id = ((string)btn.Tag).Split('|');
                string key = PlutoProfileSettings.Key(id[0], id[1], encoder);
                string mode = id[0];
                bool deviates = false;
                if (_profileSettings.Profiles.TryGetValue(key, out var p))
                {
                    if (!string.IsNullOrEmpty(p.Mode)) mode = p.Mode;
                    deviates = defaults.TryGetValue(key, out var d) && !p.SameAs(d);   // eigene Buttons haben keinen Default
                }
                btn.Text = ProfileLabel(mode, id[1]) + (deviates ? " *" : "");
            }
            ColorProfileButtons();
            FitSrButtons();
        }

        /// <summary>Schriftfarbe der SR-Profil-Buttons nach dem Status des Profils beim gewaehlten Encoder:
        /// "New" rot, "In work" orange, "Review" gelb, "Released" gruen. Hell genug fuer grau und blau.
        /// Ohne Profil: roter Button mit weisser Schrift.</summary>
        private void ColorProfileButtons()
        {
            if (_srProfileButtons.Count == 0) return;
            string encoder = CurrentTemplateKey() ?? "HEVC";   // Variante: Codec und Hardware
            foreach (var btn in _srProfileButtons)
            {
                var id = ((string)btn.Tag).Split('|');
                Color color = Color.White;
                bool stored = _profileSettings.Profiles.TryGetValue(PlutoProfileSettings.Key(id[0], id[1], encoder), out var p);
                if (btn is FlexButton flex) flex.Alarm = !stored;
                if (stored)
                    color = p.Status == ProfileValues.States[3] ? Color.FromArgb(120, 240, 120)
                        : p.Status == ProfileValues.States[2] ? Color.Yellow
                        : p.Status == ProfileValues.States[1] ? Color.Orange : Color.FromArgb(255, 120, 120);
                btn.ForeColor = color;
                _slowTip.SetToolTip(btn, id[1] + " kS/s, " + (stored && !string.IsNullOrEmpty(p.Mode) ? p.Mode : id[0])
                    + (stored ? "\nStatus: " + (string.IsNullOrEmpty(p.Status) ? ProfileValues.States[0] : p.Status) : "\nNo profile for this encoder yet")
                    + (btn.Text.EndsWith("*") ? "\n* = differs from the default" : "")
                    + "\nClick: load and start, click again: stop\nCtrl+click: load only, right-click: menu");
            }
        }

        /// <summary>Alle SR-Profil-Buttons so breit wie der laengste Text, hoechstens so breit wie ihr Feld.</summary>
        private void FitSrButtons()
        {
            if (_srProfileButtons.Count == 0) return;
            int width = _srProfileButtons.Max(b => FittedWidth(b));
            _srProfileButtons.ForEach(b => b.Width = width);
            var grid = (ButtonGrid)_srProfileButtons[0].Parent;
            _srProfileButtons.ForEach(b => b.Width = Math.Min(width, grid.CellWidth - 2));
            grid.Arrange();
        }

        /// <summary>Schreibt beim Start ins Log, welche gespeicherten Profile vom Default abweichen
        /// (Gegenstueck zum Stern am Button; Details per Dateivergleich der beiden JSON-Dateien).</summary>
        private void LogProfileDeviations()
        {
            var defaults = PlutoProfileSettings.LoadDefaults();
            foreach (var kv in _profileSettings.Profiles)
            {
                if (!(defaults.TryGetValue(kv.Key, out var d) && kv.Value.SameAs(d)))
                    Log.Information("Profil {Key} weicht vom Default ab", kv.Key);
            }
        }

        /// <summary>Hat ein Profil fuer den aktiven Encoder keinen Eintrag in den Profil-Settings, kaeme
        /// sonst ein Wert eines anderen Encoders oder Profils raus - statt das stillschweigend zu senden, hier abbrechen
        /// und warnen. Ein Eintrag entsteht per Button "Save". Rueckgabe true = abgebrochen (Aufrufer
        /// muss dann seinerseits sofort return machen, BEVOR Flag/Toggle-Bild/DeactivatePreviousProfile
        /// angefasst werden - nichts am bisherigen Zustand aendern).</summary>
        private bool WarnIfEncoderSettingsMissing(string modeText, string sr)
        {
            string encoder = CurrentEncoderName();
            if (encoder == null) return false;
            if (_profileSettings.Profiles.ContainsKey(PlutoProfileSettings.Key(modeText, sr, CurrentTemplateKey()))) return false;

            MessageBox.Show(this,
                $"There are no {encoder} settings for the profile \"{modeText} @ {sr}\" yet " +
                "(profile file missing or incomplete, see log) - not transmitting, otherwise " +
                "wrong values would be used. Pick the profile with another encoder, switch the encoder, " +
                "check the values on the \"Settings\" tab and press \"Store Profile\".",
                "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        /// <summary>Button "DEF": setzt das zuletzt gewaehlte Profil fuer den aktiven Encoder auf die
        /// Standardwerte aus defaults\profiles\ zurueck und laedt sie; ohne Default (selbst angelegte Buttons) aendert er
        /// nichts.</summary>
        private readonly System.Windows.Forms.Timer _defLongPressTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        private bool _defLongPressFired;

        /// <summary>Langer Druck (3 s) auf DEF: uebernimmt die aktuellen Werte aus "Einstellungen" als neuen
        /// Default des gewaehlten Profils/Encoders (Defaults-Datei neben der exe UND - falls vorhanden - im
        /// Repo, siehe PlutoProfileSettings.SaveDefaultEntry) und speichert sie zugleich als Profil, damit
        /// kein "*" uebrig bleibt.</summary>
        private void DefaultUpdateFromCurrent()
        {
            string encoder = CurrentEncoderName();
            if (encoder == null || _activeProfileMode == null)
            {
                MessageBox.Show(this, "To update the default, pick a profile and an encoder (H264/HEVC/VVC/AV1) first.",
                    "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string key = PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, CurrentTemplateKey());
            if (MessageBox.Show(this, $"Save the current values as new DEFAULT for \"{key}\"?\nThe previous default is overwritten.",
                    "Pluto", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            try
            {
                var values = ProfileValuesFromUi();
                values.Notes = new string[0];   // persoenliche Anmerkungen gehoeren nicht in die Standardwerte
                var written = PlutoProfileSettings.SaveDefaultEntry(key, values);
                StoreProfile(key, ProfileValuesFromUi());
                Log.Information("Default {Key} aktualisiert: {Files}", key, string.Join("; ", written));
                CaptureProfileBaseline();
                RefreshProfileLabels();
                FlashButtonActive(btnDefaultProfile);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Default {Key} konnte nicht gespeichert werden", key);
                MessageBox.Show(this, "The default could not be saved:\n" + ex.Message, "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void BtnDefaultProfile_Click(object sender, EventArgs e)
        {
            // Nach einem langen Druck (Default-Update) darf das anschliessende Click-Ereignis nicht
            // zusaetzlich das Profil zuruecksetzen.
            if (_defLongPressFired) { _defLongPressFired = false; return; }

            string encoder = CurrentEncoderName();
            if (encoder == null || _activeProfileMode == null)
            {
                MessageBox.Show(this, "To reset, pick a profile and an encoder (H264/HEVC/VVC/AV1) first.",
                    "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string key = PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, CurrentTemplateKey());
            var shipped = PlutoProfileSettings.LoadDefaults();
            if (!shipped.ContainsKey(key))
            {
                MessageBox.Show(this, $"There is no default for \"{key}\", nothing was changed.", "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, $"Reset profile \"{key}\" to the default values?\nStored changes are lost.",
                    "Pluto", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SaveNote();
            var def = shipped[key];
            if (_profileSettings.Profiles.TryGetValue(key, out var old)) def.Notes = old.Notes;   // Anmerkungen bleiben
            if (!StoreProfile(key, def))
            {
                MessageBox.Show(this, "The profile could not be stored (see log).",
                    "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Log.Information("Profil {Key} auf Defaults zurueckgesetzt", key);
            ApplyProfile(_activeProfileMode, _activeProfileSr);
            ShowStoredNote();
            RefreshProfileLabels();
            FlashButtonActive((Button)sender);
        }

        /// <summary>Button "Stop": beendet das aktive Profil. Laeuft ueber PerformClick() des aktiven
        /// Profil-Buttons, also exakt durch dessen normalen Stop-Zweig (Flag zurueck, Toggle-Bild aus,
        /// _activeProfileButton = null, Call_FFMPEG(false)) - die Anzeige am Button wird so zurueckgesetzt.</summary>
        private void BtnStopProfile_Click(object sender, EventArgs e)
        {
            ClickProfileButton(_activeProfileButton);
            if (sender is Button stop) FlashButtonActive(stop);   // Klick-Feedback wie bei Restart/Save (nicht beim Aufruf aus dem Reboot)
        }

        /// <summary>Loest den Click-Handler eines Profil-Buttons aus. PerformClick() tut nichts, wenn der Button
        /// nicht sichtbar ist (anderer Tab ausgewaehlt, z.B. Reboot im Tab Monitor) - dann blieb der Button aktiv und
        /// nur ffmpeg wurde hart beendet. OnClick wird deshalb direkt aufgerufen.</summary>
        private void ClickProfileButton(Button button)
        {
            if (button == null) return;
            _programmaticClick = true;
            try
            {
                typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                          .Invoke(button, new object[] { EventArgs.Empty });
            }
            finally { _programmaticClick = false; }
        }

        /// <summary>Button "Restart": startet ffmpeg des aktiven Profils neu - mit den Werten, die gerade
        /// in "Einstellungen" stehen (auch ungespeicherte, gelb markierte), OHNE das Profil neu zu laden.
        /// Der Profil-Button bleibt ein reiner Ein/Aus-Schalter. Pluto bekommt die Werte erneut (Mode).</summary>
        private void BtnRestartProfile_Click(object sender, EventArgs e)
        {
            if (_activeProfileButton == null)
            {
                MessageBox.Show(this, "No profile active - start a profile first.",
                    "Pluto", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // SR-Faktor/Raten aus Mode+SR neu ableiten (Mode kann von Hand geaendert worden sein).
            Init_Paramaters();
            Call_FFMPEG(false);
            bool failed = Call_FFMPEG(true);
            if (!failed) PushToPluto();
            FlashButtonActive((Button)sender);
        }

        // ---- Gelbe Markierung geaenderter "Einstellungen"-Felder: Vergleich mit der zuletzt geladenen/
        // gespeicherten Profil-Basis (CaptureProfileBaseline). Ohne gewaehltes Profil keine Markierung.
        private static readonly Color ThemeChanged = Color.FromArgb(120, 95, 0);
        private Control[] _profileFieldControls;
        private readonly Dictionary<Control, string> _profileBaseline = new Dictionary<Control, string>();
        private readonly Dictionary<Control, Color> _profileFieldNormalBack = new Dictionary<Control, Color>();

        private readonly ToolTip _nameTip = new ToolTip();
        private readonly Dictionary<NumericUpDown, ToolTip> _latencyTips = new Dictionary<NumericUpDown, ToolTip>();

        /// <summary>Jedes Feld zeigt als Tooltip seinen vollen Namen (Praefix = Herkunft).</summary>
        private void InitNameTooltips()
        {
            var names = new Dictionary<Control, string>
            {
                { CmbDatvMode, "PRF_Mode" }, { CmbDatvSr, "PRF_SymbolRate" }, { CmbAudioSr, "PRF_AudioSampleRate" }, { CmbAudioBr, "PRF_AudioBitRate" },
                { ChkStereo, "PRF_AudioChannels" }, { CmbAudioCodec, "PRF_AudioCodec" }, { CmbVideoSize, "PRF_VideoSize" }, { _cmbPixFmt, "PRF_PixelFormat" },
                { CmbDatvRolloff, "PRF_Rolloff" }, { ChkPilots, "PRF_Pilots" }, { ChkShortFrame, "PRF_ShortFrame" }, { NudDrv, "PRF_DRV + DEV_DrvDelta\n0 dB is the maximum of the device (tx/gain)" },
                { NudGop, "PRF_GOP" }, { NudVideoUsage, "PRF_VideoUsage" }, { NudFps, "PRF_FPS" }, { NudPcrPeriod, "PRF_PcrPeriod" },
                { NudPatPeriod, "PRF_PatPeriod" }, { NudAudioDelay, "PRF_AudioDelay" }, { NudQf, "PRF_Quantification" },
                { NudLookahead, "PRF_Lookahead" }, { NudMaxDelay, "PRF_MaxDelay" }, { NudAv1Delay, "PRF_MaxDelay" }, { NudBufSize, "PRF_BufSize" },
                { NudVvcGopSize, "PRF_VvcGopSize" }, { TxtVideoRateUsed, "CAL_VideoRate" }, { TxtTsRateUsed, "CAL_MuxRate" },
                { txtOpCall, "STA_Callsign" }, { txtProvName, "STA_Provider" }, { txtOpLocator, "STA_Locator" },
                { txtDeviceName, "DEV_Name" }, { txtMqttHost, "DEV_MqttHost" }, { txtPlutoIp, "DEV_InputIp" },
                { _cmbVideoDev, "SRC_VideoDevice" }, { _cmbAudioDev, "SRC_AudioDevice" }, { txtReceiverIp, "SRC_ReceiverIp" }, { txtMqttPort, "DEV_MqttPort" }, { txtEitPort, "OUT_EitPort" }, { txtTspPort, "OUT_TspPort" }, { txtTspPath, "SRC_TspPath" }, { txtVMixPort, "SRC_VMixPort" }, { txtLocalIp, "OUT_LocalIp" },
            };
            foreach (var pair in names.Where(x => x.Key != null))
            {
                var tip = _nameTip;
                string text = pair.Value;
                // Latenz-Felder haben schon einen Hinweistext: Name davor
                if (pair.Key is NumericUpDown latency && _latencyTips.TryGetValue(latency, out var own))
                {
                    tip = own;
                    text += "\n" + own.GetToolTip(latency);
                }
                tip.SetToolTip(pair.Key, text);
                foreach (Control child in pair.Key.Controls) tip.SetToolTip(child, text);   // NumericUpDown besteht aus Kind-Controls
            }
        }

        private void InitProfileDirtyTracking()
        {
            _profileFieldControls = new Control[]
            {
                CmbDatvMode, CmbAudioSr, CmbAudioBr, CmbAudioCodec, ChkStereo, CmbVideoSize, CmbDatvRolloff,
                NudDrv, NudGop, NudVideoUsage, NudFps, NudPcrPeriod, NudPatPeriod, NudAudioDelay, NudQf,
                NudLookahead, NudMaxDelay, NudBufSize, NudVvcGopSize, NudAv1Delay, _cmbPixFmt, ChkPilots, ChkShortFrame,
            };
            foreach (var c in _profileFieldControls)
            {
                var control = c;
                _profileFieldNormalBack[control] = control.BackColor;
                if (control is ComboBox cb) cb.SelectedIndexChanged += (s, e) => UpdateFieldChanged(control);
                else if (control is NumericUpDown nud) nud.ValueChanged += (s, e) => UpdateFieldChanged(control);
                else if (control is CheckBox chk) chk.CheckedChanged += (s, e) => UpdateFieldChanged(control);
            }
        }

        private void CaptureProfileBaseline()
        {
            foreach (var c in _profileFieldControls)
            {
                _profileBaseline[c] = FieldValue(c);
                UpdateFieldChanged(c);
            }
        }

        private static string FieldValue(Control c) => c is CheckBox chk ? chk.Checked.ToString() : c.Text;

        private void UpdateFieldChanged(Control c)
        {
            if (!_profileBaseline.ContainsKey(c)) return;
            PaintField(c);
        }

        /// <summary>
        /// Encoder-Auswahl (H264/HEVC/VVC/AV1), gegenseitig ausschliessend - erneuter Klick auf den aktiven
        /// Encoder waehlt ihn ab. Auch 5s nach dem Start automatisch aufgerufen, siehe SetupStartupTimer().
        /// </summary>
        internal void SelectEncoder(string which)
        {
            if (_activeProfileButton != null && _srProfileButtons.Count > 0)
            {
                MessageBox.Show(this, "A profile is running - stop it first, then change the encoder.", "Profile", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool wasActive =
                (which == "H264" && Btn_Status_H264) ||
                (which == "HEVC" && Btn_Status_HEVC) ||
                (which == "VVC" && Btn_Status_VVC) ||
                (which == "AV1" && Btn_Status_AV1);

            Btn_Status_H264 = false;
            Btn_Status_HEVC = false;
            Btn_Status_VVC = false;
            Btn_Status_AV1 = false;

            if (!wasActive)
            {
                if (which == "H264") Btn_Status_H264 = true;
                else if (which == "HEVC") Btn_Status_HEVC = true;
                else if (which == "VVC") Btn_Status_VVC = true;
                else if (which == "AV1") Btn_Status_AV1 = true;
            }
            if (!wasActive && _localSettings.LastEncoder != which)
            {
                _localSettings.LastEncoder = which;   // beim naechsten Start wieder
                _localSettingsManager.SaveSettings(_localSettings);
            }

            SetToggleImage(_btnH264, Btn_Status_H264);
            SetToggleImage(_btnHevc, Btn_Status_HEVC);
            SetToggleImage(_btnVvc, Btn_Status_VVC);
            SetToggleImage(_btnAv1, Btn_Status_AV1);

            UpdateLatencyRow();
            ShowProfileButtons();   // jeder Encoder hat eigene Buttons
            // Jeder Encoder hat eigene Profile: das gewaehlte Profil komplett neu laden, sonst blieben die Werte des vorigen
            // Encoders stehen und "Save" schriebe sie in die Datei des neuen. Ohne Eintrag nur dessen Standardwerte.
            ReloadProfileForVariant();
        }

        /// <summary>Nach Wechsel von Encoder oder Hardware: das gewaehlte Profil dieser Variante laden (jede Variante hat eigene Profile).</summary>
        private void ReloadProfileForVariant()
        {
            string encoder = CurrentEncoderName();
            if (encoder != null && _activeProfileMode != null
                && _profileSettings.Profiles.ContainsKey(PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, CurrentTemplateKey())))
                ApplyProfile(_activeProfileMode, _activeProfileSr);
            else
            {
                ApplyLatencyValues(null, encoder);
                ApplyEncoderFormat(null, encoder);
            }
            RefreshProfileLabels();
        }

        private void BtnLoc_Click(object sender, EventArgs e)
        {
            Btn_Status_LOCAL = !Btn_Status_LOCAL;
            SetToggleImage(_btnLoc, Btn_Status_LOCAL);
            UpdateLocInfo();
        }

        private Label _lblLocInfo;
        // Tooltips der Buttons der Gruppen "Encoder" und "Profile": erst nach 2 s, auch beim Wechsel auf den Nachbarn
        private readonly ToolTip _slowTip = new ToolTip { InitialDelay = 2000, ReshowDelay = 2000, AutoPopDelay = 20000 };

        /// <summary>Text neben "LOC" und Tooltip: wohin der TS geht (lokaler Player oder das gewaehlte Geraet).</summary>
        private void UpdateLocInfo()
        {
            if (_lblLocInfo == null || _btnLoc == null) return;
            string device = string.IsNullOrEmpty(_localSettings?.ActiveDevice) ? "device" : _localSettings.ActiveDevice;
            _lblLocInfo.Text = Btn_Status_LOCAL ? "TS to Local IP" : "TS to " + device;
            string tip = Btn_Status_LOCAL
                ? "LOC on: the transport stream goes to the local player (" + Local_IP + "), nothing is sent to the device.\nClick: back to " + device + "."
                : "LOC off: the transport stream goes to " + device + " (" + Pluto_IP + ").\nClick: send to the local player (" + Local_IP + ") instead.";
            _slowTip.SetToolTip(_btnLoc, tip);
            _slowTip.SetToolTip(_lblLocInfo, tip);
        }

        private void Init_Paramaters()
        {
            // ComboBox.SelectedItem feuert SelectedIndexChanged nur bei einer tatsaechlichen Aenderung -
            // wird ein Profil mit z.B. SR=500 als allererstes geklickt (CmbDatvSr steht dort schon per
            // Default auf "500"), bliebe SymbolRate sonst auf ihrem Default haengen. Deshalb hier immer
            // explizit aus dem aktuellen ComboBox-Inhalt neu ableiten, statt sich nur auf die Events zu
            // verlassen (siehe SymbolRate-Feld-Kommentar).
            Set_SR_FactorFromFEC(CmbDatvMode.Text);
            Set_SR(CmbDatvSr.Text);

            NudDrv.Value = (decimal)DRV;
            NudGop.Value = GOP;
            NudVideoUsage.Value = (decimal)VideoUsagePercent;
            NudFps.Value = FPS;
            NudQf.Value = QuantificationParameter;
            NudPcrPeriod.Value = PCR_period;
            NudPatPeriod.Value = SecToMs((decimal)PAT_period);
            SetNud(NudAudioDelay, SecToMs((decimal)AudioDelaySec));
            SetNud(NudLookahead, RcLookahead);
            SetNud(NudMaxDelay, MaxDelaySec);
            SetNud(NudBufSize, BufSizeSec);
            SetNud(NudVvcGopSize, VvcGopSize);
        }
    }
}
