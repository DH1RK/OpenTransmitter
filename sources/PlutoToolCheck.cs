using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Fehlen ffmpeg oder TSDuck, sind die betroffenen Encoder-Buttons und Pfadfelder rot, und unten steht der Hinweis.</summary>
    public partial class PlutoForm
    {
        private static readonly Color ThemeMissing = Color.FromArgb(150, 40, 40);
        private readonly ToolTip _toolCheckTip = new ToolTip();

        /// <summary>Beim Start und bei jedem Aktivieren (ein nachtraeglich entpacktes Programm wird so bemerkt).</summary>
        private void CheckTools()
        {
            if (_localSettings == null || _btnAv1 == null) return;

            _localSettings.Engines.TryGetValue("ffmpeg", out string ffmpeg);
            if (ffmpeg == "ffmpeg.exe")   // beim ersten Start nicht gefunden: noch einmal suchen, eine eigene Wahl bleibt
            {
                string found = ProgramFinder.Find("ffmpeg.exe", @"ffmpeg\bin", @"%ProgramW6432%\ffmpeg\bin", @"C:\ffmpeg\bin");
                if (found != null)
                {
                    _localSettings.Engines["ffmpeg"] = ffmpeg = found;
                    _localSettingsManager.SaveSettings(_localSettings);
                }
            }
            bool noFfmpeg = ffmpeg == null || !File.Exists(ffmpeg);
            bool noTsp = TspExe == null;

            string ffmpegText = noFfmpeg ? "ffmpeg.exe not found: unpack ffmpeg to C:\\ffmpeg or choose it on the tab \"Command\"." : "";
            string tspText = noTsp ? "TSDuck (tsp.exe) not found, AV1 needs it: install it or set the path on the tab \"Control\"." : "";
            _engineOutput.ShowHints(ffmpegText, tspText);
            MarkMissing(_btnH264, ffmpegText);
            MarkMissing(_btnHevc, ffmpegText);
            MarkMissing(_btnVvc, ffmpegText);
            MarkMissing(_btnAv1, (ffmpegText + "\n" + tspText).Trim());

            if (txtTspPath != null) txtTspPath.BackColor = noTsp ? ThemeMissing : txtTspPort.BackColor;
            if (_txtEnginePath != null)
                _txtEnginePath.BackColor = _txtEnginePath.Text.Length > 0 && !File.Exists(_txtEnginePath.Text) ? ThemeMissing : DarkTheme.Input;
        }

        private void MarkMissing(Button button, string problem)
        {
            if (button is FlexButton flex)
            {
                flex.AlarmWhenActive = true;
                flex.Alarm = problem.Length > 0;
            }
            _toolCheckTip.SetToolTip(button, problem);
        }
    }
}
