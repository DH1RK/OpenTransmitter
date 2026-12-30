using Serilog;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>"Boost your Karma" und "Help" als kleine Buttons in der Titelleiste, wie in OpenReceiver
    /// (Forms\Main\MainForm.Donate.cs). Die Titelleiste gehoert Windows, deshalb ist jeder Button ein eigenes Fenster ohne
    /// Rahmen, das darueber liegt und dem Hauptfenster folgt.</summary>
    public partial class PlutoForm
    {
        private const string DonateUrl = "https://paypal.me/dh1rk";
        private const string HelpUrl = "https://www.dh1rk.de/opentransmitter/";

        private const string VideoGuideUrl = "https://www.youtube.com";    // die Startseite, bis es das Video gibt

        private TitleBarButtonWindow _donateButton, _helpButton;
        private ContextMenuStrip _helpMenu;

        private void BuildTitleBarButtons()
        {
            _donateButton = new TitleBarButtonWindow("\u2665 Boost your Karma", "Donate: support the development (opens PayPal in the browser)");
            _donateButton.Clicked += () => OpenInBrowser(DonateUrl);
            _helpButton = new TitleBarButtonWindow("Help", "Website, video guide and disclaimer");
            _helpMenu = new ContextMenuStrip { Font = new Font("Segoe UI Semibold", 10f), ShowImageMargin = false };
            _helpMenu.Items.Add("Website", null, (s, e) => OpenInBrowser(HelpUrl));
            _helpMenu.Items.Add("Video guide", null, (s, e) => OpenInBrowser(VideoGuideUrl));
            _helpMenu.Items.Add("Disclaimer", null, (s, e) => Disclaimer.Show(this, out _));
            DarkTheme.ApplyMenu(_helpMenu);
            _helpButton.Clicked += () =>
            {
                Activate();    // damit ein Klick daneben das Menue schliesst
                _helpMenu.Show(new Point(_helpButton.Left, _helpButton.Bottom));
            };
            Shown += (s, e) =>
            {
                _donateButton.Owner = this;
                _helpButton.Owner = this;
                PlaceTitleBarButtons();
            };
            Move += (s, e) => PlaceTitleBarButtons();
            Resize += (s, e) => PlaceTitleBarButtons();
            TextChanged += (s, e) => PlaceTitleBarButtons();
            FormClosed += (s, e) => { _donateButton.Dispose(); _helpButton.Dispose(); _helpMenu.Dispose(); };
        }

        // "Help" steht rechts, "Boost your Karma" links davon; bei schmalem Fenster faellt zuerst dieses weg
        private void PlaceTitleBarButtons()
        {
            if (_donateButton == null || _donateButton.IsDisposed || _donateButton.Owner == null || !IsHandleCreated) return;

            // die Fensterknoepfe geben Hoehe und rechte Grenze vor
            if (!(Visible && WindowState != FormWindowState.Minimized
                && DwmGetWindowAttribute(Handle, 5 /* DWMWA_CAPTION_BUTTON_BOUNDS */, out WindowRectangle buttons, Marshal.SizeOf(typeof(WindowRectangle))) == 0
                && buttons.Bottom > buttons.Top))
            {
                _donateButton.Visible = _helpButton.Visible = false;
                return;
            }

            GetWindowRect(Handle, out var window);
            PlaceCompactButton(window.Left + (buttons.Left + buttons.Right) / 2);   // "Maximieren" ist der mittlere Knopf
            int height = Math.Max(16, buttons.Bottom - buttons.Top - 6);
            int top = window.Top + buttons.Top + 3;
            int right = window.Left + buttons.Left - 8;
            int titleEnd = window.Left + TextRenderer.MeasureText(Text, SystemFonts.CaptionFont).Width + 50;

            foreach (var button in new[] { _helpButton, _donateButton })
            {
                int width = button.WidthFor(height);
                int left = right - width;
                bool fits = left > titleEnd;
                if (fits) button.Bounds = new Rectangle(left, top, width, height);
                button.Visible = fits;
                right = left - 4;
            }
        }

        private static void OpenInBrowser(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warning(ex, "Seite {Url} nicht geoeffnet", url); }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out WindowRectangle value, int size);
    }

    /// <summary>Der Button selbst: er nimmt dem Hauptfenster nie den Fokus.</summary>
    internal sealed class TitleBarButtonWindow : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        private readonly string _caption;
        private readonly ToolTip _tip = new ToolTip { ShowAlways = true };
        private Font _font;
        private bool _hover;

        public event Action Clicked;

        public TitleBarButtonWindow(string caption, string tip)
        {
            _caption = caption;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(1, 1);
            BackColor = DarkTheme.Frame;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            ResizeRedraw = true;
            _tip.SetToolTip(this, tip);
        }

        private Font FontFor(int height)
        {
            float size = Math.Max(10, height * 0.62f);
            if (_font == null || _font.Size != size)
            {
                _font?.Dispose();
                _font = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
            }
            return _font;
        }

        public int WidthFor(int height) => TextRenderer.MeasureText(_caption, FontFor(height)).Width + 14;

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return p;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var back = new SolidBrush(_hover ? Color.FromArgb(63, 70, 76) : BackColor))
                e.Graphics.FillRectangle(back, ClientRectangle);
            TextRenderer.DrawText(e.Graphics, _caption, FontFor(Height), ClientRectangle, Color.FromArgb(100, 180, 255),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left) Clicked?.Invoke();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _tip.Dispose(); _font?.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
