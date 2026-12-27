using System;
using System.Collections.Generic;
using System.Globalization;

namespace DH1RK
{
    /// <summary>
    /// Die Werte eines Encoder-Aufrufs und daraus die Platzhalter der Vorlage (siehe <see cref="CommandTemplate"/>):
    /// Reihenfolge und Text stehen in der Vorlage, hier nur das, was berechnet werden muss.
    /// Zahlen immer InvariantCulture (Dezimalkomma wuerde ffmpeg brechen).
    /// </summary>
    internal sealed class FfmpegArgs
    {
        public string VideoDevice, AudioDevice;
        public string AudioDelay;       // -itsoffset vor dem Audio-Eingang (schon als "0.000" formatiert)
        public string PatPeriod;        // -pat_period (schon als "0.0" formatiert)
        public object Size;             // z.B. "1280x720"
        public double VideoRate;        // -b:v
        public double MuxRate;          // -muxrate
        public int Fps, Gop, Threads, PcrPeriod;
        public string AudioBitRate;     // in kbit/s (ohne "k")
        public string AudioSampleRate;
        public int AudioChannels = 1;   // 1 = Mono, 2 = Stereo
        public string AudioCodec = ProfileValues.DefaultAudioCodec;   // Eintrag aus AudioCodecs
        public string Preset;           // -preset des Video-Encoders (Profildatei)
        // Latenz-Werte (Profil-Felder, siehe ProfileValues)
        public int Lookahead;           // -rc-lookahead in Frames (HEVC)
        public decimal MaxDelay;        // -max_delay in Sekunden
        public decimal BufSize;         // -bufsize in Sekunden der Videorate (HEVC)
        public int VvcGopSize;          // libvvenc gopsize (VVC)

        static string S(object v) { return Convert.ToString(v, CultureInfo.InvariantCulture); }

        /// <summary>Platzhalter -> Text. Leerer Wert: der Teil mit diesem Platzhalter entfaellt.
        /// MaxDelay: -max_delay in Mikrosekunden; der mpegts-Muxer legt die PTS auf 2x max_delay vor den PCR.
        /// BufSizeBits nur abweichend vom Standard (nvenc nimmt sonst selbst 2x Videorate); ZeroDelay nur ohne Lookahead
        /// (ohne "-delay 0" haelt ffmpegs nvenc einige Bilder zurueck). MaxRate (VVC): 1,5x -b:v, weniger nimmt libvvenc nicht. MbrKbit (AV1): Obergrenze zu -crf, 93 % der Videorate.</summary>
        public Dictionary<string, string> Values(string pixFmt, string profile, string host, string port, double pacingRate)
        {
            int kbit = int.Parse(AudioBitRate, CultureInfo.InvariantCulture);
            int rate = int.Parse(AudioSampleRate, CultureInfo.InvariantCulture);
            AudioLimits(AudioCodec, AudioChannels, ref kbit, ref rate);
            string encoder, filter = "", audioProfile = "", strict = "";
            switch (AudioCodec)
            {
                // aresample: die Zeitstempel vom dshow-Geraet schwanken, libopus meldet sonst "Queue input is backward in time"
                case "Opus": encoder = "libopus"; filter = "-af aresample=async=1"; break;
                case "MP2": encoder = "mp2"; break;
                case "MP3": encoder = "libmp3lame"; break;
                case "AC-3": encoder = "ac3"; break;
                default: encoder = "aac"; strict = "experimental"; break;
            }
            double maxRate = Math.Ceiling(VideoRate * 1.5);   // VVC: mehr passt nicht durch den Kanal (gemessen 18.12.)

            return new Dictionary<string, string>
            {
                ["SRC_VideoDevice"] = VideoDevice, ["SRC_AudioDevice"] = AudioDevice, ["PRF_AudioDelay"] = AudioDelay,
                ["PRF_VideoSize"] = S(Size), ["CAL_VideoRate"] = S(VideoRate), ["CAL_MaxRate"] = S(maxRate), ["CAL_MbrKbit"] = S((int)(VideoRate / 1000.0 * 0.93)), ["CAL_MuxRate"] = S(MuxRate),
                ["PRF_FPS"] = S(Fps), ["PRF_GOP"] = S(Gop), ["CAL_Threads"] = S(Threads), ["PRF_Preset"] = Preset,
                ["PRF_PixelFormat"] = pixFmt, ["CAL_CodecProfile"] = profile,
                ["PRF_Lookahead"] = S(Lookahead), ["CAL_ZeroDelay"] = Lookahead == 0 ? "0" : "",
                ["PRF_BufSize"] = BufSize != ProfileValues.DefaultBufSize ? S(Math.Round((decimal)VideoRate * BufSize)) : "",
                ["CAL_VvcGopSizeParam"] = VvcGopSize != ProfileValues.DefaultVvcGopSize ? ":gopsize=" + S(VvcGopSize) : "",
                ["CAL_AudioFilter"] = filter, ["CAL_AudioEncoder"] = encoder, ["CAL_AudioProfile"] = audioProfile, ["CAL_AudioStrict"] = strict,
                ["PRF_AudioChannels"] = S(AudioChannels), ["PRF_AudioBitRate"] = S(kbit), ["PRF_AudioSampleRate"] = S(rate),
                ["PRF_MaxDelay"] = S((int)(MaxDelay * 1000000)), ["PRF_PcrPeriod"] = S(PcrPeriod), ["PRF_PatPeriod"] = PatPeriod,
                ["OUT_Host"] = host, ["OUT_Port"] = port, ["CAL_PacingRate"] = S(pacingRate),
            };
        }

        /// <summary>Auswahl im Profil. (AAC+ / HE-AAC gibt es nicht: libfdk_aac ist nur in dvb-tx.exe, das nicht mehr unterstuetzt wird.)</summary>
        public static readonly string[] AudioCodecs = { "AAC", "Opus", "MP2", "MP3", "AC-3" };

        /// <summary>Bitrate und Abtastrate, die der Encoder wirklich annimmt (durchprobiert 11.12.):
        /// libopus nur 48/24/16/12/8 kHz und Mono bis 256k; AC-3 nur 48/44,1/32 kHz, ab 32k; MP2 bis 32 kHz ab 32k,
        /// darunter bis 160k; MP3 bis 32 kHz ab 32k. AAC bleibt wie im Profil.</summary>
        public static void AudioLimits(string codec, int channels, ref int kbit, ref int rate)
        {
            bool mpeg1Rate = rate == 48000 || rate == 44100 || rate == 32000;
            bool mpeg2Rate = rate == 24000 || rate == 22050 || rate == 16000;
            switch (codec)
            {
                case "Opus":
                    if (rate != 48000 && rate != 24000 && rate != 16000 && rate != 12000 && rate != 8000) rate = 48000;
                    if (channels == 1) kbit = Math.Min(kbit, 256);
                    break;
                case "MP2":
                    if (!mpeg1Rate && !mpeg2Rate) rate = 48000;
                    if (kbit < 32 && rate >= 32000) rate = 24000;
                    if (kbit > 160 && rate < 32000) rate = 48000;
                    break;
                case "MP3":
                    if (rate > 48000) rate = 48000;
                    if (rate >= 32000) kbit = Math.Max(kbit, 32);
                    break;
                case "AC-3":
                    if (!mpeg1Rate) rate = 48000;
                    kbit = Math.Max(kbit, 32);
                    break;
            }
        }
    }
}
