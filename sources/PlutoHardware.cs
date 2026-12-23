using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Serilog;

namespace DH1RK
{
    /// <summary>
    /// Codec (H264/HEVC/VVC/AV1) und Hardware (SW/NVIDIA/AMD/Intel) ergeben den ffmpeg-Encoder und die Kommando-Vorlage.
    /// Profile gelten je Codec; die Vorlage der bisherigen Hardware heisst wie der Codec, die anderen "Codec_Hardware".
    /// </summary>
    public static class EncoderHardware
    {
        public static readonly string[] All = { "SW", "NVIDIA", "AMD", "Intel" };

        public static string Default(string codec) { return UsesNvencFields(codec) ? "NVIDIA" : "SW"; }

        /// <summary>H.264 und HEVC haben dieselben Profil-Felder (Lookahead, Buffer) und NVENC-Stufen als Preset.</summary>
        public static bool UsesNvencFields(string codec) { return codec == "H264" || codec == "HEVC"; }

        /// <summary>Name des ffmpeg-Encoders; null = die Kombination gibt es nicht.</summary>
        public static string FfmpegName(string codec, string hardware)
        {
            int i = Array.IndexOf(All, hardware);
            if (i < 0) return null;
            if (codec == "H264") return new[] { "libx264", "h264_nvenc", "h264_amf", "h264_qsv" }[i];
            if (codec == "HEVC") return new[] { "libx265", "hevc_nvenc", "hevc_amf", "hevc_qsv" }[i];
            if (codec == "AV1") return new[] { "libsvtav1", "av1_nvenc", "av1_amf", "av1_qsv" }[i];
            return codec == "VVC" && hardware == "SW" ? "libvvenc" : null;
        }

        public static string Key(string codec, string hardware) { return hardware == Default(codec) ? codec : codec + "_" + hardware; }
        public static string CodecOf(string key) { return key.Split('_')[0]; }
        public static string HardwareOf(string key) { var p = key.Split('_'); return p.Length > 1 ? p[1] : Default(p[0]); }

        /// <summary>Alle Vorlagen, je Codec die bisherige zuerst.</summary>
        public static string[] Keys
        {
            get
            {
                return PlutoProfileSettings.Encoders.SelectMany(c => All.Where(h => FfmpegName(c, h) != null)
                    .OrderBy(h => h == Default(c) ? 0 : 1).Select(h => Key(c, h))).ToArray();
            }
        }

        /// <summary>-preset (NVENC, x265, QSV) bzw. -quality (AMF) passend zum Preset des Profils. H.264- und HEVC-Profile nennen
        /// NVENC-Stufen (p1 schnell ... p7 gut), AV1-Profile SVT-Stufen (0 gut ... 13 schnell).</summary>
        public static string Preset(string codec, string hardware, string profilePreset)
        {
            if (hardware == Default(codec)) return profilePreset;
            int level;   // 1 schnell ... 7 gut
            if (UsesNvencFields(codec))
                level = profilePreset != null && profilePreset.StartsWith("p") && int.TryParse(profilePreset.Substring(1), out int p) ? p : 4;
            else
                level = int.TryParse(profilePreset, out int svt) ? 7 - svt / 2 : 2;
            level = Math.Max(1, Math.Min(7, level));
            if (hardware == "NVIDIA") return "p" + level;
            if (hardware == "AMD") return level <= 2 ? "speed" : level <= 4 ? "balanced" : "quality";
            if (hardware == "Intel") return new[] { "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow" }[level - 1];
            return new[] { "ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow" }[level - 1];
        }

        /// <summary>-pix_fmt zur Auswahl "4:2:0 8 Bit", "4:2:0 10 Bit", "4:4:4 8 Bit", "4:4:4 10 Bit" (index);
        /// AMD und Intel koennen hier nur 4:2:0.</summary>
        public static string PixelFormat(string hardware, int index)
        {
            if (hardware == "AMD" || hardware == "Intel") return index % 2 == 1 ? "p010le" : "nv12";
            if (hardware == "NVIDIA") return index % 2 == 1 ? "p010le" : "nv12";   // nur fuer AV1; HEVC nimmt {PRF_PixelFormat}
            return new[] { "yuv420p", "yuv420p10le", "yuv444p", "yuv444p10le" }[Math.Max(0, Math.Min(3, index))];
        }
    }

