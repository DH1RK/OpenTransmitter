using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Serilog;

namespace DH1RK
{
    /// <summary>"Compare" (Tab "Command"): zwei Kommando-Vorlagen nebeneinander, entweder Teil fuer Teil oder als fertige
    /// Kommandozeile mit den Werten der Maske. Unterschiede sind farbig; Teile lassen sich von A nach B kopieren.</summary>
    public partial class PlutoForm
    {
        private sealed class TemplateSource
        {
            public string Text, Key, Original;
            /// <summary>Ausgelieferte Vorlage (defaults\templates): nur lesen.</summary>
            public bool Default;
            public CommandTemplate Template;
            public bool Changed { get { return !Default && Json(Template) != Original; } }
            public override string ToString() { return Text + (Changed ? "  *" : ""); }
        }

        private sealed class TemplateRow
        {
            public string Name;
            public CommandPart A, B;
        }

        /// <summary>Alle Vorlagen: je Variante die gespeicherte bzw. gerade im Tab bearbeitete und dahinter die ausgelieferte.</summary>
        private List<TemplateSource> TemplateCompareSources()
        {
            var list = new List<TemplateSource>();
            foreach (var key in EncoderHardware.Keys)
            {
                var t = _templateEdits.TryGetValue(key, out var edit) ? FromJson(Json(edit.Template)) : CommandTemplate.Load(key);
                if (t != null) list.Add(new TemplateSource { Text = key, Key = key, Template = t, Original = Json(t) });
                var d = CommandTemplate.LoadDefault(key);
                if (d != null) list.Add(new TemplateSource { Text = key + "  - default", Key = key, Default = true, Template = d, Original = Json(d) });
            }
            return list;
        }

        /// <summary>Teile beider Vorlagen nach Namen zugeordnet, in der Reihenfolge von A; Teile, die nur B hat, stehen hinter ihrem Vorgaenger.</summary>
        private static List<TemplateRow> MergeTemplateParts(CommandTemplate a, CommandTemplate b)
        {
            var rows = new List<TemplateRow>();
            string Name(CommandPart p, Dictionary<string, int> seen)
            {
                seen.TryGetValue(p.Name, out int n);
                seen[p.Name] = n + 1;
                return n == 0 ? p.Name : p.Name + " #" + (n + 1);
            }
            var seenA = new Dictionary<string, int>();
            foreach (var p in a.Parts) rows.Add(new TemplateRow { Name = Name(p, seenA), A = p });
            var seenB = new Dictionary<string, int>();
            int after = -1;
            foreach (var p in b.Parts)
            {
                string name = Name(p, seenB);
                int i = rows.FindIndex(r => r.Name == name);
                if (i >= 0) { rows[i].B = p; after = i; }
                else { rows.Insert(after + 1, new TemplateRow { Name = name, B = p }); after++; }
            }
            return rows;
        }

        private static string PartCell(CommandPart p)
        {
            return p == null ? "-" : (p.Enabled ? "" : "(off) ") + (p.Attach ? "+ " : "") + p.Text + (p.Quote ? "   (quoted)" : "");
        }

        /// <summary>Die Kommandozeile der Vorlage mit den Werten der Maske, je Teil; null im Wert = Fehler der Vorlage.</summary>
        private Dictionary<CommandPart, string> RenderedParts(TemplateSource s, out string error, out string program)
        {
            program = Path.GetFileName(EnginePath(s.Template) ?? s.Template.Engine);
            string destination = EncoderHardware.CodecOf(s.Key) == "AV1" ? Av1TspLocalDest : Btn_Status_LOCAL ? Local_IP : Pluto_IP;
            var spans = new Dictionary<CommandPart, Tuple<int, int>>();
            string args = s.Template.Render(CommandValues(s.Key, destination), out error, spans);
            var result = new Dictionary<CommandPart, string>();
            if (args == null) return result;
            foreach (var p in s.Template.Parts)
                result[p] = spans.TryGetValue(p, out var span) ? args.Substring(span.Item1, span.Item2).Trim()
                    : p.Enabled ? "(left out, empty value)" : "(off)";
            return result;
        }

        private void ShowTemplateCompare()
        {
            var sources = TemplateCompareSources();
            if (sources.Count == 0) return;
            string current = _cmbTemplate.Text;
            var first = sources.FirstOrDefault(s => !s.Default && s.Key == current) ?? sources[0];
            var second = sources.FirstOrDefault(s => s.Default && s.Key == first.Key) ?? sources.FirstOrDefault(s => s != first) ?? first;
            using (var f = TemplateCompareDialog(sources, first, second))
                f.ShowDialog(this);
        }

