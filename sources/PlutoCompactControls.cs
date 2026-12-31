using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Gemeinsames der selbst gezeichneten Elemente der Kompaktansicht (PlutoCompact.cs).</summary>
    internal abstract class CompactControl : Control
    {
        protected static readonly Color Blue = Color.FromArgb(7, 147, 255), DarkBlue = Color.FromArgb(0, 73, 129);
        protected static readonly Color TrackColor = Color.FromArgb(22, 22, 22);

        protected CompactControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            BackColor = DarkTheme.Frame;
            ForeColor = Color.White;
        }

        /// <summary>Faktor gegenueber der Grundgroesse der Ansicht.</summary>
        protected float Zoom => Font.SizeInPoints / 9f;

        protected static void Text_(Graphics g, string text, Font font, Color color, Rectangle r, TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter)
        {
            TextRenderer.DrawText(g, text, font, r, color, flags | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>PTT: grau (Standby), gelb mit Fortschritt (Encoder startet), rot mit wanderndem Verlauf (Sendung),
    /// abgedunkelt (gesperrt).</summary>
    internal sealed class CompactPttButton : CompactControl
    {
        public enum Look { Idle, Starting, OnAir, Locked }

        private Look _look;
        private string _title = "PTT", _sub = "";
        private DateTime _since = DateTime.UtcNow;
        private readonly Timer _animation = new Timer { Interval = 50 };

        public CompactPttButton()
        {
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardClick, true);
            TabStop = true;
            _animation.Tick += (s, e) => Invalidate();
        }

        public void Show(Look look, string title, string sub)
        {
            if (look == _look && title == _title && sub == _sub) return;
            if (look != _look) _since = DateTime.UtcNow;
            _look = look; _title = title; _sub = sub;
            _animation.Enabled = look == Look.Starting || look == Look.OnAir;
            Cursor = look == Look.Locked ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _animation.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? DarkTheme.Frame);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            double seconds = (DateTime.UtcNow - _since).TotalSeconds;
            Color top = Color.FromArgb(117, 117, 117), bottom = Color.FromArgb(58, 58, 58), border = Color.FromArgb(133, 133, 133), text = Color.White;
            if (_look == Look.Starting) { top = Color.FromArgb(255, 228, 118); bottom = Color.FromArgb(255, 195, 36); border = Color.FromArgb(255, 242, 131); text = Color.FromArgb(51, 40, 0); }
            if (_look == Look.OnAir) { top = bottom = Color.FromArgb(225, 27, 21); border = Color.FromArgb(255, 171, 105); }
            if (_look == Look.Locked) { top = Color.FromArgb(62, 62, 62); bottom = Color.FromArgb(34, 34, 34); border = Color.FromArgb(75, 75, 75); text = Color.FromArgb(150, 150, 150); }

            using (var path = Rounded(r, 7 * Zoom))
            {
                using (var fill = new LinearGradientBrush(new Rectangle(0, -1, Width, Height + 2), top, bottom, LinearGradientMode.Vertical))
                    g.FillPath(fill, path);
                g.SetClip(path);
                if (_look == Look.OnAir)
                {
                    // Verlauf orange - rot, wandert in 1,6 s einmal hin und zurueck
                    float shift = (float)((1 - Math.Cos(seconds / 1.6 * 2 * Math.PI)) / 2) * Width;
                    using (var fire = new LinearGradientBrush(new RectangleF(shift - Width, 0, Width, Height), Color.FromArgb(255, 146, 13), Color.FromArgb(207, 16, 14), 15f))
                    {
                        fire.WrapMode = WrapMode.TileFlipX;
                        g.FillRectangle(fire, r);
                    }
                }
                if (_look == Look.Starting)
                    using (var done = new SolidBrush(Color.FromArgb(140, 133, 87, 0)))
                        g.FillRectangle(done, 0, Height - 6 * Zoom, (float)Math.Min(1, seconds / 2) * Width, 6 * Zoom);
                g.ResetClip();
                using (var pen = new Pen(Focused && ShowFocusCues ? Color.White : border))
                    g.DrawPath(pen, path);
            }

            using (var big = new Font(Font.FontFamily, Font.SizeInPoints * 1.75f, FontStyle.Bold))
            {
                int half = Height / 2;
                Text_(g, _title, big, text, new Rectangle(0, half - big.Height, Width, big.Height + 2));
                // hochkant (Vollansicht) ist der Text unter dem Titel zu lang fuer eine Zeile
                if (Height > Width)
                    Text_(g, _sub, Font, text, new Rectangle(4, half + 2, Width - 8, Height - half - 4), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
                else
                    Text_(g, _sub, Font, text, new Rectangle(0, half + 2, Width, Font.Height + 2), TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            }
        }

        private static GraphicsPath Rounded(Rectangle r, float radius)
        {
            float d = Math.Max(2, radius * 2);
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>Senkrechter DRV-Regler in Zehntel-dB wie "Power" im Hauptfenster; Limit = DRV max des Geraets.</summary>
    internal sealed class CompactFader : CompactControl
    {
        private const int Step = 5;   // 0,5 dB
        private int _value, _minimum = -400, _limit;
        private bool _dragging;

        /// <summary>Der Benutzer hat den Regler bewegt.</summary>
        public event Action<int> Moved;

        /// <summary>Rechte Maustaste kurz: zurueck auf den DRV des Profils.</summary>
        public event Action ResetAsked;
        /// <summary>Rechte Maustaste 3 s gehalten (wie bei "Default"): DRV in das Profil speichern.</summary>
        public event Action StoreAsked;
        private readonly Timer _hold = new Timer { Interval = 3000 };
        private bool _rightDown;

        protected override void Dispose(bool disposing)
        {
            if (disposing) _hold.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>Die gefuellte Strecke dunkel wie bei den waagerechten Reglern (FlexSlider, "Fine Tune"): Vollansicht.</summary>
        public bool DarkFill;

        public CompactFader()
        {
            _hold.Tick += (s, e) => { _hold.Stop(); _rightDown = false; StoreAsked?.Invoke(); };
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.SizeNS;
        }

        /// <summary>limit 0 = keine Grenze.</summary>
        public void Show(int value, int limit)
        {
            int minimum = _dragging ? _minimum : Math.Min(-400, value);
            if (value == _value && limit == _limit && minimum == _minimum) return;
            _value = value; _limit = limit; _minimum = minimum;
            Invalidate();
        }

        private float Pad => 8 * Zoom;
        private float Y(int value) => Pad + (0 - value) / (float)(0 - _minimum) * (Height - 2 * Pad);

        private void Set(int value)
        {
            int max = _limit == 0 ? 0 : _limit;
            value = Math.Max(_minimum, Math.Min(max, value));
            if (value != _value) Moved?.Invoke(value);
        }

        private void FromMouse(int y)
        {
            float span = Math.Max(1, Height - 2 * Pad);
            Set((int)Math.Round((y - Pad) / span * _minimum / Step) * Step);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right) { _rightDown = true; _hold.Start(); }
            if (e.Button != MouseButtons.Left) return;
            Focus();
            _dragging = true;
            FromMouse(e.Y);
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_dragging) FromMouse(e.Y); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) _dragging = false;
            if (e.Button != MouseButtons.Right || !_rightDown) return;   // nach 3 s ist schon gespeichert
            _rightDown = false;
            _hold.Stop();
            if (ClientRectangle.Contains(e.Location)) ResetAsked?.Invoke();   // daneben losgelassen: nichts tun
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
            Set(_value + Math.Sign(e.Delta) * Step);
        }

        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Up || keyData == Keys.Down || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up) Set(_value + Step);
            if (e.KeyCode == Keys.Down) Set(_value - Step);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            float z = Zoom, cx = Width / 2f;
            using (var tick = new Pen(Color.FromArgb(110, 110, 110)))
                for (int i = 0; i <= 10; i++)
                {
                    float y = Pad + i * (Height - 2 * Pad) / 10f;
                    g.DrawLine(tick, 6 * z, y, Width - 6 * z, y);
                }
            var slot = new RectangleF(cx - 5 * z, Pad, 10 * z, Height - 2 * Pad);
            using (var back = new SolidBrush(TrackColor)) g.FillRectangle(back, slot);
            float at = Y(Math.Max(_minimum, Math.Min(0, _value)));
            if (slot.Bottom - at > 0.5f)
                using (var fill = new LinearGradientBrush(new RectangleF(slot.X, slot.Y - 1, slot.Width, slot.Height + 2), DarkFill ? Color.FromArgb(51, 78, 102) : Blue, DarkFill ? Color.FromArgb(4, 39, 71) : DarkBlue, LinearGradientMode.Vertical))
                    g.FillRectangle(fill, slot.X, at, slot.Width, slot.Bottom - at);
            if (_limit != 0)
                using (var red = new Pen(Color.FromArgb(255, 90, 90), 2))
                    g.DrawLine(red, 3 * z, Y(_limit), Width - 3 * z, Y(_limit));
            // ganze Pixel und ungerade Hoehe: sonst sitzt der helle Strich neben der Mitte
            int middle = (int)Math.Round(at), half = (int)Math.Round(7 * z), stroke = Math.Max(1, (int)Math.Round(z)) | 1;
            var thumb = new Rectangle((int)Math.Round(cx - 16 * z), middle - half, (int)Math.Round(32 * z), 2 * half + 1);
            using (var knob = new LinearGradientBrush(new Rectangle(thumb.X, thumb.Y - 1, thumb.Width, thumb.Height + 2), Color.FromArgb(79, 180, 255), DarkBlue, LinearGradientMode.Vertical))
                g.FillRectangle(knob, thumb);
            int inset = (int)Math.Round(3 * z);
            g.FillRectangle(Brushes.White, thumb.X + inset, middle - stroke / 2, thumb.Width - 2 * inset, stroke);
        }
    }

    /// <summary>Buffer queue als Balken 0 bis 100 Frames, Farben wie im Hauptfenster.</summary>
    internal sealed class CompactQueueBar : CompactControl
    {
        private double _value = double.NaN;

        public void Show(double value)
        {
            if (value.Equals(_value)) return;
            _value = value;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var track = new Rectangle((int)(5 * Zoom), 0, Width - (int)(10 * Zoom) - 1, Height - 1);
            using (var back = new SolidBrush(TrackColor)) g.FillRectangle(back, track);
            if (!double.IsNaN(_value))
            {
                int h = (int)(Math.Max(0, Math.Min(100, _value)) / 100 * track.Height);
                using (var fill = new SolidBrush(_value < 20 ? Color.LimeGreen : _value < 60 ? Color.Orange : Color.Red))
                    g.FillRectangle(fill, track.X, track.Bottom - h, track.Width, h);
            }
            using (var edge = new Pen(Color.FromArgb(75, 75, 75))) g.DrawRectangle(edge, track);
        }
    }

    /// <summary>Ein Kanal im Raster der gewaehlten Symbolrate.</summary>
    internal sealed class SpectrumChannel
    {
        public double DownlinkMHz, UplinkMHz;
        public string Name;
        public bool Occupied;
        public bool Unknown;     // not received by the fallback (#29)
    }

    /// <summary>Farben beider Empfangsspektren (volle und kompakte Ansicht), wie in OpenReceiver.</summary>
    internal static class SpectrumColors
    {
        public static readonly Color Top = Color.FromArgb(4, 16, 28);
        public static readonly Color Bottom = Color.FromArgb(14, 70, 105);
        public static readonly Color Grid = Color.FromArgb(45, 190, 220, 240);
        public static readonly Color Fill = Color.FromArgb(120, 205, 215, 222);
        public static readonly Color Curve = Color.FromArgb(240, 245, 248, 250);
    }

    /// <summary>Kleines Empfangsspektrum: darunter je Kanal ein Strich, der Name des gewaehlten Kanals oben rechts.</summary>
    internal sealed class CompactSpectrum : CompactControl
    {
        private ushort[] _fft;
        private List<SpectrumChannel> _channels = new List<SpectrumChannel>();
        private double _startMHz = 10490.5, _spanMHz = 9, _symbolRateKs = 500;
        private double? _markerMHz;
        private bool _onAir;
        private double? _dbb;
        private SpectrumChannel _hover;

        public event Action<SpectrumChannel> Chosen;

        public CompactSpectrum()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        public bool Fallback;

        public void Show(ushort[] fft, double startMHz, double spanMHz, List<SpectrumChannel> channels, double symbolRateKs, double? markerMHz, bool onAir, double? dbb)
        {
            _fft = fft; _startMHz = startMHz; _spanMHz = spanMHz; _channels = channels;
            _symbolRateKs = symbolRateKs; _markerMHz = markerMHz; _onAir = onAir; _dbb = dbb;
            Invalidate();
        }

        private int Legend => (int)(20 * Zoom);
        private int Ticks => (int)(11 * Zoom);
        private float X(double mhz) => (float)((mhz - _startMHz) / _spanMHz * Width);
        private SpectrumChannel Selected => _markerMHz == null ? null : _channels.FirstOrDefault(c => Math.Abs(c.DownlinkMHz - _markerMHz.Value) < 0.06);

        private SpectrumChannel At(int x)
        {
            var best = _channels.OrderBy(c => Math.Abs(X(c.DownlinkMHz) - x)).FirstOrDefault();
            return best != null && Math.Abs(X(best.DownlinkMHz) - x) <= 0.5 / _spanMHz * Width ? best : null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _hover = At(e.X);
            Cursor = _hover == null ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = null; Invalidate(); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            var c = At(e.X);
            if (c != null) Chosen?.Invoke(c);
        }

        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int step = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0;
            if (step == 0 || _channels.Count == 0) return;
            int i = _channels.IndexOf(Selected) + step;
            if (i >= 0 && i < _channels.Count) Chosen?.Invoke(_channels[i]);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(32, 32, 32));
            float z = Zoom;
            int top = Legend, bottom = Height - Ticks, h = Math.Max(1, bottom - top);
            using (var back = new LinearGradientBrush(new Rectangle(0, top, Math.Max(1, Width), h), SpectrumColors.Top, SpectrumColors.Bottom, LinearGradientMode.Vertical))
            {
                back.WrapMode = WrapMode.TileFlipXY;
                g.FillRectangle(back, 0, top, Width, h);
            }
            using (var grid = new Pen(SpectrumColors.Grid))
                for (int i = 1; i < 4; i++) g.DrawLine(grid, 0, top + h * i / 4, Width, top + h * i / 4);

            var selected = Selected;
            Color marker = _onAir ? Color.FromArgb(255, 115, 53) : Blue;
            float band = Math.Max(4, (float)(_symbolRateKs * 1.35 / 1000 / _spanMHz * Width));
            void Band(double mhz, Color color)
            {
                using (var shade = new SolidBrush(Color.FromArgb(55, color))) g.FillRectangle(shade, X(mhz) - band / 2, top, band, h);
                using (var edge = new Pen(color))
                {
                    g.DrawLine(edge, X(mhz) - band / 2, top, X(mhz) - band / 2, bottom);
                    g.DrawLine(edge, X(mhz) + band / 2, top, X(mhz) + band / 2, bottom);
                }
            }
            if (_markerMHz != null) Band(_markerMHz.Value, marker);
            if (_hover != null && _hover != selected) Band(_hover.DownlinkMHz, Color.FromArgb(255, 182, 49));

            if (_fft != null && _fft.Length > 2)
            {
                int n = _fft.Length;
                float max = Math.Max((ushort)1, _fft.Max());
                var points = new PointF[n];
                for (int i = 1; i < n - 1; i++)
                    points[i] = new PointF((float)i / (n - 1) * Width, Math.Min(bottom, bottom - _fft[i] / max * h + h / 8f));
                points[0] = new PointF(0, bottom);
                points[n - 1] = new PointF(Width, bottom);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var fill = new SolidBrush(SpectrumColors.Fill))
                    g.FillPolygon(fill, points);
                var curve_points = new PointF[n - 2];
                Array.Copy(points, 1, curve_points, 0, n - 2);
                using (var curve = new Pen(SpectrumColors.Curve, 1.2f))
                    g.DrawLines(curve, curve_points);
                g.SmoothingMode = SmoothingMode.None;
            }

            float limitX = X(PlutoSpectrumWidget.No500KsAboveMHz);
            using (var limit = new Pen(Color.FromArgb(200, 255, 255, 255)) { DashPattern = PlutoSpectrumWidget.LimitDash })
                g.DrawLine(limit, limitX, top, limitX, bottom);

            if (_markerMHz != null)
            {
                float x = X(_markerMHz.Value);
                using (var dash = new Pen(marker) { DashStyle = DashStyle.Dash }) g.DrawLine(dash, x, top, x, bottom);
                using (var tip = new SolidBrush(marker))
                    g.FillPolygon(tip, new[] { new PointF(x - 5 * z, top), new PointF(x + 5 * z, top), new PointF(x, top + 7 * z) });
            }

            float spacing = _channels.Count > 1 ? X(_channels[1].DownlinkMHz) - X(_channels[0].DownlinkMHz) : band;
            float width = Math.Max(2, Math.Min(band, spacing) - 3 * z);
            foreach (var c in _channels)
            {
                bool big = c == selected || c == _hover;
                Color color = c == _hover ? Color.FromArgb(255, 191, 62) : c == selected ? marker : c.Occupied ? Color.FromArgb(220, 50, 50) : c.Unknown ? Color.FromArgb(70, 70, 70) : Color.FromArgb(120, 120, 120);
                using (var tick = new SolidBrush(color))
                    g.FillRectangle(tick, X(c.DownlinkMHz) - width / 2, bottom + (big ? 2 : 4) * z, width, (big ? 8 : 4) * z);
            }

            var row = new Rectangle((int)(6 * z), 0, Width - (int)(12 * z), top);
            string title = Fallback ? "QO-100 WB (fallback)" : "QO-100 WB";
            Text_(g, title, Font, Color.White, row, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            if (_hover != null && _hover != selected)
            {
                int after = TextRenderer.MeasureText(g, title, Font).Width + (int)(6 * z);
                Text_(g, _hover.Name, Font, Color.Orange, new Rectangle(row.X + after, 0, Math.Max(1, row.Width - after), top), TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
            string name = selected == null ? "" : selected.Name + "  ·  " + selected.UplinkMHz.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " MHz";
            // Pegel der eigenen Sendung gegen die Bake: mittig zwischen dem Kanal unter der Maus (auch wenn dort gerade
            // keiner steht, sonst spraenge der Wert) und "SR + Kanal" rechts
            if (_dbb.HasValue)
            {
                bool over = _symbolRateKs >= 500 && _dbb.Value > PlutoSpectrumWidget.OverPowerDbb;
                int from = row.X + TextRenderer.MeasureText(g, title, Font).Width + (int)(6 * z) + TextRenderer.MeasureText(g, "1000KS00", Font).Width;
                int to = row.Right - TextRenderer.MeasureText(g, name, Font).Width;
                int wide = (int)(110 * z);
                using (var bold = new Font(Font.FontFamily, Font.SizeInPoints * 1.15f, FontStyle.Bold))
                    Text_(g, _dbb.Value.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture) + " dBb", bold,
                        over ? Color.FromArgb(255, 80, 80) : Color.FromArgb(120, 240, 120), new Rectangle((from + to - wide) / 2, 0, wide, top), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            Text_(g, name, Font, _onAir ? marker : Color.FromArgb(79, 180, 255), row, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }
}
