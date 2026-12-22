using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Gruppen einklappen (Klick auf den Titel, wie CustomGroupBox in OpenTuner: offen weisses Dreieck nach
    /// unten, eingeklappt oranges nach rechts). Was darunter liegt, rueckt nach; bei zwei Spalten erst, wenn beide Platz
    /// machen. Buttons auf dem Rahmen (PTT, Save ...) bleiben sichtbar.</summary>
    public partial class PlutoForm
    {
        private const int FoldedHeight = 18;   // die Inhalte beginnen ab 18 und bleiben so verborgen

        // Ausgangslage je Tab-Panel: daraus wird jede Anordnung neu berechnet
        private readonly Dictionary<Control, Dictionary<Control, Rectangle>> _unfolded = new Dictionary<Control, Dictionary<Control, Rectangle>>();

        private bool IsFolded(GroupBox g) => g.Text.Length > 0 && _localSettings != null && _localSettings.FoldedGroups.Contains(g.Text);

        private static bool OnFoldTitle(GroupBox g, Point at)
        {
            if (g.Text.Length == 0 || at.Y > g.Font.Height + 2 || at.X < 6) return false;
            using (var bold = GroupTitleFont())
                return at.X <= 30 + TextRenderer.MeasureText(g.Text, bold).Width;
        }

        private void EnableFold(GroupBox g)
        {
            g.MouseMove += (s, e) => g.Cursor = OnFoldTitle(g, e.Location) ? Cursors.Hand : Cursors.Default;
            g.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left && OnFoldTitle(g, e.Location)) ToggleFold(g); };
        }

        private void ToggleFold(GroupBox g)
        {
            if (!_localSettings.FoldedGroups.Remove(g.Text)) _localSettings.FoldedGroups.Add(g.Text);
            ArrangeGroups(g.Parent);
            _localSettingsManager.SaveSettings(_localSettings);
        }

        /// <summary>Nach dem Laden der Einstellungen: die gemerkten Gruppen wieder einklappen.</summary>
        private void ApplyFolds()
        {
            foreach (var panel in AllControls(this).OfType<GroupBox>().Where(IsFolded).Select(g => g.Parent).Distinct().ToList())
                ArrangeGroups(panel);
        }

        private static IEnumerable<Control> AllControls(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                yield return c;
                foreach (var child in AllControls(c)) yield return child;
            }
        }

        private void ArrangeGroups(Control panel)
        {
            var scroll = panel as ScrollableControl;
            if (scroll != null && scroll.AutoScroll) scroll.AutoScrollPosition = Point.Empty;
            if (!_unfolded.TryGetValue(panel, out var home))
                _unfolded[panel] = home = panel.Controls.Cast<Control>().ToDictionary(c => c, c => c.Bounds);

            var groups = home.Keys.OfType<GroupBox>().OrderBy(g => home[g].Top).ToList();
            // eine Gruppe ohne Titel ist die rechte Haelfte ihrer Nachbarin und klappt mit ihr
            bool Folded(GroupBox g) => IsFolded(g) || (g.Text.Length == 0 && groups.Any(o => o != g && home[o].Top == home[g].Top && IsFolded(o)));

            var now = new Dictionary<GroupBox, Rectangle>();
            foreach (var g in groups)
            {
                var was = home[g];
                var above = now.Keys.Where(h => home[h].Bottom <= was.Top + 2 && home[h].Left < was.Right && home[h].Right > was.Left).ToList();
                int top = above.Count == 0 ? was.Top : above.Max(h => now[h].Bottom) + (was.Top - above.Max(h => home[h].Bottom));
                now[g] = new Rectangle(was.Left, top, was.Width, Folded(g) ? FoldedHeight : was.Height);
            }

            panel.SuspendLayout();
            foreach (var g in groups)
            {
                g.SetBounds(g.Left, now[g].Top, g.Width, now[g].Height);
                g.Invalidate();
            }
            // Buttons und Felder auf bzw. ueber einer Gruppe wandern mit ihr
            foreach (var c in home.Keys.Where(c => !(c is GroupBox)))
            {
                var was = home[c];
                var middle = new Point(was.Left + was.Width / 2, was.Top + was.Height / 2);
                var owner = groups.LastOrDefault(g => Rectangle.FromLTRB(home[g].Left, home[g].Top - 12, home[g].Right, home[g].Bottom).Contains(middle));
                if (owner != null) c.Top = was.Top + now[owner].Top - home[owner].Top;
            }
            if (_notesPanel != null && _notesPanel.Visible && IsFolded(_grpSpectrum)) ToggleNotes();   // das Textfeld liegt ueber dem Spektrum
            panel.ResumeLayout();
            panel.Invalidate(true);
        }
    }
}
