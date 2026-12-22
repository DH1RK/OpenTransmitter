using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Buttons in einem festen Raster aus Zeilen und Spalten. Im Modus "Reorga" werden sie mit der Maus auf ein
    /// anderes Feld gezogen (belegt: die beiden tauschen); Luecken bleiben erhalten.</summary>
    public sealed class ButtonGrid : Panel
    {
        private const int RowPitch = 32;   // Button 26 + Abstand

        private readonly Dictionary<Button, int> _cells = new Dictionary<Button, int>();
        private Button _dragged;
        private Point _from;
        private int _target = -1;
        private bool _reorga, _wasActive;

        /// <summary>Anzahl der Spalten.</summary>
        public int Columns = 5;
        /// <summary>Feste Zeilenzahl; 0 = so viele wie belegt (beim Umordnen eine freie mehr).</summary>
        public int FixedRows;

        /// <summary>Ein Button wurde auf ein anderes Feld gezogen.</summary>
        public event Action Moved;

        public ButtonGrid() { DoubleBuffered = true; }

        public bool Reorga
        {
            get { return _reorga; }
            set
            {
                _reorga = value;
                _dragged = null;
                _target = -1;
                Cursor = value ? Cursors.SizeAll : Cursors.Default;
                Arrange();
            }
        }

        public int CellWidth => Math.Max(1, (Width - SystemInformation.VerticalScrollBarWidth * (FixedRows == 0 ? 1 : 0)) / Columns);

        public int CellOf(Button b) => _cells.TryGetValue(b, out int cell) ? cell : -1;

        private int Rows => FixedRows > 0 ? FixedRows : (_cells.Count == 0 ? 0 : _cells.Values.Max() / Columns + 1) + (_reorga ? 1 : 0);

        /// <summary>Button (schon Kind des Rasters) auf ein Feld setzen; ist es belegt oder ungueltig, auf das naechste freie.</summary>
        public void Place(Button b, int cell)
        {
            bool isNew = !_cells.ContainsKey(b);
            _cells.Remove(b);
            int max = FixedRows > 0 ? FixedRows * Columns : int.MaxValue;
            if (cell < 0 || cell >= max) cell = 0;
            while (_cells.ContainsValue(cell)) cell = (cell + 1) % max;
            _cells[b] = cell;
            if (!isNew) return;

            b.MouseDown += (s, e) =>
            {
                if (!_reorga || e.Button != MouseButtons.Left) return;
                _dragged = b;
                _from = e.Location;
                _wasActive = b is FlexButton f && f.Active;
            };
            b.MouseMove += (s, e) =>
            {
                if (_dragged != b) return;
                var drag = SystemInformation.DragSize;
                if (_target < 0 && Math.Abs(e.X - _from.X) <= drag.Width && Math.Abs(e.Y - _from.Y) <= drag.Height) return;
                if (b is FlexButton f) f.Active = true;
                int cellNow = CellAt(PointToClient(b.PointToScreen(e.Location)));
                if (cellNow != _target) { _target = cellNow; Invalidate(); }
            };
            b.MouseUp += (s, e) =>
            {
                if (_dragged != b) return;
                _dragged = null;
                int to = _target;
                _target = -1;
                if (b is FlexButton f) f.Active = _wasActive;
                Invalidate();
                if (to >= 0) MoveTo(b, to);
            };
            b.Disposed += (s, e) => _cells.Remove(b);
        }

        public void MoveTo(Button b, int cell)
        {
            int old = CellOf(b);
            if (old < 0 || cell == old) return;
            var other = _cells.FirstOrDefault(p => p.Value == cell).Key;
            if (other != null) _cells[other] = old;
            _cells[b] = cell;
            Arrange();
            Moved?.Invoke();
        }

        /// <summary>Feld unter dem Punkt (Koordinaten des Rasters), -1 = ausserhalb.</summary>
        public int CellAt(Point p)
        {
            int col = (p.X - AutoScrollPosition.X) / CellWidth, row = (p.Y - AutoScrollPosition.Y) / RowPitch;
            if (p.X < 0 || p.Y < 0 || col >= Columns || row >= Rows) return -1;
            return row * Columns + col;
        }

        public void Arrange()
        {
            SuspendLayout();
            foreach (var p in _cells)
                p.Key.Location = new Point(p.Value % Columns * CellWidth + AutoScrollPosition.X, p.Value / Columns * RowPitch + AutoScrollPosition.Y);
            ResumeLayout();
            AutoScrollMinSize = AutoScroll ? new Size(0, Rows * RowPitch) : Size.Empty;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!_reorga) return;

            // die Felder zeigen, das Ziel beim Ziehen farbig
            using (var pen = new Pen(DarkTheme.Surface) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
            using (var target = new Pen(Color.Orange, 2))
                for (int i = 0; i < Rows * Columns; i++)
                {
                    var r = new Rectangle(i % Columns * CellWidth + AutoScrollPosition.X, i / Columns * RowPitch + AutoScrollPosition.Y, CellWidth - 6, 26);
                    e.Graphics.DrawRectangle(i == _target ? target : pen, r);
                    if (i == _target) e.Graphics.DrawRectangle(target, Rectangle.Inflate(r, 1, 1));
                }
        }
    }
}
