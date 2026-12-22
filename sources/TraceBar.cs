using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>
    /// Kleiner rollierender Trace mit Titel und aktuellem Wert, 1:1 aus open_tuner uebernommen
    /// (D:\repos\open_tuner\MediaSources\Minitiouner\TraceBar.cs, dort fuer den Noise-Pegel im Expert-
    /// Tab). Jedes SetValue() haengt einen Sample an (neuester rechts), die vertikale Skala folgt
    /// Minimum/Maximum der sichtbaren Samples (mindestens MinSpan breit), damit auch kleine Bewegungen
    /// eines stark gefilterten Werts sichtbar bleiben. Werte koennen von jedem Thread gesetzt werden.
    /// </summary>
    public class TraceBar : Control
    {
        private const int MaxSamples = 120;
        private const double MinSpan = 1.0;

        private readonly string _title;
        private readonly string _unit;
        private readonly List<double> _samples = new List<double>();
        private readonly object _lock = new object();
        private bool _valid = false;

        public TraceBar(string title, string unit)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            _title = title;
            _unit = unit;
            Height = 44;
            BackColor = DarkTheme.Frame;
        }

        public void SetValue(bool valid, double value)
        {
            lock (_lock)
            {
                if (!valid)
                {
                    _samples.Clear();
                }
                else
                {
                    _samples.Add(value);
                    if (_samples.Count > MaxSamples)
                        _samples.RemoveAt(0);
                }

                _valid = valid;
            }

            if (!IsHandleCreated || IsDisposed)
                return;

            try
            {
                BeginInvoke((MethodInvoker)Invalidate);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
            {
            }
        }

        /// <summary>Optional: Farbe eines Statuspunkts vor dem Titel.</summary>
        public Func<Color> Led;

        /// <summary>Optional: Zusatz hinter dem Titel (z.B. ein Anteil), ohne die Kurve zu verwerfen.</summary>
        public string Suffix = "";

        // Aussehen wie die Kurven im Expert-Tab von OpenReceiver ("ADC peak", CurveChart/InstrumentLook): Verlauf im Blau
        // des BATC-Spektrums, oben Titel und Werte, darunter die helle Flaeche mit Raster.
        private static readonly Color BackTop = Color.FromArgb(9, 43, 66), BackBottom = Color.FromArgb(104, 138, 160);
        private static readonly Color TextColor = Color.FromArgb(240, 245, 250), CurveColor = Color.Chocolate;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (Width < 60 || Height < 26)
            {
                g.Clear(BackTop);
                return;
            }
            using (var background = new LinearGradientBrush(ClientRectangle, BackTop, BackBottom, LinearGradientMode.Vertical))
                g.FillRectangle(background, ClientRectangle);

            var area = new Rectangle(6, 2, Width - 12, Height - 5);
            var plot = new RectangleF(area.X, area.Y + 16, area.Width - 1, area.Height - 17);
            using (var back = new SolidBrush(SystemColors.Control))
                g.FillRectangle(back, plot);

            double[] samples;
            bool valid;
            lock (_lock)
            {
                samples = _samples.ToArray();
                valid = _valid;
            }
            valid &= samples.Length > 0;

            double min = double.MaxValue, max = double.MinValue;
            foreach (double s in samples)
            {
                min = Math.Min(min, s);
                max = Math.Max(max, s);
            }

            float titleLeft = area.X;
            if (Led != null)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var dot = new SolidBrush(Led()))
                    g.FillEllipse(dot, area.X, area.Y + 2, 11, 11);
                using (var rim = new Pen(TextColor))
                    g.DrawEllipse(rim, area.X, area.Y + 2, 11, 11);
                g.SmoothingMode = SmoothingMode.Default;
                titleLeft += 17;
            }

            using (var font = new Font("Segoe UI Semibold", 8f))
            using (var brush = new SolidBrush(TextColor))
            using (var right = new StringFormat { Alignment = StringAlignment.Far })
            {
                g.DrawString(_title + Suffix, font, brush, titleLeft, area.Y);
                string current = !valid ? "-" : samples[samples.Length - 1].ToString("0.0") + _unit;
                string range = !valid ? current : current + "  (" + min.ToString("0.0") + " - " + max.ToString("0.0") + ")";
                if (titleLeft - area.X + g.MeasureString(_title + Suffix, font).Width + g.MeasureString(range, font).Width > area.Width)
                    range = current;   // zu schmal: ohne kleinsten und groessten Wert
                g.DrawString(range, font, brush, new RectangleF(area.X, area.Y, area.Width, 15), right);
            }

            using (var grid = new Pen(Color.FromArgb(200, 200, 200)))
            {
                for (int i = 0; i <= 2; i++)
                    g.DrawLine(grid, plot.Left, plot.Top + plot.Height * i / 2f, plot.Right, plot.Top + plot.Height * i / 2f);
                for (int i = 0; i <= 6; i++)
                    g.DrawLine(grid, plot.Left + plot.Width * i / 6f, plot.Top, plot.Left + plot.Width * i / 6f, plot.Bottom);
            }

            if (!valid || plot.Height < 4)
                return;

            double span = Math.Max(MinSpan, (max - min) * 1.2);
            double low = (min + max - span) / 2;
            float ToX(int i) => plot.Left + plot.Width * (i + MaxSamples - samples.Length) / (MaxSamples - 1);
            float ToY(double v) => (float)(plot.Bottom - 1 - (v - low) / span * (plot.Height - 2));

            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (samples.Length > 1)
            {
                var points = new PointF[samples.Length];
                for (int i = 0; i < samples.Length; i++)
                    points[i] = new PointF(ToX(i), ToY(samples[i]));
                using (var pen = new Pen(CurveColor, 1.3f))
                    g.DrawLines(pen, points);
            }
            else
                using (var dot = new SolidBrush(CurveColor))
                    g.FillEllipse(dot, ToX(0) - 1.5f, ToY(samples[0]) - 1.5f, 3, 3);
            g.SmoothingMode = SmoothingMode.Default;
        }
    }
}
