using Serilog;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Hinweis beim Start: der Operator verantwortet jede Aussendung. Zugestimmt wird in
    /// userdata\settings\disclaimer.txt gemerkt; mit geaendertem Text (<see cref="Version"/>) erscheint er wieder.</summary>
    static class Disclaimer
    {
        private const string Version = "1";   // bei jeder inhaltlichen Aenderung hochzaehlen
        private const string Copyright = "\u00a9 2026 R\u00fcdiger, DH1RK";

        private static string AcceptedFile => Path.Combine(UserData.Settings, "disclaimer.txt");

        private static readonly string Text = string.Join("\r\n", new[]
        {
            "YOU ARE RESPONSIBLE",
            "The operator is responsible for every transmission made with this software. You need a valid amateur radio licence and must follow the regulations of your country and the band plan: frequency, bandwidth, power, station identification and permitted content.",
            "",
            "EVERY STATION IS DIFFERENT",
            "The result depends on your transmitter concept, SDR, firmware, amplifier, antenna, encoder, computer performance, network and sources. Settings that work for one station can be wrong for another.",
            "",
            "PROFILES",
            "The supplied profiles are the author's work in progress and a starting point only, not a guarantee. Check every profile before you use it.",
            "",
            "BEFORE THE FIRST TRANSMISSION",
            "\u2022 Set up the Control tab first: callsign, locator, device, video and audio source, DRV delta and DRV max.",
            "\u2022 Check the transport stream locally with LOC (nothing is sent to the device).",
            "\u2022 DRV is not a calibrated output power. Start low and increase carefully.",
            "\u2022 Connect antenna or dummy load before you transmit. Protect your amplifier against overdrive.",
            "\u2022 Some SDR firmware may transmit right after booting. Check PTT and the power before you switch on the amplifier.",
            "",
            "WHILE TRANSMITTING",
            "\u2022 Watch your signal. Overdrive widens the spectrum and disturbs others. On QO-100 never be stronger than the beacon.",
            "\u2022 Observe the RF exposure limits around your antenna.",
            "\u2022 Do not transmit copyrighted music or pictures, or persons who have not agreed.",
            "\u2022 Control of the SDR over the network is not protected: use it in a trusted network only.",
            "",
            "NO WARRANTY",
            "The software is provided \"as is\", without warranty of any kind. To the extent permitted by law, the author is not liable for damage to equipment, interference, loss of data or legal consequences. FFmpeg, TSDuck and other third-party programs have their own licences.",
        });

        /// <summary>Zeigt den Hinweis beim Start, wenn er nicht abgehakt ist. false = abgelehnt, die App endet.</summary>
        /// <param name="firstTime">Diesem Text wurde noch nie zugestimmt.</param>
        public static bool AcceptedAtStart(out bool firstTime)
        {
            string stored = "";
            try { if (File.Exists(AcceptedFile)) stored = File.ReadAllText(AcceptedFile).Trim(); }
            catch (Exception ex) { Log.Warning(ex, "Disclaimer-Merker nicht gelesen"); }

            firstTime = !stored.StartsWith(Version + " ");
            if (stored == Version + " hide") return true;

            if (!Show(null, out bool hide)) return false;
            try
            {
                Directory.CreateDirectory(UserData.Settings);
                File.WriteAllText(AcceptedFile, Version + (hide ? " hide" : " show"));
            }
            catch (Exception ex) { Log.Warning(ex, "Disclaimer-Merker nicht gespeichert"); }
            return true;
        }

        /// <summary>Mit <paramref name="owner"/> nur zum Nachlesen (Menue "Help"), sonst mit "I accept" und "Exit".</summary>
        public static bool Show(IWin32Window owner, out bool hide)
        {
            bool start = owner == null;
            using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using (var picture = icon.ToBitmap())
            using (var titleFont = new Font("Segoe UI Semibold", 16f))
            using (var form = new Form
            {
                Text = "OpenTransmitter - Disclaimer", Icon = icon, ClientSize = new Size(640, 600), FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = start ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = start,
            })
            {
                var image = new PictureBox { Image = picture, SizeMode = PictureBoxSizeMode.Zoom, Left = 16, Top = 12, Width = 56, Height = 56 };
                var title = new Label { Text = "OpenTransmitter", Left = 84, Top = 12, AutoSize = true };
                var copyright = new Label { Text = Copyright, Left = 86, Top = 46, AutoSize = true };
                var text = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Left = 16, Top = 80, Width = 608, Height = 464, Text = Text, TabStop = false };
                var dontShow = new FlexCheckBox { Text = "Do not show again", Left = 16, Top = 564, AutoSize = true, Visible = start };
                var accept = new FlexButton { Text = start ? "I accept" : "Close", Left = 440, Top = 558, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                var exit = new FlexButton { Text = "Exit", Left = 540, Top = 558, Width = 84, Height = 30, DialogResult = DialogResult.Cancel, Visible = start };
                if (!start) accept.Left = 534;

                form.Controls.AddRange(new Control[] { image, title, copyright, text, dontShow, accept, exit });
                form.AcceptButton = accept;
                form.CancelButton = start ? exit : accept;
                DarkTheme.ApplyDialog(form);
                title.Font = titleFont;
                DarkTheme.DarkScrollBars(text);
                form.ActiveControl = accept;

                bool accepted = (start ? form.ShowDialog() : form.ShowDialog(owner)) == DialogResult.OK;
                hide = dontShow.Checked;
                return accepted;
            }
        }
    }
}
