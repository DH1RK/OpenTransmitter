using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Die Ausgabe eines Laufs der Engine (ffmpeg): Statuszeile und ein Puffer der letzten Zeilen. Wird aus den Lese-Threads gefuellt, deshalb alles unter Sperre.</summary>
    class EngineRun
    {
        private const int KeptLines = 1000;

        // Farbcodes von ffmpeg (AV_LOG_FORCE_256COLOR): 196 Fehler, 208 fatal
        private static readonly Regex Escape = new Regex("\u001b\\[[0-9;]*m");

        // Status von ffmpeg: "time=00:01:02.34 bitrate= 515.0kbits/s"
        private static readonly Regex Rate = new Regex(@"bitrate=\s*([\d.]+)kbits/s");
        private static readonly Regex Time = new Regex(@"time=(\d+):(\d\d):(\d\d)");
        private const double RateTolerance = 1.05;
        private const int RateSettleSeconds = 10;   // davor schwankt der Mittelwert von ffmpeg noch stark

        private readonly double _tsRate;   // "TS Rate Used" in bit/s

        public EngineRun(double tsRate) { _tsRate = tsRate; }

        /// <summary>Teil der Statuszeile, der rot erscheint (Bitrate ueber der TS-Rate); Laenge 0 = keiner.</summary>
        public int OverStart, OverLength;

        private readonly Queue<string> _lines = new Queue<string>();
        public readonly object Sync = new object();

        public string Status = "";
        public bool Failed;
        private string _lastError = "";
        public int Version;   // zaehlt jede Aenderung, damit die Anzeige nur dann neu zeichnet

        public void Add(string raw)
        {
            if (raw == null) return;
            bool error = raw.Contains("38;5;196m") || raw.Contains("38;5;208m");
            string line = AppLog.Masked(Escape.Replace(raw, "").TrimEnd());
            if (line.Length == 0) return;

            lock (Sync)
            {
                string trimmed = line.TrimStart();
                if (trimmed.StartsWith("frame=") || trimmed.StartsWith("size="))
                {
                    Status = Regex.Replace(trimmed, " {2,}", " ");
                    MarkRate();
                }
                else
                {
                    if (error) _lastError = trimmed;
                    _lines.Enqueue(line);
                    if (_lines.Count > KeptLines) _lines.Dequeue();
                }
                Version++;
            }
        }

        private void MarkRate()
        {
            OverStart = OverLength = 0;
            var rate = Rate.Match(Status);
            var time = Time.Match(Status);
            if (_tsRate <= 0 || !rate.Success || !time.Success) return;
            int seconds = int.Parse(time.Groups[1].Value) * 3600 + int.Parse(time.Groups[2].Value) * 60 + int.Parse(time.Groups[3].Value);
            if (seconds < RateSettleSeconds) return;
            if (double.TryParse(rate.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double kbit) && kbit * 1000 > _tsRate * RateTolerance)
            {
                OverStart = rate.Index;
                OverLength = rate.Length;
            }
        }

        public void End(string status, bool failed)
        {
            lock (Sync)
            {
                Status = failed && _lastError.Length > 0 ? status + ": " + _lastError : status;
                OverStart = OverLength = 0;
                Failed = failed;
                Version++;
            }
        }

        /// <summary>Die letzten Zeilen, die aktuelle Statuszeile am Ende.</summary>
        public string[] Tail(int count)
        {
            lock (Sync)
                return _lines.Skip(Math.Max(0, _lines.Count - count)).Concat(new[] { Status }).ToArray();
        }
    }

    /// <summary>Streifen unten im Fenster: die Statuszeile der Engine. Ein Klick zeigt die ganze Ausgabe
    /// (mit Warnungen und Fehlern).</summary>
    class EngineOutputPanel : Panel
    {
        private static readonly Color ErrorColor = Color.FromArgb(255, 90, 90);
        // ohne Rand, damit die Teile der Statuszeile aneinanderpassen
        private const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        private readonly Timer _refresh = new Timer { Interval = 200 };
        private readonly ToolTip _tip = new ToolTip();
        private readonly Font _mono = new Font("Consolas", 9.75f);   // Ausnahme von der Standardschrift
        private EngineRun _run;
        private int _shown;

        public EngineOutputPanel()
        {
            Dock = DockStyle.Bottom;
            BackColor = DarkTheme.Frame;
            Font = _mono;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            Visible = false;   // erst ab dem ersten Start
            Height = Font.Height + 10;
            _tip.SetToolTip(this, "Encoder output (click to see all)");
            _refresh.Tick += (s, e) =>
            {
                if (_run != null && _run.Version != _shown) Invalidate();
            };
            Click += (s, e) => ShowAll();
        }

        private string[] _hints = new string[0];

        public void Show(EngineRun run)
        {
            _run = run;
            _refresh.Start();
            Arrange();
        }

        /// <summary>Rote Hinweiszeilen ueber der Statuszeile (fehlende Programme); leer = keine.</summary>
        public void ShowHints(params string[] hints)
        {
            hints = hints.Where(h => !string.IsNullOrEmpty(h)).ToArray();
            if (hints.SequenceEqual(_hints)) return;
            _hints = hints;
            Arrange();
        }

        private void Arrange()
        {
            int rows = _hints.Length + (_run != null ? 1 : 0);
            Height = rows * Font.Height + 10;
            Visible = rows > 0;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var line = new Pen(DarkTheme.Surface))
                e.Graphics.DrawLine(line, 0, 0, Width, 0);
            for (int i = 0; i < _hints.Length; i++)
                Draw(e.Graphics, 5 + i * Font.Height, _hints[i], ErrorColor);
            if (_run == null) return;
            _shown = _run.Version;

            DrawStatus(e.Graphics);
        }

        private void DrawStatus(Graphics g)
        {
            string status;
            int start, length;
            lock (_run.Sync) { status = _run.Status; start = _run.OverStart; length = _run.OverLength; }
            var color = _run.Failed ? ErrorColor : Color.White;
            if (length == 0 || start + length > status.Length)
            {
                Draw(g, 5 + _hints.Length * Font.Height, status, color);
                return;
            }
            int x = 6;
            int y = 5 + _hints.Length * Font.Height;
            string[] parts = { status.Substring(0, start), status.Substring(start, length), status.Substring(start + length) };
            for (int i = 0; i < parts.Length; i++)
            {
                TextRenderer.DrawText(g, parts[i], Font, new Point(x, y), i == 1 ? ErrorColor : color, TextFlags);
                x += TextRenderer.MeasureText(g, parts[i], Font, Size.Empty, TextFlags).Width;
            }
        }

        private void Draw(Graphics g, int top, string text, Color color)
        {
            var area = new Rectangle(6, top, Width - 12, Font.Height);
            TextRenderer.DrawText(g, text, Font, area, color, TextFlags | TextFormatFlags.EndEllipsis);
        }

        private void ShowAll()
        {
            if (_run == null) return;
            var run = _run;
            var form = new Form { Text = "Encoder output", ClientSize = new Size(900, 600), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, MinimizeBox = false };
            var text = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Left = 8, Top = 8, Width = 884, Height = 544, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            var refresh = new FlexButton { Text = "Refresh", Left = 722, Top = 562, Width = 80, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            var copy = new FlexButton { Text = "Copy", Left = 812, Top = 562, Width = 80, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };

            void Fill()
            {
                text.Text = string.Join(Environment.NewLine, run.Tail(int.MaxValue));
                text.SelectionStart = text.TextLength;
                text.ScrollToCaret();
            }
            refresh.Click += (s, e) => Fill();
            copy.Click += (s, e) => { if (text.TextLength > 0) Clipboard.SetText(text.Text); };

            form.Controls.AddRange(new Control[] { text, refresh, copy });
            DarkTheme.ApplyDialog(form);
            text.Font = _mono;
            DarkTheme.DarkScrollBars(text);
            form.Shown += (s, e) => Fill();
            form.FormClosed += (s, e) => form.Dispose();
            // mittig ueber der App (CenterParent wirkt nur bei ShowDialog), aber ganz auf dem Bildschirm
            var owner = FindForm();
            var area = Screen.FromControl(owner).WorkingArea;
            var middle = new Point(owner.Left + (owner.Width - form.Width) / 2, owner.Top + (owner.Height - form.Height) / 2);
            form.Location = new Point(Math.Max(area.Left, Math.Min(middle.X, area.Right - form.Width)),
                                      Math.Max(area.Top, Math.Min(middle.Y, area.Bottom - form.Height)));
            form.Show(owner);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _refresh.Dispose(); _tip.Dispose(); _mono.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