        private Form TemplateCompareDialog(List<TemplateSource> sources, TemplateSource first, TemplateSource second)
        {
            var f = new Form { Text = "Compare command templates", ClientSize = new Size(900, 660), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, ShowInTaskbar = false };
            var a = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 34, Top = 12, Width = 380 };
            var b = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 452, Top = 12, Width = 436 };
            var sameCodec = new FlexCheckBox { Text = "Same codec", Left = 12, Top = 44, AutoSize = true, Checked = false };
            var onlyDiff = new FlexCheckBox { Text = "Only differences", Left = 118, Top = 44, AutoSize = true, Checked = false };
            var view = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 250, Top = 41, Width = 130 };
            view.Items.AddRange(new object[] { "Parts", "Command line" });
            view.SelectedIndex = 0;
            var summary = new Label { Left = 664, Top = 46, Width = 116, Height = 20, TextAlign = ContentAlignment.MiddleRight };
            var grid = new DataGridView
            {
                Left = 12, Top = 74, Width = 876, Height = 540, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                EnableHeadersVisualStyles = false, BorderStyle = BorderStyle.FixedSingle, BackgroundColor = DarkTheme.Input, GridColor = DarkTheme.Surface,
            };
            foreach (var style in new[] { grid.DefaultCellStyle, grid.ColumnHeadersDefaultCellStyle })
            {
                style.BackColor = style.SelectionBackColor = DarkTheme.Input;
                style.ForeColor = style.SelectionForeColor = Color.White;
            }
            grid.DefaultCellStyle.SelectionBackColor = DarkTheme.Surface;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            var colName = grid.Columns[grid.Columns.Add("name", "Part")];
            var colA = grid.Columns[grid.Columns.Add("a", "A")];
            var colB = grid.Columns[grid.Columns.Add("b", "B")];
            colName.FillWeight = 22; colA.FillWeight = 39; colB.FillWeight = 39;
            foreach (DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;

            var toB = new FlexButton { Text = "A \u2192 B", Left = 510, Top = 41, Width = 66, Height = 26, Enabled = false };
            var toA = new FlexButton { Text = "A \u2190 B", Left = 582, Top = 41, Width = 66, Height = 26, Enabled = false };
            var store = new FlexButton { Text = "Store", Left = 822, Top = 41, Width = 66, Height = 26, Enabled = false };
            var tips = new ToolTip { AutoPopDelay = 20000 };
            tips.SetToolTip(toB, "Make the selected rows of B like A (a part A does not have is removed from B)");
            tips.SetToolTip(toA, "Make the selected rows of A like B (a part B does not have is removed from A)");
            tips.SetToolTip(store, "Write the changed templates (marked with * in the list)");
            tips.SetToolTip(view, "Parts: the text of each part. Command line: what each part becomes with the values on screen.");
            f.Disposed += (s, ev) => tips.Dispose();
            LightWhenEnabled(toB, toA, store);
            var message = new Label { Left = 12, Top = 620, Width = 876, Height = 36, Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, ForeColor = Color.Orange };

            var rows = new List<TemplateRow>();
            const string EngineRow = "(Engine)";

            void UpdateButtons()
            {
                var x = a.SelectedItem as TemplateSource; var y = b.SelectedItem as TemplateSource;
                bool any = grid.SelectedRows.Count > 0 && view.SelectedIndex == 0;
                toB.Enabled = any && y != null && !y.Default;
                toA.Enabled = any && x != null && !x.Default;
                store.Enabled = sources.Any(s => s.Changed);
            }
            grid.SelectionChanged += (s, ev) => UpdateButtons();

            // Zeilen: (Name, Zelle A, Zelle B) je nach Ansicht
            List<Tuple<string, string, string>> Cells(TemplateSource x, TemplateSource y)
            {
                var result = new List<Tuple<string, string, string>>();
                rows = MergeTemplateParts(x.Template, y.Template);
                if (view.SelectedIndex == 0)
                {
                    result.Add(Tuple.Create(EngineRow, x.Template.Engine, y.Template.Engine));
                    foreach (var r in rows) result.Add(Tuple.Create(r.Name, PartCell(r.A), PartCell(r.B)));
                    return result;
                }
                var ra = RenderedParts(x, out string errA, out string progA);
                var rb = RenderedParts(y, out string errB, out string progB);
                result.Add(Tuple.Create("(Program)", progA, progB));
                if (errA != null || errB != null) result.Add(Tuple.Create("(Error)", errA ?? "-", errB ?? "-"));
                foreach (var r in rows)
                    result.Add(Tuple.Create(r.Name, r.A != null && ra.TryGetValue(r.A, out var ta) ? ta : "-", r.B != null && rb.TryGetValue(r.B, out var tb) ? tb : "-"));
                return result;
            }

            void Fill()
            {
                if (!(a.SelectedItem is TemplateSource x) || !(b.SelectedItem is TemplateSource y)) return;
                var selected = new HashSet<string>(grid.SelectedRows.Cast<DataGridViewRow>().Select(r => (string)r.Cells[0].Value));
                int firstRow = grid.FirstDisplayedScrollingRowIndex;
                var cells = Cells(x, y);
                int different = cells.Count(c => c.Item2 != c.Item3);
                grid.Rows.Clear();
                foreach (var c in cells.Where(c => !onlyDiff.Checked || c.Item2 != c.Item3))
                {
                    int i = grid.Rows.Add(c.Item1, c.Item2, c.Item3);
                    if (c.Item2 != c.Item3) grid.Rows[i].DefaultCellStyle.ForeColor = grid.Rows[i].DefaultCellStyle.SelectionForeColor = Color.Orange;
                    grid.Rows[i].Cells[1].ToolTipText = c.Item2;
                    grid.Rows[i].Cells[2].ToolTipText = c.Item3;
                }
                grid.ClearSelection();
                foreach (DataGridViewRow row in grid.Rows) row.Selected = selected.Contains((string)row.Cells[0].Value);
                if (firstRow > 0 && firstRow < grid.Rows.Count) grid.FirstDisplayedScrollingRowIndex = firstRow;
                summary.Text = different == 0 ? "No differences" : different + (different == 1 ? " difference" : " differences");
                UpdateButtons();
            }

            // "Same codec": jede Liste zeigt nur Staende des Codecs der anderen
            bool filtering = false;
            void Refilter(FlexComboBox target, FlexComboBox other)
            {
                if (!(other.SelectedItem is TemplateSource x)) return;
                var keep = target.SelectedItem as TemplateSource;
                var items = sources.Where(s => !sameCodec.Checked || EncoderHardware.CodecOf(s.Key) == EncoderHardware.CodecOf(x.Key)).ToList();
                filtering = true;
                target.Items.Clear();
                target.Items.AddRange(items.ToArray());
                target.SelectedItem = keep != null && items.Contains(keep) ? keep : items.FirstOrDefault(s => s != x) ?? x;
                filtering = false;
            }
            void RefreshLists()
            {
                // Eintraege mit "*" neu beschriften
                int ia = a.SelectedIndex, ib = b.SelectedIndex;
                filtering = true;
                var xa = a.SelectedItem; var xb = b.SelectedItem;
                a.Items.Clear(); a.Items.AddRange(sources.ToArray()); a.SelectedItem = xa;
                b.Items.Clear(); b.Items.AddRange(sources.ToArray()); b.SelectedItem = xb;
                filtering = false;
                Refilter(a, b); Refilter(b, a);
            }

            void Copy(bool aToB)
            {
                if (!(a.SelectedItem is TemplateSource x) || !(b.SelectedItem is TemplateSource y)) return;
                CompareSourceCopy(aToB ? x : y, aToB ? y : x, grid.SelectedRows.Cast<DataGridViewRow>().Select(r => (string)r.Cells[0].Value).ToList(), rows, aToB);
                RefreshLists();
                Fill();
            }
            toB.Click += (s, ev) => Copy(true);
            toA.Click += (s, ev) => Copy(false);

            bool StoreAll()
            {
                bool ok = true;
                foreach (var s in sources.Where(x => x.Changed).ToList())
                {
                    try
                    {
                        s.Template.Save(s.Key);
                        s.Original = Json(s.Template);
                        if (_templateEdits.TryGetValue(s.Key, out var edit))
                        {
                            edit.Template = FromJson(s.Original);
                            edit.Saved = s.Original;
                            edit.Undo.Clear(); edit.Redo.Clear();
                        }
                        Log.Information("Vorlage {Key} aus dem Vergleich gespeichert", s.Key);
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        Log.Error(ex, "Vorlage {Key} konnte nicht gespeichert werden", s.Key);
                    }
                }
                if (_cmbTemplate != null && _cmbTemplate.Text != "") ShowTemplate();
                return ok;
            }
            store.Click += (s, ev) =>
            {
                message.Text = StoreAll() ? "Stored." : "A template could not be stored (see log).";
                RefreshLists();
                Fill();
            };
            f.FormClosing += (s, ev) =>
            {
                if (!sources.Any(x => x.Changed)) return;
                var answer = MessageBox.Show(f, "Store the changed templates?", "Command", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel || answer == DialogResult.Yes && !StoreAll()) ev.Cancel = true;
            };

            string bcExe = BeyondCompare();
            var bc = new FlexButton { Text = "Beyond Compare", Left = 390, Top = 41, Width = 110, Height = 26, Visible = bcExe != null };
            bc.Click += (s, ev) =>
            {
                if (!(a.SelectedItem is TemplateSource x) || !(b.SelectedItem is TemplateSource y)) return;
                try
                {
                    string dir = Path.Combine(Path.GetTempPath(), "OpenTransmitter", "compare");
                    Directory.CreateDirectory(dir);
                    var cells = Cells(x, y);
                    string Write(string letter, TemplateSource src, Func<Tuple<string, string, string>, string> pick)
                    {
                        string name = string.Join(" ", src.Text.Split(Path.GetInvalidFileNameChars().Concat(new[] { ' ' }).ToArray(), StringSplitOptions.RemoveEmptyEntries));
                        string file = Path.Combine(dir, letter + " " + name + (view.SelectedIndex == 0 ? " parts" : " command") + ".txt");
                        File.WriteAllLines(file, cells.Select(c => (c.Item1 + "\t" + pick(c)).TrimEnd()));
                        return file;
                    }
                    string fa = Write("A", x, c => c.Item2 == "-" ? "" : c.Item2), fb = Write("B", y, c => c.Item3 == "-" ? "" : c.Item3);
                    System.Diagnostics.Process.Start(bcExe, "\"" + fa + "\" \"" + fb + "\"")?.Dispose();
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Beyond Compare konnte nicht gestartet werden");
                    MessageBox.Show(f, "Beyond Compare could not be started: " + ex.Message, "Command", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            a.Items.AddRange(sources.ToArray());
            b.Items.AddRange(sources.ToArray());
            a.SelectedItem = first;
            b.SelectedItem = second;
            a.SelectedIndexChanged += (s, ev) => { if (filtering) return; Refilter(b, a); Fill(); };
            b.SelectedIndexChanged += (s, ev) => { if (filtering) return; Refilter(a, b); Fill(); };
            sameCodec.CheckedChanged += (s, ev) => { Refilter(b, a); Refilter(a, b); Fill(); };
            onlyDiff.CheckedChanged += (s, ev) => Fill();
            view.SelectedIndexChanged += (s, ev) => Fill();

            f.Controls.AddRange(new Control[] { new Label { Text = "A", Left = 12, Top = 15, AutoSize = true }, a, sameCodec, onlyDiff, view, bc, toB, toA,
                summary, store, new Label { Text = "B", Left = 430, Top = 15, AutoSize = true }, b, grid, message });
            DarkTheme.ApplyDialog(f);
            Fill();
            f.Shown += (s, ev) => grid.ClearSelection();
            return f;
        }

        /// <summary>Die Zeilen "names" von "from" nach "to" uebernehmen: Teil gleichen Namens angleichen, fehlenden einfuegen,
        /// bei Quelle ohne Teil den Teil im Ziel entfernen. aToB sagt, welche Seite der Zeilen die Quelle ist.</summary>
        private static void CompareSourceCopy(TemplateSource from, TemplateSource to, List<string> names, List<TemplateRow> rows, bool aToB)
        {
            foreach (var name in names)
            {
                if (name == "(Engine)") { to.Template.Engine = from.Template.Engine; continue; }
                int index = rows.FindIndex(r => r.Name == name);
                if (index < 0) continue;
                var source = aToB ? rows[index].A : rows[index].B;
                var target = aToB ? rows[index].B : rows[index].A;
                if (source == null)
                {
                    if (target != null) to.Template.Parts.Remove(target);
                }
                else if (target != null)
                {
                    target.Text = source.Text; target.Enabled = source.Enabled; target.Attach = source.Attach; target.Quote = source.Quote;
                }
                else
                {
                    // hinter den naechsten vorherigen Teil, den das Ziel hat
                    int at = 0;
                    for (int i = index - 1; i >= 0; i--)
                    {
                        var before = aToB ? rows[i].B : rows[i].A;
                        if (before != null && to.Template.Parts.Contains(before)) { at = to.Template.Parts.IndexOf(before) + 1; break; }
                    }
                    var copy = new CommandPart { Name = source.Name, Text = source.Text, Enabled = source.Enabled, Attach = source.Attach, Quote = source.Quote };
                    to.Template.Parts.Insert(at, copy);
                    if (aToB) rows[index].B = copy; else rows[index].A = copy;
                }
            }
        }
    }
}