    /// <summary>RadioButton, dessen Text auch gesperrt lesbar bleibt: der Standard zeichnet gesperrten Text in der
    /// Systemfarbe (auf dunklem Grund schwarz).</summary>
    internal sealed class DarkRadioButton : RadioButton
    {
        public static readonly Color DisabledText = Color.FromArgb(150, 150, 150);

        protected override void OnPaint(PaintEventArgs e)
        {
            OnPaintBackground(e);
            var state = Checked
                ? (Enabled ? System.Windows.Forms.VisualStyles.RadioButtonState.CheckedNormal : System.Windows.Forms.VisualStyles.RadioButtonState.CheckedDisabled)
                : (Enabled ? System.Windows.Forms.VisualStyles.RadioButtonState.UncheckedNormal : System.Windows.Forms.VisualStyles.RadioButtonState.UncheckedDisabled);
            Size glyph = RadioButtonRenderer.GetGlyphSize(e.Graphics, state);
            RadioButtonRenderer.DrawRadioButton(e.Graphics, new Point(0, (Height - glyph.Height) / 2), state);
            var textArea = new Rectangle(glyph.Width + 3, 0, Width - glyph.Width - 3, Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, textArea, Enabled ? ForeColor : DisabledText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    public partial class PlutoForm
    {
        private readonly List<RadioButton> _hardwareButtons = new List<RadioButton>();
        private Label _lblEncoderInfo;
        private bool _showingHardware;
        private readonly Dictionary<string, Task<string>> _encoderChecks = new Dictionary<string, Task<string>>();

        private string HardwareFor(string codec)
        {
            return _localSettings.Hardware.TryGetValue(codec, out var h) && EncoderHardware.FfmpegName(codec, h) != null
                ? h : EncoderHardware.Default(codec);
        }

        /// <summary>Schluessel der Vorlage zum gewaehlten Codec und zur gewaehlten Hardware; null = kein Codec gewaehlt.</summary>
        private string CurrentTemplateKey()
        {
            string codec = CurrentEncoderName();
            return codec == null ? null : EncoderHardware.Key(codec, HardwareFor(codec));
        }

        /// <summary>Zweite Zeile der Gruppe "Encoder": Hardware und darunter der ffmpeg-Encoder mit dem Ergebnis des Testlaufs.</summary>
        private void AddHardwareChoice(GroupBox group, int top)
        {
            int left = 14;
            foreach (var hardware in EncoderHardware.All)
            {
                var radio = new DarkRadioButton { Text = hardware, Left = left, Top = top, AutoSize = true, AutoCheck = true, ForeColor = Color.White, Enabled = false };
                radio.CheckedChanged += (s, e) => { if (radio.Checked && !_showingHardware) SelectHardware(radio.Text); };
                group.Controls.Add(radio);
                _hardwareButtons.Add(radio);
                left = radio.Left + radio.PreferredSize.Width + 8;
            }
            // rechts neben den Radio-Buttons, zwei Zeilen: ffmpeg-Encoder / Ergebnis | Engine
            _lblEncoderInfo = new Label { Left = left + 6, Top = top - 3, Width = group.ClientSize.Width - left - 14, Height = 34, AutoEllipsis = true, ForeColor = Color.White, Text = "Pick a codec", UseMnemonic = false };
            group.Controls.Add(_lblEncoderInfo);
        }

        private void SelectHardware(string hardware)
        {
            string codec = CurrentEncoderName();
            if (codec == null) return;
            if (_activeProfileButton != null && hardware != HardwareFor(codec))
            {
                MessageBox.Show(this, "A profile is running - stop it first, then change the hardware.", "Profile", MessageBoxButtons.OK, MessageBoxIcon.Information);
                ShowHardware();   // Auswahl zuruecksetzen
                return;
            }
            _localSettings.Hardware[codec] = hardware;
            _localSettingsManager.SaveSettings(_localSettings);
            Log.Information("Encoder-Hardware {Codec}: {Hardware}", codec, hardware);
            // Pixelformat-Auswahl und Felder wie beim Encoder-Wechsel; die Werte des Profils bleiben
            UpdateLatencyRow();
            UpdatePixelFormatChoices();
            ShowProfileButtons();   // jede Variante hat eigene Buttons und Profile
            ReloadProfileForVariant();
            UpdateRates();
        }

        /// <summary>AMD/Intel (HEVC) nur 4:2:0; die ersten beiden Eintraege, die Stellen bleiben also gleich.</summary>
        private void UpdatePixelFormatChoices()
        {
            if (_cmbPixFmt == null) return;
            string codec = CurrentEncoderName();
            string hardware = codec == null ? null : HardwareFor(codec);
            int count = codec == "HEVC" && (hardware == "AMD" || hardware == "Intel") ? 2 : PixFmtLabels.Length;
            if (_cmbPixFmt.Items.Count == count) return;
            int index = _cmbPixFmt.SelectedIndex;
            _cmbPixFmt.Items.Clear();
            _cmbPixFmt.Items.AddRange(PixFmtLabels.Take(count).ToArray());
            _cmbPixFmt.SelectedIndex = index < 0 ? 0 : index < count ? index : index % 2;
        }

        /// <summary>Radio-Buttons und Info zum gewaehlten Codec; aus UpdateLatencyRow (also bei jedem Encoder-Wechsel).</summary>
        private void ShowHardware()
        {
            if (_lblEncoderInfo == null) return;
            string codec = CurrentEncoderName();
            _showingHardware = true;
            foreach (var radio in _hardwareButtons)
            {
                radio.Enabled = codec != null && EncoderHardware.FfmpegName(codec, radio.Text) != null;
                radio.Checked = codec != null && radio.Text == HardwareFor(codec);
            }
            _showingHardware = false;
            if (codec == null) { _lblEncoderInfo.Text = "Pick a codec"; _lblEncoderInfo.ForeColor = Color.White; return; }
            CheckEncoder();
        }

        /// <summary>Kodiert drei Testbilder: nur so zeigt sich, ob Treiber und Grafikkarte den Encoder wirklich hergeben.</summary>
        private async void CheckEncoder()
        {
            string key = CurrentTemplateKey();
            string name = EncoderHardware.FfmpegName(EncoderHardware.CodecOf(key), EncoderHardware.HardwareOf(key));
            var template = CommandTemplate.Load(key);
            string engine = EnginePath(template);
            string engineName = string.IsNullOrEmpty(template?.Engine) ? "-" : template.Engine;
            _lblEncoderInfo.ForeColor = Color.White;
            if (engine == null || !File.Exists(engine))
            {
                _lblEncoderInfo.Text = name + "\nengine \"" + engineName + "\" not found (tab Command)";
                _lblEncoderInfo.ForeColor = Color.Orange;
                return;
            }
            _lblEncoderInfo.Text = name + "\nchecking ... | " + engineName;
            string cacheKey = engine + "|" + name;
            if (!_encoderChecks.TryGetValue(cacheKey, out var check))
                _encoderChecks[cacheKey] = check = Task.Run(() => TestEncoder(engine, name));
            string error = await check;
            // inzwischen kann ein anderer Encoder gewaehlt sein
            if (IsDisposed || CurrentTemplateKey() != key) return;
            _lblEncoderInfo.Text = name + "\n" + (error == null ? "supported by PC" : "not usable on PC") + " | " + engineName;
            _lblEncoderInfo.ForeColor = error == null ? Color.LightGreen : Color.Orange;
        }

        /// <summary>null = laeuft, sonst der Grund.</summary>
        private static string TestEncoder(string engine, string name)
        {
            try
            {
                var info = new ProcessStartInfo(engine, "-hide_banner -loglevel error -f lavfi -i color=size=640x360:rate=25 -frames:v 3 -pix_fmt yuv420p -c:v " + name + " -f null -")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using (var p = Process.Start(info))
                {
                    var errors = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(20000)) { p.Kill(); return "timeout"; }
                    if (p.ExitCode == 0) return null;
                    Log.Information("Encoder {Name} nicht nutzbar: {Error}", name, errors.Result.Trim());
                    return errors.Result.Trim();
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Encoder {Name} konnte nicht geprueft werden", name);
                return ex.Message;
            }
        }
    }
}
