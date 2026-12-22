using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>"Audio SR" / "Audio BR" passend zum Audio-Codec: was der Encoder nicht annimmt, steht matt rot in der
    /// Liste; ist so ein Wert gewaehlt (Codec gewechselt oder aus dem Profil), wird das Feld rot, bis der Anwender
    /// selbst einen passenden waehlt. Nichts wird von selbst umgestellt.</summary>
    public partial class PlutoForm
    {
        private static readonly string[] AllAudioRates = { "96000", "88200", "64000", "48000", "44100", "32000", "24000", "22050", "16000", "12000", "11025", "8000" };
        private static readonly string[] AllAudioBitrates = { "320", "256", "192", "128", "64", "32", "16", "12", "8" };
        private static readonly Color ThemeInvalid = Color.FromArgb(150, 35, 35);
        private readonly HashSet<Control> _invalidAudio = new HashSet<Control>();
        private ToolTip _audioTip;

        private void InitAudioChoices()
        {
            _audioTip = new ToolTip();
            ((FlexComboBox)CmbAudioSr).IsUnsupported = item => !AudioRateFits((string)item);
            ((FlexComboBox)CmbAudioBr).IsUnsupported = item => !AudioBitrateFits((string)item);
            CmbAudioCodec.SelectedIndexChanged += (s, e) => UpdateAudioChoices();
            CmbAudioSr.SelectedIndexChanged += (s, e) => UpdateAudioChoices();
            CmbAudioBr.SelectedIndexChanged += (s, e) => UpdateAudioChoices();
            ChkStereo.CheckedChanged += (s, e) => UpdateAudioChoices();
            _rateNormalBack = TxtTsRateUsed.BackColor;
            CmbDatvMode.SelectedIndexChanged += (s, e) => UpdateRates();
            CmbDatvSr.SelectedIndexChanged += (s, e) => UpdateRates();
            NudVideoUsage.ValueChanged += (s, e) => UpdateRates();
            NudPatPeriod.ValueChanged += (s, e) => UpdateRates();
            NudPcrPeriod.ValueChanged += (s, e) => UpdateRates();
            NudFps.ValueChanged += (s, e) => { UpdateRates(); UpdateTimingChecks(); };
            NudGop.ValueChanged += (s, e) => UpdateTimingChecks();
            NudPatPeriod.ValueChanged += (s, e) => UpdateTimingChecks();
            NudPcrPeriod.ValueChanged += (s, e) => UpdateTimingChecks();
            ChkShortFrame.CheckedChanged += (s, e) => UpdateRates();
            ChkPilots.CheckedChanged += (s, e) => UpdateRates();
            UpdateAudioChoices();
        }

        private void Limits(int kbit, int rate, out int kbitOut, out int rateOut)
        {
            kbitOut = kbit;
            rateOut = rate;
            FfmpegArgs.AudioLimits(CmbAudioCodec.Text, ChkStereo.Checked ? 2 : 1, ref kbitOut, ref rateOut);
        }

        /// <summary>Abtastrate passend zum Codec und zur gewaehlten Bitrate.</summary>
        private bool AudioRateFits(string rate)
        {
            int.TryParse(CmbAudioBr.SelectedItem as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int kbit);
            int value = int.Parse(rate, CultureInfo.InvariantCulture);
            Limits(kbit, value, out _, out int used);
            return used == value;
        }

        /// <summary>Bitrate, die der Codec bei irgendeiner Abtastrate sendet.</summary>
        private bool AudioBitrateFits(string kbit)
        {
            int value = int.Parse(kbit, CultureInfo.InvariantCulture);
            return AllAudioRates.Any(r =>
            {
                Limits(value, int.Parse(r, CultureInfo.InvariantCulture), out int used, out _);
                return used == value;
            });
        }

        private void UpdateAudioChoices()
        {
            if (_audioTip == null) return;
            string codec = CmbAudioCodec.Text;
            string sr = CmbAudioSr.SelectedItem as string, br = CmbAudioBr.SelectedItem as string;

            Mark(CmbAudioSr, sr != null && !AudioRateFits(sr)
                ? sr + " Hz does not work with " + codec + " at " + br + " kbit/s - please pick a sample rate that is not red" : null);
            Mark(CmbAudioBr, br != null && !AudioBitrateFits(br)
                ? br + " kbit/s does not work with " + codec + " - please pick a bitrate that is not red" : null);
            UpdateRates();
        }

        private Color _rateNormalBack;

        /// <summary>"Video Rate Used" und "TS Rate Used" schon beim Einstellen, in je zwei Feldern: vorne was der
        /// Kanal hergibt, dahinter was die Einstellung voraussichtlich braucht (ohne Nullpakete; der Encoder zeigt mit
        /// -muxrate immer die volle TS-Rate an). Rot, wenn das mehr ist als der Kanal traegt.
        /// Overhead gemessen (11.12., live ueber QO-100): beim Video 2,5 % + 20k + reine PCR-Pakete (bei gut
        /// gefuelltem Kanal nur etwa ein Drittel von einem TS-Paket je PCR-Periode), 6 % beim Audio, PAT/PMT je PAT-Periode, 3k SDT. Ein Schaetzwert, die
        /// Encoder schwanken um ihr Ziel.</summary>
        private void UpdateRates()
        {
            if (_audioTip == null || !int.TryParse(CmbAudioBr.SelectedItem as string, out int kbit)
                || !int.TryParse(CmbAudioSr.SelectedItem as string, out int rate)) return;

            int mux = ChannelMuxRate();
            Limits(kbit, rate, out int kbitSent, out _);
            double audio = kbitSent * 1000.0;
            string key = CurrentTemplateKey();
            int usage = key == null ? VideoUsagePercent : EffectiveVideoUsage(EncoderHardware.CodecOf(key), EncoderHardware.HardwareOf(key));
            int video = (int)((mux - audio) * usage / 100);
            video = video % 1000 >= 500 ? video + (1000 - video % 1000) : video - video % 1000;

            double pat = NudPatPeriod.Value > 0 ? (double)NudPatPeriod.Value / 1000 : 0.1;
            double pcr = NudPcrPeriod.Value > 0 ? (double)NudPcrPeriod.Value : 20;
            double fixedPart = 188 * 8 * 1000 / pcr / 3 + 20000 + 2 * 188 * 8 / pat + 3000;
            fixedPart += ((double)NudFps.Value - 25) * 900;   // jedes Bild hat seine eigene Verpackung (gemessen 15/25/50 fps)
            double needed = video * 1.025 + audio * 1.06 + fixedPart;
            double videoMax = Math.Max(0, (mux - fixedPart - audio * 1.06) / 1.025);

            TxtVideoRateUsed.Text = Kbit(videoMax);
            TxtTsRateUsed.Text = Kbit(mux);
            if (TxtTsRateNeed == null) return;
            // was bis zur TS-Rate uebrig bleibt, fuellt der Muxer mit Nullpaketen (wie "Null Packets" in OpenTuner)
            double nullShare = mux > 0 ? Math.Max(0, mux - needed) * 100 / mux : 0;
            LblNullShare.Text = Math.Round(nullShare).ToString(CultureInfo.InvariantCulture) + " %";
            TxtVideoRateNeed.Text = Kbit(video);
            TxtTsRateNeed.Text = Kbit(needed);

            // libvvenc nutzt sein Ziel nur zu etwa 30-70 %, VideoUsage ueber 100 % ist dort Absicht
            bool over = needed > mux && !Btn_Status_VVC;
            TxtVideoRateNeed.BackColor = TxtTsRateNeed.BackColor = over ? ThemeInvalid : _rateNormalBack;
            string tip = "kbit/s, first the channel, then what is needed: audio " + Kbit(audio) + ", overhead " + Kbit(needed - video - audio)
                + "\nThe rest up to the TS rate are null packets (percentage behind \"TS Rate Used\")"
                + (usage < VideoUsagePercent ? "\nx265: VideoUsage limited to " + usage + " % at this symbol rate" : "")
                + (over ? "\nToo much: lower VideoUsage or the audio bitrate" : "")
                + (Btn_Status_VVC ? "\nVVC: the encoder stays well below its target, therefore no warning" : "");
            _audioTip.SetToolTip(TxtVideoRateUsed, tip);
            _audioTip.SetToolTip(TxtTsRateUsed, tip);
            _audioTip.SetToolTip(TxtVideoRateNeed, tip);
            _audioTip.SetToolTip(TxtTsRateNeed, tip);
            _audioTip.SetToolTip(LblNullShare, tip);
        }

        /// <summary>x265 haelt seine Rate schlechter ein als NVENC; dieselben HEVC-Profile bekommen dort ab 500 KS und
        /// bei 66 KS einen kleineren Anteil (gemessen 18.12., docs\Encoder_Vergleich.md).</summary>
        private int EffectiveVideoUsage(string codec, string hardware)
        {
            int usage = VideoUsagePercent;
            if (codec != "HEVC" || hardware != "SW") return usage;
            double.TryParse(CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double sr);
            int cap = sr >= 1500 ? 87 : sr >= 1000 ? 84 : sr >= 500 ? 81 : sr == 66 ? 70 : usage;
            return Math.Min(usage, cap);
        }

        /// <summary>TS-Rate (-muxrate) fuer Symbolrate, DATV Mode, Frame-Laenge und Pilots, auf 200 gerundet.
        /// SR_factor gilt fuer lange Frames ohne Pilots (mit 2,25 % Reserve). Nach EN 302 307: ein PLFRAME sind 90
        /// Symbole Kopf, das FECFRAME in Slots zu 90 Symbolen und mit Pilots 36 Symbole nach je 16 Slots.</summary>
        private int ChannelMuxRate()
        {
            string[] mode = (CmbDatvMode.Text ?? "").Split(' ');
            int bits = mode[0] == "8PSK" ? 3 : mode[0] == "16APSK" ? 4 : mode[0] == "32APSK" ? 5 : 2;
            bool shortFrame = ChkShortFrame.Checked;

            // Nutzbits (Kbch) der kurzen Frames; 9/10 gibt es dort nicht
            int kbch = 0;
            if (shortFrame && mode.Length == 2)
            {
                switch (mode[1])
                {
                    case "1/4": kbch = 3072; break;
                    case "1/3": kbch = 5232; break;
                    case "2/5": kbch = 6312; break;
                    case "1/2": kbch = 7032; break;
                    case "3/5": kbch = 9552; break;
                    case "2/3": kbch = 10632; break;
                    case "3/4": kbch = 11712; break;
                    case "4/5": kbch = 12432; break;
                    case "5/6": kbch = 13152; break;
                    case "8/9": kbch = 14232; break;
                }
            }

            int slots = (kbch > 0 ? 16200 : 64800) / bits / 90;
            int plain = 90 + slots * 90;
            int frame = plain + (ChkPilots.Checked ? (slots - 1) / 16 * 36 : 0);
            double factor = kbch > 0 ? (kbch - 80) * 0.9775 / frame : SR_factor * plain / frame;

            int mux = (int)(SymbolRate * 1000 * factor);
            return mux % 200 >= 100 ? mux + (200 - mux % 200) : mux - mux % 200;
        }

        private static string Kbit(double bitsPerSecond)
        {
            return Math.Round(bitsPerSecond / 1000).ToString(CultureInfo.InvariantCulture) + "k";
        }

        // Grenzen: PCR hoechstens 40 ms (DVB, TR 101 290; MPEG erlaubt 100 ms) und PAT/PMT hoechstens 500 ms (DVB, TR 101 290); GOP gibt die Norm nicht vor,
        // dort zaehlt die Einschaltzeit: gelb ab 5 s, rot ab 10 s.
        private const int PcrMaxMs = 40;
        private const decimal PatMaxMs = 500;
        private const double GopWarnSeconds = 5, GopBadSeconds = 10;
        private static readonly Color GopWarnText = Color.FromArgb(235, 195, 70);
        private static readonly Color GopBadText = Color.FromArgb(255, 110, 110);

        /// <summary>PCR, PAT und GOP gegen ihre Grenzen prüfen: PCR/PAT rot im Feld, GOP in Sekunden hinter dem Feld.</summary>
        private void UpdateTimingChecks()
        {
            if (_audioTip == null || NudPcrPeriod == null || NudPatPeriod == null) return;
            Mark(NudPcrPeriod, NudPcrPeriod.Value > PcrMaxMs ? "PCR period above " + PcrMaxMs + " ms (DVB limit, TR 101 290)" : null);
            Mark(NudPatPeriod, NudPatPeriod.Value > PatMaxMs ? "PAT period above 500 ms (DVB limit, TR 101 290)" : null);

            if (LblGopTime == null) return;
            int fps = (int)NudFps.Value, gop = (int)NudGop.Value;
            if (fps <= 0 || gop <= 0)
            {
                LblGopTime.Text = "";
                return;
            }
            double s = (double)gop / fps;
            LblGopTime.Text = s.ToString("0.0", CultureInfo.InvariantCulture) + " s";
            LblGopTime.ForeColor = s > GopBadSeconds ? GopBadText : s > GopWarnSeconds ? GopWarnText : ThemeText;
            _audioTip.SetToolTip(LblGopTime, "GOP / FPS: time between two keyframes = longest wait for a picture after tuning in"
                + (s > GopBadSeconds ? "\nOver 10 s" : s > GopWarnSeconds ? "\nOver 5 s" : ""));
        }

        private void Mark(Control c, string problem)
        {
            if (problem == null) _invalidAudio.Remove(c);
            else _invalidAudio.Add(c);
            _audioTip.SetToolTip(c, problem ?? "");
            PaintField(c);
        }

        /// <summary>Hintergrund eines Feldes: rot = passt nicht zum Codec, gelb = gegenueber dem Profil geaendert.</summary>
        private void PaintField(Control c)
        {
            bool changed = _profileBaseline.TryGetValue(c, out string baseline) && FieldValue(c) != baseline;
            Color? mark = _invalidAudio.Contains(c) ? ThemeInvalid : changed ? ThemeChanged : (Color?)null;

            // die Auswahlfelder zeichnen sich selbst, BackColor sieht man dort nicht
            if (c is FlexComboBox combo)
                combo.Highlight = mark;
            else if (_profileFieldNormalBack.TryGetValue(c, out Color normal))
                c.BackColor = mark ?? normal;
        }
    }
}
