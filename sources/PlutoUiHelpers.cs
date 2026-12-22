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
    /// <summary>Bausteine der Oberflaeche: Gruppen, Zeilen, Regler, Buttons.</summary>
    public partial class PlutoForm
    {
        // ------------------------------------------------------------------
        // Layout-Helfer (OpenTuner-Stil: GroupBox, darin Label links / Control rechts,
        // Zeilen stapeln sich automatisch, Eingabefelder alternierend Tan/Rose eingefaerbt -
        // siehe DynamicPropertyItem.InitComponents und info\OpenTunerLock.png)
        // ------------------------------------------------------------------

        private GroupBox NewGroup(Control parent, string title, int top)
        {
            return NewGroupAt(parent, title, 10, top, Math.Max(300, parent.ClientSize.Width - 30));
        }

        /// <summary>Wie NewGroup, aber mit expliziter Breite/Position - fuer Mehrspalten-Layouts (z.B. Profile-Tab: Einstellungen links, Player/Encoder rechts daneben).</summary>
        private GroupBox NewGroupAt(Control parent, string title, int left, int top, int width)
        {
            var g = new GroupBox
            {
                Text = title,
                Left = left,
                Top = top,
                Width = width,
                Height = 40,
                Anchor = AnchorStyles.Top | AnchorStyles.Left,
                ForeColor = Color.White,
                BackColor = DarkTheme.Frame,
            };
            g.Paint += GroupBox_Paint;
            EnableFold(g);
            parent.Controls.Add(g);
            return g;
        }

        /// <summary>
        /// Ersetzt den vom System gezeichneten hellen 3D-Rahmen (SystemColors.ControlLight/-Dark)
        /// durch einen flachen Rahmen in ThemeFrame - siehe info\FrameColor.png.
        /// </summary>
        /// <summary>Gruppennamen. "Segoe UI", weil Semibold keinen Fettschnitt hat.</summary>
        private static Font GroupTitleFont() { return new Font("Segoe UI", 10F, FontStyle.Bold); }

        private void GroupBox_Paint(object sender, PaintEventArgs e)
        {
            var box = (GroupBox)sender;
            var g = e.Graphics;
            using (var titleFont = GroupTitleFont())
            {
                SizeF textSize = TextRenderer.MeasureText(g, box.Text, titleFont);   // wie gezeichnet, sonst stoesst die Linie an
                float top = textSize.Height / 2f;

                using (var bgBrush = new SolidBrush(box.BackColor))
                    g.FillRectangle(bgBrush, 0, 0, box.Width, box.Height);

                if (box.Tag is bool active && active)
                {
                    // Aktiver Zustand (z.B. PTT an): roter, solider 3px-Rahmen, nach innen gezeichnet.
                    using (var pen = new Pen(Color.Red, 3) { Alignment = System.Drawing.Drawing2D.PenAlignment.Inset })
                        g.DrawRectangle(pen, 0, (int)top, box.Width, box.Height - (int)top);
                }
                else
                {
                    // Flex-Look (dunkler Rahmen): gestrichelt in DarkTheme.Surface wie CustomGroupBox in OpenTuner.
                    using (var pen = new Pen(DarkTheme.Surface) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                        g.DrawRectangle(pen, 0, (int)top, box.Width - 1, box.Height - (int)top - 1);
                }

                int arrow = box.Text.Length > 0 ? 16 : 0;
                using (var bgBrush = new SolidBrush(box.BackColor))
                    g.FillRectangle(bgBrush, 6, 0, textSize.Width + 4 + arrow, textSize.Height);
                if (arrow > 0)
                {
                    bool folded = IsFolded(box);
                    TextRenderer.DrawText(g, folded ? "\u25B6" : "\u25BC", box.Font, new Point(6, 0), folded ? Color.Orange : Color.White);
                }
                TextRenderer.DrawText(g, box.Text, titleFont, new Point(8 + arrow, 0), box.ForeColor);
            }
        }

        private void FinishGroup(GroupBox g)
        {
            int maxBottom = 30;
            foreach (Control c in g.Controls)
                maxBottom = Math.Max(maxBottom, c.Bottom);
            g.Height = maxBottom + 16;
        }

        private int NextRowTop(GroupBox g)
        {
            if (g.Controls.Count == 0) return 34;
            // Nicht nur den zuletzt hinzugefuegten Control nehmen: bei Schieberegler-Zeilen ist der
            // TrackBar (Height = RowHeight+12) hoeher als das zuletzt hinzugefuegte Werte-Label
            // (Height = RowHeight) - sonst ragt der TrackBar in die naechste Zeile hinein.
            int maxBottom = 0;
            foreach (Control c in g.Controls)
                maxBottom = Math.Max(maxBottom, c.Bottom);
            return maxBottom + RowGap;
        }

        /// <summary>> 0: feste, schmale Breite der Zeilenbeschriftungen (Tab "Control"), damit die Felder links beginnen und rechts
        /// Platz fuer eine zweite Spalte bleibt; 0 = Standard (halbe Gruppenbreite).</summary>
        private int _labelWidthOverride;

        private Label MakeLabel(GroupBox g, string text, int top)
        {
            var lbl = new Label
            {
                Text = text,
                Left = 10,
                Top = top + 3,
                Width = _labelWidthOverride > 0 ? _labelWidthOverride : g.ClientSize.Width / 2 - 20,
                Height = RowHeight - 6,
                ForeColor = Color.White,
                Font = new Font(Font, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Anchor = AnchorStyles.Top | AnchorStyles.Left,
            };
            g.Controls.Add(lbl);
            return lbl;
        }

        /// <summary>Eingabefelder im OpenTuner-D00.11-Look: dunkel (DarkTheme.Input) mit weisser Schrift, Schrift fett wie Labels/Frame-Titel. FlexComboBox zeichnet sich selbst.</summary>
        private void StyleInput(Control c, GroupBox g)
        {
            c.Font = c is ComboBox ? ListFont() : InputFont();
            if (c is TextBox tb) { tb.BackColor = DarkTheme.Input; tb.ForeColor = Color.White; tb.BorderStyle = BorderStyle.FixedSingle; }
            else if (c is NumericUpDown nud) { nud.BackColor = DarkTheme.Input; nud.ForeColor = Color.White; nud.BorderStyle = BorderStyle.FixedSingle; }
        }

        /// <summary>Feste Breite der Textfelder im Tab "Control": gerade so breit, dass eine MAC-Adresse bzw. "IP:Port" komplett passt.</summary>
        private int ControlTextWidth
        {
            get
            {
                using (var f = InputFont())
                    return Math.Max(TextRenderer.MeasureText("00:60:88:ed:39:50", f).Width, TextRenderer.MeasureText("192.168.255.255:1883", f).Width) + 16;
            }
        }

        private TextBox AddTextRow(GroupBox g, string label, bool compact = false, int? rowTop = null, int xOffset = 0)
        {
            int top = rowTop ?? NextRowTop(g);
            var lbl = MakeLabel(g, label, top);
            lbl.Left += xOffset;
            // Der Text im TextBox sitzt weiter oben als die Mitte der Zeile; die Beschriftung (Standard: 3 px unter der Zeile) mit hochziehen.
            if (compact) lbl.Top = top - 1;
            var txt = new TextBox
            {
                Left = lbl.Right + 8,
                Top = top,
                Width = compact ? ControlTextWidth : g.ClientSize.Width - lbl.Right - 20,
                Height = RowHeight - 6,
                Anchor = compact ? AnchorStyles.Top | AnchorStyles.Left : AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            StyleInput(txt, g);
            g.Controls.Add(txt);
            return txt;
        }

        private TextBox AddFieldBehind(GroupBox g, TextBox front, int width)
        {
            var txt = new TextBox { Left = front.Right + 8, Top = front.Top, Width = width, Height = front.Height, ReadOnly = true };
            StyleInput(txt, g);
            txt.Font = front.Font;
            g.Controls.Add(txt);
            return txt;
        }

        private CheckBox AddCheckRow(GroupBox g, string label)
        {
            int top = NextRowTop(g);
            var lbl = MakeLabel(g, label, top);
            var chk = new FlexCheckBox
            {
                Left = lbl.Right + 8,
                Top = top,
                Width = g.ClientSize.Width - lbl.Right - 20,
                Height = RowHeight,
                ForeColor = ThemeText,
                Font = InputFont(),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            g.Controls.Add(chk);
            return chk;
        }

        /// <summary>Checkbox mit Label, das Label nur so breit wie sein Text und die Checkbox dicht dahinter; Left = Anfang des Labels.</summary>
        private CheckBox AddInlineCheck(GroupBox g, string label, int top, int left)
        {
            var lbl = MakeLabel(g, label, top);
            lbl.Left = left;
            lbl.Width = TextRenderer.MeasureText(label, lbl.Font).Width + 2;
            var chk = new FlexCheckBox
            {
                Left = lbl.Right + 2,
                Top = top,
                Width = TextRenderer.MeasureText("on", InputFont()).Width + 30,
                Height = RowHeight,
                ForeColor = ThemeText,
                Font = InputFont(),
            };
            g.Controls.Add(chk);
            return chk;
        }

        private bool _txClipping, _txUnderflow;
        private long _txDma;
        private Panel _dmaBar;

        private static string FormatBytes(long b)
        {
            if (b >= 1048576) return (b / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            if (b >= 1024) return (b / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return b + " B";
        }

        /// <summary>Waagerechter Balken "DMA" (Beschriftung, Spur mit rosa Fuellung, Wert) wie HBarGauge im Tezuka-Dashboard.</summary>
        private void AddDmaBar(GroupBox g, int top, int width)
        {
            const long max = 500;
            var p = new Panel { Left = 10, Top = top, Width = width, Height = RowHeight, BackColor = g.BackColor };
            var font = new Font(Font, FontStyle.Bold);
            p.Paint += (s, e) =>
            {
                var gr = e.Graphics;
                gr.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int labelW = TextRenderer.MeasureText("DMA", font).Width + 8;
                string val = _plainDvb2Ui ? "-" : FormatBytes(_txDma);
                int valW = TextRenderer.MeasureText(val, font).Width + 6;
                TextRenderer.DrawText(gr, "DMA", font, new Rectangle(0, 0, labelW, p.Height), _plainDvb2Ui ? ThemeMuted : Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(gr, val, font, new Rectangle(p.Width - valW, 0, valW, p.Height), ThemeMuted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                var track = new RectangleF(labelW, (p.Height - 6) / 2f, Math.Max(10, p.Width - labelW - valW - 8), 6);
                using (var b = new SolidBrush(Color.FromArgb(60, 60, 60)))
                    gr.FillRectangle(b, track);
                float fill = track.Width * Math.Max(0f, Math.Min(1f, _txDma / (float)max));
                if (fill > 0.5f)
                    using (var b = new SolidBrush(Color.FromArgb(0xFF, 0x6F, 0xB5)))
                        gr.FillRectangle(b, track.X, track.Y, fill, track.Height);
            };
            g.Controls.Add(p);
            _dmaBar = p;
        }
        private Panel _ledClipping, _ledUnderflow;

        /// <summary>Runde Alarm-LED mit Beschriftung: gruen = ok, rot = Alarm.</summary>
        private void AddAlarmLed(GroupBox g, string text, int left, int top, Func<bool> alarm, out Panel led)
        {
            var p = new Panel { Left = left + 2, Top = top + (RowHeight - 12) / 2, Width = 12, Height = 12, BackColor = g.BackColor };
            p.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(_plainDvb2Ui ? ThemeMuted : alarm() ? ThemeDanger : ThemeSuccess))
                    e.Graphics.FillEllipse(brush, 0, 0, p.Width - 1, p.Height - 1);
                using (var pen = new Pen(ThemeFrame))
                    e.Graphics.DrawEllipse(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            g.Controls.Add(p);
            var lbl = MakeLabel(g, text, top);
            lbl.Left = p.Right + 6;
            lbl.Width = TextRenderer.MeasureText(text, lbl.Font).Width + 2;
            led = p;
        }

        private bool _syncModChecks;

        private void SyncModChecks()
        {
            if (ChkShortFrame == null || ChkPilots == null || cmbFrame == null || cmbPilots == null) return;
            _syncModChecks = true;
            try
            {
                ChkShortFrame.Checked = (cmbFrame.Text ?? "").IndexOf("short", StringComparison.OrdinalIgnoreCase) >= 0;
                ChkPilots.Checked = string.Equals(cmbPilots.Text, "On", StringComparison.OrdinalIgnoreCase);
            }
            finally { _syncModChecks = false; }
        }

        /// <summary>rowTop/xOffset/right wie bei AddTextRow: fuer zweispaltige Zeilen; right = rechter Rand des Feldes (0 = Gruppenrand).</summary>
        private ComboBox AddComboRow(GroupBox g, string label, string[] items, string defaultItem, int? rowTop = null, int xOffset = 0, int right = 0)
        {
            int top = rowTop ?? NextRowTop(g);
            var lbl = MakeLabel(g, label, top);
            lbl.Left += xOffset;
            ComboBox cmb = new FlexComboBox();
            cmb.Left = lbl.Right + 8;
            cmb.Top = top;
            cmb.Width = right > 0 ? right - cmb.Left : g.ClientSize.Width - lbl.Right - 20;
            cmb.Height = RowHeight - 6;
            cmb.DropDownStyle = ComboBoxStyle.DropDownList;
            cmb.Anchor = right > 0 ? AnchorStyles.Top | AnchorStyles.Left : AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cmb.Items.AddRange(items);
            if (defaultItem != null) cmb.SelectedItem = defaultItem;
            StyleInput(cmb, g);
            g.Controls.Add(cmb);
            return cmb;
        }

        /// <summary>NumericUpDown scrollt nativ um Increment * "Zeilen pro Mausrad-Raste" (Windows-
        /// Einstellung, i.d.R. 3) - ein Notch springt also z.B. um 3% statt 1%. Hier genau ein Increment
        /// pro vollem 120er-Notch, analog zu PreciseTrackBar.</summary>
        private static void UseExactWheelStep(NumericUpDown nud)
        {
            int accum = 0;
            nud.MouseWheel += (s, e) =>
            {
                if (e is HandledMouseEventArgs he) he.Handled = true;
                accum += e.Delta;
                int notches = accum / 120;
                accum -= notches * 120;
                if (notches != 0)
                    nud.Value = Math.Max(nud.Minimum, Math.Min(nud.Maximum, nud.Value + notches * nud.Increment));
            };
        }

        private NumericUpDown AddNumRow(GroupBox g, string label, decimal min, decimal max, decimal value, int decimals)
        {
            int top = NextRowTop(g);
            var lbl = MakeLabel(g, label, top);
            var nud = new NumericUpDown
            {
                Left = lbl.Right + 8,
                Top = top,
                Width = 120,
                Height = RowHeight - 6,
                DecimalPlaces = decimals,
                Minimum = min,
                Maximum = max,
                Increment = decimals > 0 ? (decimal)Math.Pow(10, -decimals) : 1,
                Value = Math.Max(min, Math.Min(max, value)),
            };
            StyleInput(nud, g);
            g.Controls.Add(nud);
            return nud;
        }

        /// <summary>WinForms-TrackBar bildet einen Mausrad-Tick nicht zuverlaessig 1:1 auf SmallChange
        /// ab - haengt von Maus/Treiber-Rundung beim WHEEL_DELTA (120 pro Notch) ab. Live bestaetigt:
        /// SmallChange=5 ergab pro Tick 6 statt 5. Diese Variante faengt WM_MOUSEWHEEL selbst ab und
        /// wendet WheelStep exakt pro vollem 120er-Notch an, unabhaengig von Maus/Treiber-Eigenheiten.</summary>
        private class PreciseTrackBar : FlexSlider
        {
            public int WheelStep { get; set; } = 1;

            /// <summary>Eigenes Event statt des geerbten MouseWheel/OnMouseWheel - letzteres ruft
            /// TrackBar.OnMouseWheel() auf, welches SELBST NOCHMAL (mit der urspruenglichen, ungenauen
            /// Logik) den Wert veraendert. Live bestaetigt: dadurch wurden aus WheelStep=5 tatsaechlich
            /// 11 (5 von hier + 6 von TrackBar.OnMouseWheel obendrauf). Aussenstehende Handler (Debounce-
            /// Timer fuer Live-MQTT-Publish) muessen sich auf DIESES Event haengen, nicht auf MouseWheel.</summary>
            public event EventHandler WheelStepped;
            private int _wheelAccum;

            protected override void WndProc(ref Message m)
            {
                const int WM_MOUSEWHEEL = 0x020A;
                if (m.Msg == WM_MOUSEWHEEL)
                {
                    int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                    _wheelAccum += delta;
                    int notches = _wheelAccum / 120;
                    _wheelAccum -= notches * 120;
                    if (notches != 0)
                    {
                        Value = Math.Max(Minimum, Math.Min(Maximum, Value + notches * WheelStep));
                        WheelStepped?.Invoke(this, EventArgs.Empty);
                    }
                    return; // native TBM_LINEUP/-DOWN- UND OnMouseWheel-Handling bewusst NICHT aufrufen
                }
                base.WndProc(ref m);
            }
        }

        /// <summary>wheelStep == null: klassische TrackBar, native SmallChange-basierte Mausrad-
        /// Behandlung (unveraendertes Verhalten fuer bestehende Aufrufer). wheelStep != null: exakte
        /// Mausrad-Schrittweite ueber PreciseTrackBar (siehe deren Doku).</summary>
        private (FlexSlider trackBar, Label valueLabel) AddSliderRow(GroupBox g, string label, int min, int max, int? wheelStep = null, int? rightEdge = null)
        {
            int top = NextRowTop(g);
            var lbl = MakeLabel(g, label, top);
            // rightEdge: rechte Kante von Regler + Wert (z.B. nur die linke Spalte); Standard = Gruppenbreite
            int valWidth = rightEdge.HasValue ? 70 : 75;
            var valLbl = new Label
            {
                Left = (rightEdge ?? g.ClientSize.Width - 10) - valWidth,
                Top = top,
                Width = valWidth,
                Height = RowHeight,
                ForeColor = ThemeAccent,
                Font = new Font(Font, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
            };
            FlexSlider tb = wheelStep.HasValue ? new PreciseTrackBar { WheelStep = wheelStep.Value } : new FlexSlider();
            tb.Left = lbl.Right + 8;
            tb.Top = top;
            tb.Width = valLbl.Left - (lbl.Right + 8) - 8;
            tb.Height = RowHeight + 12;
            tb.Minimum = min;
            tb.Maximum = max;
            tb.TickStyle = TickStyle.None;
            tb.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            // Der Regler ist hoeher als die Beschriftung und der Wert: beide vertikal zur Mitte des Reglers ausrichten.
            lbl.Top = tb.Top + (tb.Height - lbl.Height) / 2;
            valLbl.Top = tb.Top + (tb.Height - valLbl.Height) / 2;
            g.Controls.Add(tb);
            g.Controls.Add(valLbl);
            return (tb, valLbl);
        }

        // Zwei Regler in einer Zeile (Zeilentitel links, dann zwei Spalten mit je Regler + Wert); die Spalten sind
        // so breit wie die Haelfte des Platzes neben dem Titel, die Regler also etwa halb so breit wie in AddSliderRow.
        private (int x0, int cellW, int valW, int gap) SliderPairGeometry(GroupBox g)
        {
            const int titleW = 100, gap = 16, valW = 60;
            int x0 = 10 + titleW + 8;
            int cellW = (g.ClientSize.Width - 10 - x0 - gap) / 2;
            return (x0, cellW, valW, gap);
        }

        private void AddSliderPairHeader(GroupBox g, string left, string right)
        {
            var (x0, cellW, valW, gap) = SliderPairGeometry(g);
            int top = NextRowTop(g);
            foreach (var (text, x) in new[] { (left, x0), (right, x0 + cellW + gap) })
                g.Controls.Add(new Label { Text = text, Left = x, Top = top, Width = cellW, Height = 18, ForeColor = ThemeText, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft });
        }

        private ((FlexSlider, Label), (FlexSlider, Label)) AddSliderPairRow(GroupBox g, string title, (int min, int max) a, (int min, int max) b)
        {
            var (x0, cellW, valW, gap) = SliderPairGeometry(g);
            int top = NextRowTop(g);
            var lbl = MakeLabel(g, title, top);
            lbl.Width = 100;
            lbl.Top = top + (RowHeight + 12 - lbl.Height) / 2;   // zur Mitte der (hoeheren) Regler

            (FlexSlider, Label) Cell(int x, int min, int max)
            {
                var val = new Label { Left = x + cellW - valW, Top = top, Width = valW, Height = RowHeight, ForeColor = ThemeAccent, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight };
                var tb = new PreciseTrackBar { WheelStep = 1, Left = x, Top = top, Width = cellW - valW - 4, Height = RowHeight + 12, Minimum = min, Maximum = max, TickStyle = TickStyle.None };
                g.Controls.Add(tb);
                g.Controls.Add(val);
                return (tb, val);
            }
            return (Cell(x0, a.min, a.max), Cell(x0 + cellW + gap, b.min, b.max));
        }

        private static int ParseSliderValue(string v, double scale, int min, int max)
        {
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                d = 0;
            int scaled = (int)Math.Round(d * scale);
            return Math.Max(min, Math.Min(max, scaled));
        }

        private static string FormatSliderValue(int value, double scale, string decimals, string suffix)
        {
            return (value / scale).ToString(decimals, CultureInfo.InvariantCulture) + suffix;
        }


        /// <summary>Erzeugt einen FlexButton im OpenTuner-Look (siehe SetToggleImage) - Start-Zustand "Off".</summary>
        // Buttons auf den Gruppenrahmen: 48 x 26 wie "TELE" in OpenReceiver, breiter nur, wenn Text bzw. Icon es brauchen.
        // ConnectButtonWidth gilt nur noch fuer AddActionButton.
        private const int ConnectButtonWidth = 100, ConnectButtonHeight = 26;
        private const int ButtonMinWidth = 48;

        private static int FittedWidth(Button b) => Math.Max(ButtonMinWidth, TextRenderer.MeasureText(b.Text, b.Font).Width + (b.Image != null ? 30 : 8));

        /// <summary>Standardschrift der Eingabeelemente wie im Chip-Tab von OpenTuner: Segoe UI Semibold 10, normaler Schnitt (NumericUpDown, Dropdown, TextBox, CheckBox).</summary>
        private static Font ListFont() { return new Font("Segoe UI Semibold", 9F, FontStyle.Regular, GraphicsUnit.Point, (byte)0); }
        private static Font InputFont() { return new Font("Segoe UI Semibold", 10F, FontStyle.Regular, GraphicsUnit.Point, (byte)0); }

        /// <summary>Kleines Button-Mass: 23 hoch, mindestens 40 breit (Text + 8); rechte Kante und Mitte bleiben.</summary>
        private static void ShrinkButton(Button b)
        {
            int right = b.Right;
            b.Top += (b.Height - 22) / 2;
            b.Height = 23;
            b.Width = Math.Max(40, TextRenderer.MeasureText(b.Text, b.Font).Width + 8);
            b.Left = right - b.Width;
        }

        /// <summary>Buttons auf den Gruppenrahmen: 23 hoch, mindestens 40 breit (Text + 8), Abstand 4. Reihenfolge von rechts
        /// nach links; der rechte Rand des ersten bleibt.</summary>
        private static void ShrinkFrameButtons(params Button[] rightToLeft)
        {
            int right = rightToLeft[0].Right;
            foreach (var b in rightToLeft)
            {
                ShrinkButton(b);
                b.Top += 2;   // Textmitte auf Hoehe des Gruppennamens
                b.Left = right - b.Width;
                right = b.Left - 4;
            }
        }

        private Button AddProfileButton(Control flow, string text, EventHandler onClick)
        {
            var btn = new FlexButton
            {
                Text = text,
                Height = ConnectButtonHeight,
                Margin = new Padding(4),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
            };
            btn.FlatAppearance.BorderSize = 0;
            SetToggleImage(btn, false);
            btn.Click += onClick;
            flow.Controls.Add(btn);
            btn.Width = FittedWidth(btn);   // erst hier gilt die Schrift des Fensters
            return btn;
        }

        /// <summary>
        /// Setzt den Zustand eines FlexButton (OpenTuner-Look, wie dort gezeichnet): aktiv = blau, sonst dunkel glaenzend.
        /// </summary>
        private static void SetToggleImage(Button btn, bool active)
        {
            if (btn is FlexButton flex)
                flex.Active = active;
        }
        /// <summary>Knoepfe, die nur manchmal etwas zu tun haben: blau, solange sie bedienbar sind, sonst grau.</summary>
        private static void LightWhenEnabled(params Button[] buttons)
        {
            foreach (var flex in buttons.OfType<FlexButton>()) flex.LitWhenEnabled = true;
        }

        /// <summary>Blitzt einen Einmal-Aktions-Button (Apply/Save, KEIN echter Toggle-Zustand wie bei den
        /// Profil-Buttons) kurz im "On"-Look auf - reines Klick-Feedback, siehe Control-Tab "Apply
        /// Modulator"/"Save"/"Apply Settings".</summary>
        private static void FlashButtonActive(Button btn, int durationMs = 400)
        {
            SetToggleImage(btn, true);
            var timer = new System.Windows.Forms.Timer { Interval = durationMs };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                timer.Dispose();
                SetToggleImage(btn, false);
            };
            timer.Start();
        }

        private Button AddActionButton(GroupBox g, string text, int top, Color foreColor)
        {
            var btn = new FlexButton
            {
                Text = text,
                Left = g.ClientSize.Width - 20 - ConnectButtonWidth,
                Top = top,
                Width = ConnectButtonWidth,
                Height = ConnectButtonHeight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                ForeColor = foreColor,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
            };
            btn.FlatAppearance.BorderSize = 0;
            SetToggleImage(btn, false);
            g.Controls.Add(btn);
            return btn;
        }

        private Button AddSettingsActionButton(string text, int left, int top, int width, EventHandler onClick, Control parent = null)
        {
            var btn = new FlexButton { Text = text, Left = left, Top = top, Width = width, Height = ConnectButtonHeight, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            btn.FlatAppearance.BorderSize = 0;
            SetToggleImage(btn, false);
            if (onClick != null) btn.Click += onClick;
            (parent ?? panelProfile).Controls.Add(btn);
            // left + width gibt die rechte Kante vor: braucht der Text mehr Platz, waechst der Button nach links
            btn.Width = FittedWidth(btn);
            btn.Left = left + width - btn.Width;
            btn.BringToFront();
            return btn;
        }

        /// <summary>Button auf dem oberen Rahmen einer Gruppe, rechtsbuendig (wie DEF/Restart im Tab "Profile"). Kind des
        /// Tab-Panels, nicht der GroupBox, sonst schneidet diese den ueberstehenden Teil ab.</summary>
        private Button AddFrameButton(Control parent, GroupBox g, string text, EventHandler onClick = null)
        {
            return AddSettingsActionButton(text, g.Right - ButtonMinWidth - 10, g.Top - 7, ButtonMinWidth, onClick, parent);
        }
    }
}
