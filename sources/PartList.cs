using System;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace DH1RK
{
    /// <summary>Liste der Kommandoteile: Bereichsauswahl (Shift/Strg) und je Zeile ein Haken. Ein Klick auf den Haken
    /// laesst die Auswahl stehen, damit er fuer alle markierten Zeilen gelten kann; Leertaste ebenso.</summary>
    internal sealed class PartList : ListBox
    {
        /// <summary>Haken angeklickt (Index der Zeile) oder Leertaste (-1 = alle markierten).</summary>
        public event Action<int> Toggle;

        public PartList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            SelectionMode = SelectionMode.MultiExtended;
        }

        private int BoxWidth => ItemHeight + 4;

        // Spalten (Proportionalschrift): [Name] | + | Command
        private const int NameWidth = 170, AttachWidth = 16;
        /// <summary>Linker Rand der Spalte "Command" innerhalb der Liste.</summary>
        public int CommandLeft => BoxWidth + NameWidth + AttachWidth;

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var part = (CommandPart)Items[e.Index];
            var state = part.Enabled ? CheckBoxState.CheckedNormal : CheckBoxState.UncheckedNormal;
            var size = CheckBoxRenderer.GetGlyphSize(e.Graphics, state);
            CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(e.Bounds.Left + 2, e.Bounds.Top + (e.Bounds.Height - size.Height) / 2), state);
            bool selected = (e.State & DrawItemState.Selected) != 0;
            var color = selected ? SystemColors.HighlightText : part.Enabled ? ForeColor : Color.Gray;
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            Rectangle Column(int x, int width) => new Rectangle(e.Bounds.Left + x, e.Bounds.Top, width, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, "[" + part.Name + "]", Font, Column(BoxWidth, NameWidth), color, flags | TextFormatFlags.EndEllipsis);
            if (part.Attach) TextRenderer.DrawText(e.Graphics, "+", Font, Column(BoxWidth + NameWidth, AttachWidth), color, flags);
            TextRenderer.DrawText(e.Graphics, part.Text, Font, Column(CommandLeft, Math.Max(0, e.Bounds.Width - CommandLeft)), color, flags | TextFormatFlags.EndEllipsis);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space)
            {
                e.Handled = e.SuppressKeyPress = true;
                Toggle?.Invoke(-1);
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void WndProc(ref Message m)
        {
            // WM_LBUTTONDOWN / WM_LBUTTONDBLCLK auf dem Haken: nicht an die Liste weitergeben (Auswahl bleibt)
            if (m.Msg == 0x201 || m.Msg == 0x203)
            {
                var at = new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16)));
                int index = IndexFromPoint(at);
                if (index >= 0 && at.X < BoxWidth && GetItemRectangle(index).Contains(at))
                {
                    Focus();
                    Toggle?.Invoke(index);
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }
}
