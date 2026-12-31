using System;
using System.Drawing;
using System.Windows.Forms;

namespace DH1RK
{
    // Windows cannot make the scroll bar of a single panel narrower, so this lies over it: the left part shows the
    // page background, the right 60 % a bar of its own (track and thumb, no arrows). The panel keeps scrolling itself.
    public sealed class ThinScrollBar : Control
    {
        private readonly ScrollableControl _target;
        private readonly Timer _sync = new Timer { Interval = 100 };
        private int _value, _max, _page;
        private int _grab = -1;   // distance mouse - thumb top while dragging

        private ThinScrollBar(ScrollableControl target)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            _target = target;
            Visible = false;
            _sync.Tick += (s, e) => Sync();
            _sync.Start();
        }

        /// <summary>Puts the narrow bar over the vertical scroll bar of `target`; its parent must be an ordinary control.</summary>
        public static void Attach(ScrollableControl target)
        {
            var bar = new ThinScrollBar(target);
            target.Parent.Controls.Add(bar);
            bar.Sync();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _sync.Dispose();
            base.Dispose(disposing);
        }

        private void Sync()
        {
            var scroll = _target.VerticalScroll;
            if (!scroll.Visible) { Visible = false; return; }
            int width = SystemInformation.VerticalScrollBarWidth;
            var bounds = new Rectangle(_target.Right - width, _target.Top, width, _target.Height);
            bool moved = Bounds != bounds || _value != scroll.Value || _max != scroll.Maximum || _page != scroll.LargeChange;
            _value = scroll.Value; _max = scroll.Maximum; _page = scroll.LargeChange;
            Bounds = bounds;
            if (!Visible) { Visible = true; BringToFront(); }
            if (moved) Invalidate();
        }

        private int BarWidth => (int)Math.Round(Width * 0.6);
        private int Range => Math.Max(1, _max - _page + 1);
        private int ThumbHeight => Math.Min(Height, Math.Max(24, (int)((long)Height * _page / Math.Max(1, _max + 1))));
        private int ThumbTop => (int)((long)(Height - ThumbHeight) * Math.Min(_value, Range) / Range);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_target.BackColor);
            using (var track = new SolidBrush(Color.FromArgb(235, 235, 235)))
                g.FillRectangle(track, Width - BarWidth, 0, BarWidth, Height);
            using (var thumb = new SolidBrush(Color.FromArgb(120, 120, 120)))
                g.FillRectangle(thumb, Width - BarWidth + 2, ThumbTop, BarWidth - 4, ThumbHeight);
        }

        private void ScrollTo(int thumbTop)
        {
            int space = Math.Max(1, Height - ThumbHeight);
            int value = (int)((long)Math.Max(0, Math.Min(space, thumbTop)) * Range / space);
            _target.AutoScrollPosition = new Point(0, value);
            Sync();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            bool onThumb = e.Y >= ThumbTop && e.Y < ThumbTop + ThumbHeight;
            _grab = onThumb ? e.Y - ThumbTop : ThumbHeight / 2;
            if (!onThumb) ScrollTo(e.Y - _grab);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_grab >= 0) ScrollTo(e.Y - _grab);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _grab = -1;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _target.AutoScrollPosition = new Point(0, _value - e.Delta / 2);
            Sync();
        }
    }
}
