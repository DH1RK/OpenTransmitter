using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Serilog;

namespace DH1RK
{
    /// <summary>Tab "Command": die Kommandozeile je Encoder als Liste (Up/Down), mit Dialog je Teil, Undo/Redo und Vorschau,
    /// in der der gewaehlte Teil gelb hinterlegt ist. Der Encoder nutzt den gespeicherten Stand ("Save").</summary>
    public partial class PlutoForm
    {
        private ComboBox _cmbTemplate, _cmbEngine;
        private TextBox _txtEnginePath;
        private RichTextBox _txtPreview;
        private PartList _lstParts;
        private bool _fillingParts;
        private Button _btnUp, _btnDown, _btnUndo, _btnRedo, _btnSaveTemplate, _btnCancelTemplate, _btnEngineRename, _btnEngineDelete;

        // Bearbeitungsstand je Encoder; bleibt beim Wechsel von Encoder oder Tab erhalten, bis "Save".
        private sealed class TemplateEdit
        {
            public CommandTemplate Template;
            public string Saved;   // Stand in der Datei als JSON
            public readonly Stack<string> Undo = new Stack<string>(), Redo = new Stack<string>();
            public bool Dirty { get { return Json(Template) != Saved; } }
        }
        private readonly Dictionary<string, TemplateEdit> _templateEdits = new Dictionary<string, TemplateEdit>();
        private static string Json(CommandTemplate t) => Newtonsoft.Json.JsonConvert.SerializeObject(t);
        private static CommandTemplate FromJson(string s) => Newtonsoft.Json.JsonConvert.DeserializeObject<CommandTemplate>(s);
        private TemplateEdit CurrentEdit => _templateEdits.TryGetValue(_cmbTemplate.Text, out var e) ? e : null;
        private CommandTemplate _editTemplate => CurrentEdit?.Template;

        private void BuildCommandTab()
        {
            var page = new TabPage("Command") { BackColor = ThemeBg, AutoScroll = true };
            tabControlMain.TabPages.Add(page);
            _tabStrip.Rebuild();

            const int left = 10, width = 660;
            Label Caption(string text, int x, int y) { var l = new Label { Text = text, Left = x, Top = y + 4, AutoSize = true, ForeColor = Color.White }; page.Controls.Add(l); return l; }
            Button Action(string text, int x, int y, int w, EventHandler onClick)
            {
                var b = AddSettingsActionButton(text, x, y, w, onClick, page);
                ShrinkButton(b);
                return b;
            }

            var tips = new ToolTip { AutoPopDelay = 15000 };
            void Hint(Control c, string hint) => tips.SetToolTip(c, hint);
            Caption("Encoder", left, 12);
            _cmbTemplate = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 70, Top = 12, Width = 112 };
            _cmbTemplate.Items.AddRange(EncoderHardware.Keys);
            page.Controls.Add(_cmbTemplate);

            Caption("Engine", 210, 12);
            _cmbEngine = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 260, Top = 12, Width = 130 };
            page.Controls.Add(_cmbEngine);
            _txtEnginePath = new TextBox { Left = 400, Top = 13, Width = width - 456, ReadOnly = true, BackColor = DarkTheme.Input, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
            page.Controls.Add(_txtEnginePath);
            Hint(Action("...", left + width - ButtonMinWidth, 10, ButtonMinWidth, (s, e) => BrowseEngine()), "Choose another program file for the selected engine");
            // rechtsbuendig, von rechts nach links gereiht
            _btnEngineDelete = Action("Delete", left + width - ButtonMinWidth, 36, ButtonMinWidth, (s, e) => AskDeleteEngine());
            _btnEngineRename = Action("Rename", _btnEngineDelete.Left - 4 - ButtonMinWidth, 36, ButtonMinWidth, (s, e) => AskRenameEngine());
            Hint(Action("New", _btnEngineRename.Left - 4 - ButtonMinWidth, 36, ButtonMinWidth, (s, e) => NewEngine()), "Add an engine: choose a program file and give it a name");
            Hint(_btnEngineRename, "Rename the selected engine; templates using it follow");
            Hint(_btnEngineDelete, "Remove the selected engine from the list; the program file stays on disk");
            Hint(_cmbEngine, "Program used by this encoder. \"ffmpeg\" cannot be renamed or deleted");

            Caption("Name", left + 20, 40);
            var commandCaption = Caption("Command   (+ = no space; Space = on/off)", left, 40);
            _lstParts = new PartList
            {
                Left = left, Top = 62, Width = width, Height = 628, IntegralHeight = false,
                BackColor = DarkTheme.Input, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI Semibold", 9f),
            };
            _lstParts.ItemHeight = _lstParts.Font.Height + 2;
            commandCaption.Left = left + _lstParts.CommandLeft;
            Hint(_lstParts, "Shift/Ctrl+click selects a range");
            page.Controls.Add(_lstParts);

            // links nach rechts gereiht; "gap" trennt die Gruppen
            int next = left;
            Button Row(string text, EventHandler onClick, int gap = 0)
            {
                var b = Action(text, next + gap, 698, ButtonMinWidth, onClick);
                b.Left = next + gap;
                next = b.Right + 4;
                return b;
            }
            Hint(Row("New", (s, e) => EditPart(-1)), "New command line, inserted below the selection");
            Hint(Row("Edit", (s, e) => EditPart(_lstParts.SelectedIndex)), "Edit the selected line (or double-click it)");
            Hint(Row("Delete", (s, e) => DeleteSelection()), "Delete the selected lines (\"Undo\" brings them back)");
            _btnUp = Row("Up", (s, e) => MoveSelection(-1), 6);
            _btnDown = Row("Down", (s, e) => MoveSelection(1));
            _btnUndo = Row("Undo", (s, e) => StepHistory(true), 6);
            _btnRedo = Row("Redo", (s, e) => StepHistory(false));
            _btnSaveTemplate = Row("Save", (s, e) => SaveTemplate(_cmbTemplate.Text), 6);
            var btnDefault = Action("Default", left + width - ButtonMinWidth, 698, ButtonMinWidth, (s, e) => ResetTemplate());
            Hint(btnDefault, "Load the default template; it is used after \"Save\"");
            _btnCancelTemplate = Action("Cancel", btnDefault.Left - 4 - ButtonMinWidth, 698, ButtonMinWidth, (s, e) => CancelTemplate());
            var btnCompareTemplates = Action("Compare", _btnCancelTemplate.Left - 14 - ButtonMinWidth, 698, ButtonMinWidth, (s, e) => ShowTemplateCompare());
            btnCompareTemplates.Left = _btnCancelTemplate.Left - 14 - btnCompareTemplates.Width;
            Hint(btnCompareTemplates, "Compare two command templates (parts or the finished command line)");
            Hint(_btnCancelTemplate, "Discard the changes and go back to the saved template (\"Undo\" brings them back)");
            Hint(_btnUp, "Move the selected lines up");
            Hint(_btnDown, "Move the selected lines down");
            Hint(_btnUndo, "Take back the last change");
            Hint(_btnRedo, "Restore the change taken back");
            Hint(_btnSaveTemplate, "Save this template; the encoder uses it from the next start");

            Caption("Command line (selected part highlighted; uncheck a part to leave it out)", left, 736);
            _txtPreview = new RichTextBox { Left = left, Top = 762, Width = width, Height = 160, ReadOnly = true, ScrollBars = RichTextBoxScrollBars.Vertical, DetectUrls = false,
                BackColor = DarkTheme.Input, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI Semibold", 9f) };
            page.Controls.Add(_txtPreview);

            var below = page.Controls.Cast<Control>().Where(c => c.Top > _lstParts.Top + _lstParts.Height).ToList();
            page.ClientSizeChanged += (s, e) =>
            {
                int delta = Math.Max(400, page.ClientSize.Height - 62 - 242) - _lstParts.Height;
                if (delta == 0) return;
                _lstParts.Height += delta;
                below.ForEach(c => c.Top += delta);
            };

            _cmbTemplate.SelectedIndexChanged += (s, e) => ShowTemplate();
            _cmbEngine.SelectionChangeCommitted += (s, e) => Change(t => t.Engine = _cmbEngine.Text);
            _lstParts.Toggle += ToggleParts;
            _lstParts.SelectedIndexChanged += (s, e) => { if (!_fillingParts) ShowPreview(); };
            // Erst nach dem Senden-Stopp (FormClosing) fragen.
            FormClosed += (s, e) =>
            {
                foreach (var pair in _templateEdits.Where(x => x.Value.Dirty).ToList())
                    if (MessageBox.Show("Save the changed " + pair.Key + " command template?", "OpenTransmitter", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        SaveTemplate(pair.Key);
            };
            _lstParts.DoubleClick += (s, e) => EditPart(_lstParts.SelectedIndex);
            // Vorschau und Liste beim Oeffnen des Tabs aus dem aktuellen Stand.
            tabControlMain.SelectedIndexChanged += (s, e) =>
            {
                if (tabControlMain.SelectedTab != page) return;
                string encoder = CurrentTemplateKey() ?? "HEVC";
                if (_cmbTemplate.Text != encoder) _cmbTemplate.SelectedItem = encoder;
                else ShowTemplate();
            };
        }

        private void ShowTemplate()
        {
            if (CurrentEdit == null)
            {
                var loaded = CommandTemplate.Load(_cmbTemplate.Text);
                if (loaded != null) _templateEdits[_cmbTemplate.Text] = new TemplateEdit { Template = loaded, Saved = Json(loaded) };
            }
            var selected = Selection();
            int top = _lstParts.TopIndex;
            _fillingParts = true;
            _lstParts.BeginUpdate();
            _lstParts.Items.Clear();
            _cmbEngine.Items.Clear();
            if (_editTemplate != null)
            {
                foreach (var part in _editTemplate.Parts) _lstParts.Items.Add(part);
                _cmbEngine.Items.AddRange(_localSettings.Engines.Keys.Cast<object>().ToArray());
                _cmbEngine.SelectedItem = _editTemplate.Engine;
                foreach (int i in selected.Where(i => i < _lstParts.Items.Count)) _lstParts.SetSelected(i, true);
                _lstParts.TopIndex = top;
            }
            _lstParts.EndUpdate();
            _fillingParts = false;
            _txtEnginePath.Text = EnginePath(_editTemplate) ?? "";
            CheckTools();
            ShowPreview();
        }

        private void ShowPreview()
        {
            UpdateTemplateButtons();
            if (_editTemplate == null) { _txtPreview.Text = "Template file is missing or broken, see log."; return; }
            string encoder = _cmbTemplate.Text;
            string destination = EncoderHardware.CodecOf(encoder) == "AV1" ? Av1TspLocalDest : Btn_Status_LOCAL ? Local_IP : Pluto_IP;
            var spans = new Dictionary<CommandPart, Tuple<int, int>>();
            string args = _editTemplate.Render(CommandValues(encoder, destination), out string error, spans);
            string program = System.IO.Path.GetFileName(EnginePath(_editTemplate) ?? _editTemplate.Engine);
            var notes = new List<string>();
            var marked = Selection().Select(i => _editTemplate.Parts[i]).ToList();
            var part = marked.Count == 1 ? marked[0] : null;
            if (error == null && part != null && !spans.ContainsKey(part))
                notes.Add("[" + part.Name + "] is not in the command line (" + (part.Enabled ? "its value is empty" : "unchecked") + ").");
            if (!UsesTarget(_editTemplate)) notes.Add("No {OUT_Host}/{OUT_Port}: the target from tab \"Control\", LOC and EIT is not used.");
            else notes.Add(encoder == "AV1" ? "{OUT_Host}:{OUT_Port} is the local hop to tsp, which adds the AV1 descriptor and forwards to the target."
                : "{OUT_Host}:{OUT_Port} is the target (tab \"Control\", LOC). At start it points to the EIT relay, which forwards to it.");
            if (CurrentEdit.Dirty) notes.Add("Not saved yet - the encoder still uses the saved template.");
            if (encoder != CurrentEncoderName()) notes.Add("Values are those of the encoder selected on tab \"Profile\".");

            _txtPreview.Clear();
            _txtPreview.Text = (error ?? program + args) + (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : "");
            if (error != null) return;
            int first = -1;
            foreach (var p in marked)
            {
                if (!spans.TryGetValue(p, out var span)) continue;
                _txtPreview.Select(program.Length + span.Item1, span.Item2);
                _txtPreview.SelectionBackColor = Color.FromArgb(255, 236, 130);
                _txtPreview.SelectionColor = Color.Black;
                if (first < 0) first = program.Length + span.Item1;
            }
            if (first >= 0)
            {
                _txtPreview.Select(first, 0);
                _txtPreview.ScrollToCaret();
            }
        }

        private void UpdateTemplateButtons()
        {
            LightWhenEnabled(_btnEngineRename, _btnEngineDelete, _btnUp, _btnDown, _btnUndo, _btnRedo, _btnSaveTemplate, _btnCancelTemplate);
            var edit = CurrentEdit;
            _btnEngineRename.Enabled = _btnEngineDelete.Enabled = edit != null && _localSettings.Engines.ContainsKey(edit.Template.Engine) && !IsBuiltInEngine(edit.Template.Engine);
            var marked = Selection();
            _btnUp.Enabled = marked.Any(i => i > 0 && !marked.Contains(i - 1));
            _btnDown.Enabled = marked.Any(i => i < _lstParts.Items.Count - 1 && !marked.Contains(i + 1));
            _btnUndo.Enabled = edit != null && edit.Undo.Count > 0;
            _btnRedo.Enabled = edit != null && edit.Redo.Count > 0;
            bool dirty = edit != null && edit.Dirty;
            _btnSaveTemplate.Enabled = _btnCancelTemplate.Enabled = dirty;
            _btnSaveTemplate.Text = dirty ? "Save *" : "Save";
        }

        /// <summary>Vor jeder Aenderung: Stand fuer "Undo" merken.</summary>
        private void Remember()
        {
            CurrentEdit.Undo.Push(Json(_editTemplate));
            CurrentEdit.Redo.Clear();
        }

        private void Change(Action<CommandTemplate> change, params int[] select)
        {
            if (_editTemplate == null) return;
            Remember();
            change(_editTemplate);
            ShowTemplate();
            if (select.Length > 0) Mark(select);
        }

        private List<int> Selection() => _lstParts.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();

        /// <summary>Genau diese Zeilen markieren und in den sichtbaren Bereich holen.</summary>
        private void Mark(IList<int> rows)
        {
            _fillingParts = true;
            _lstParts.ClearSelected();
            foreach (int i in rows) _lstParts.SetSelected(i, true);
            int visible = Math.Max(1, _lstParts.ClientSize.Height / _lstParts.ItemHeight), top = _lstParts.TopIndex;
            if (rows.Max() >= top + visible) top = rows.Max() - visible + 1;
            _lstParts.TopIndex = Math.Min(top, rows.Min());
            _fillingParts = false;
            ShowPreview();
        }

        /// <summary>Haken: fuer die angeklickte Zeile; gehoert sie zur Markierung (oder Leertaste), fuer alle markierten.</summary>
        private void ToggleParts(int index)
        {
            if (_editTemplate == null) return;
            var rows = Selection();
            if (index >= 0 && !rows.Contains(index)) rows = new List<int> { index };
            if (rows.Count == 0) return;
            bool enable = !_editTemplate.Parts[index >= 0 ? index : rows[0]].Enabled;
            Remember();
            foreach (int i in rows) _editTemplate.Parts[i].Enabled = enable;
            _lstParts.Invalidate();
            ShowPreview();
        }

        private void StepHistory(bool undo)
        {
            var edit = CurrentEdit;
            if (edit == null) return;
            var from = undo ? edit.Undo : edit.Redo;
            if (from.Count == 0) return;
            (undo ? edit.Redo : edit.Undo).Push(Json(edit.Template));
            edit.Template = FromJson(from.Pop());
            ShowTemplate();
        }

        private void SaveTemplate(string encoder)
        {
            if (!_templateEdits.TryGetValue(encoder, out var edit)) return;
            try
            {
                edit.Template.Save(encoder);
                edit.Saved = Json(edit.Template);
                if (!IsDisposed) ShowPreview();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Vorlage {Encoder} konnte nicht gespeichert werden", encoder);
                MessageBox.Show("The template could not be saved:\n" + ex.Message, "Command", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>Alle markierten Zeilen um eine Position; ein Block am Rand bleibt stehen.</summary>
        private void MoveSelection(int step)
        {
            if (_editTemplate == null) return;
            var rows = Selection();
            if (step > 0) rows.Reverse();
            var now = new HashSet<int>(rows);
            var moves = new List<int>();
            foreach (int i in rows)
            {
                int to = i + step;
                if (to < 0 || to >= _editTemplate.Parts.Count || now.Contains(to)) continue;
                now.Remove(i);
                now.Add(to);
                moves.Add(i);
            }
            if (moves.Count == 0) return;
            Change(t =>
            {
                foreach (int i in moves)
                {
                    var part = t.Parts[i];
                    t.Parts[i] = t.Parts[i + step];
                    t.Parts[i + step] = part;
                }
            }, now.ToArray());
        }

        private void DeleteSelection()
        {
            var rows = Selection();
            rows.Reverse();
            if (rows.Count > 0) Change(t => rows.ForEach(t.Parts.RemoveAt));   // mit "Undo" zuruecknehmbar
        }

        /// <summary>"Cancel": zurueck zum gespeicherten Stand.</summary>
        private void CancelTemplate()
        {
            if (CurrentEdit == null || !CurrentEdit.Dirty) return;
            Remember();
            CurrentEdit.Template = FromJson(CurrentEdit.Saved);
            ShowTemplate();
        }

        private void ResetTemplate()
        {
            if (_editTemplate == null) return;
            try
            {
                var def = FromJson(System.IO.File.ReadAllText(CommandTemplate.DefaultPath(_cmbTemplate.Text)));
                Remember();
                CurrentEdit.Template = def;
                ShowTemplate();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Standardvorlage {Encoder} fehlt oder ist fehlerhaft", _cmbTemplate.Text);
                MessageBox.Show(this, "The default template could not be read:\n" + ex.Message, "Command", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>Dialog fuer einen Teil: Name, Text und die Platzhalter (Doppelklick fuegt ein). index -1 = neu.</summary>
        private void EditPart(int index)
        {
            if (_editTemplate == null) return;
            var shown = index >= 0 ? _editTemplate.Parts[index] : new CommandPart { Name = "New", Text = "" };
            var part = new CommandPart { Enabled = shown.Enabled };
            using (var f = new Form { Text = "Command part", ClientSize = new Size(520, 430), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false })
            {
                var name = new TextBox { Left = 100, Top = 12, Width = 405, Text = shown.Name };
                var text = new TextBox { Left = 100, Top = 44, Width = 405, Text = shown.Text };
                var attach = new FlexCheckBox { Text = "Attach to the previous part (no space)", Left = 100, Top = 76, Width = 405, Height = 24, AutoSize = false, Checked = shown.Attach };
                var quote = new FlexCheckBox { Text = "Put in quotes", Left = 100, Top = 102, Width = 405, Height = 24, AutoSize = false, Checked = shown.Quote };
                var list = new ListBox { Left = 100, Top = 132, Width = 405, Height = 228, IntegralHeight = false };
                var values = CommandValues(_cmbTemplate.Text, EncoderHardware.CodecOf(_cmbTemplate.Text) == "AV1" ? Av1TspLocalDest : Pluto_IP);
                foreach (var kv in values.OrderBy(v => v.Key)) list.Items.Add("{" + kv.Key + "}   = " + kv.Value);
                list.DoubleClick += (s, e) =>
                {
                    if (list.SelectedItem == null) return;
                    text.SelectedText = ((string)list.SelectedItem).Split(' ')[0];
                    text.Focus();
                };
                var ok = new FlexButton { Text = "OK", Left = 335, Top = 380, Width = 80, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new FlexButton { Text = "Cancel", Left = 425, Top = 380, Width = 80, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[]
                {
                    new Label { Text = "Name", Left = 12, Top = 15, AutoSize = true }, name,
                    new Label { Text = "Text", Left = 12, Top = 47, AutoSize = true }, text,
                    new Label { Text = "Values", Left = 12, Top = 135, AutoSize = true }, attach, quote, list, ok, cancel,
                });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                DarkTheme.ApplyDialog(f);
                if (f.ShowDialog(this) != DialogResult.OK || name.Text.Trim().Length == 0 || text.Text.Trim().Length == 0) return;

                part.Name = name.Text.Trim();
                part.Text = text.Text.Trim();
                part.Attach = attach.Checked;
                part.Quote = quote.Checked;
            }
            if (index >= 0 && part.Name == shown.Name && part.Text == shown.Text && part.Attach == shown.Attach && part.Quote == shown.Quote) return;
            bool add = index < 0;
            if (add) index = Selection().Count > 0 ? Selection().Last() + 1 : _editTemplate.Parts.Count;   // hinter die Auswahl
            Change(t => { if (add) t.Parts.Insert(index, part); else t.Parts[index] = part; }, index);
        }

        /// <summary>Programmdatei der Engine aus den Einstellungen; null = unbekannter Name.</summary>
        private string EnginePath(CommandTemplate t)
        {
            return t != null && _localSettings.Engines.TryGetValue(t.Engine, out var path) ? path : null;
        }

        private void BrowseEngine()
        {
            if (_editTemplate == null || string.IsNullOrEmpty(_cmbEngine.Text)) return;
            using (var dlg = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", FileName = _txtEnginePath.Text })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _localSettings.Engines[_cmbEngine.Text] = dlg.FileName;
                _localSettingsManager.SaveSettings(_localSettings);
                ShowTemplate();
            }
        }

        // Engines anlegen, umbenennen, loeschen. "ffmpeg" bleibt: die Standardvorlagen nennen es,
        // und PlutoLocalSettings legt sie beim Laden wieder an.
        private static bool IsBuiltInEngine(string name) => new PlutoLocalSettings().Engines.ContainsKey(name);

        private string CheckEngineName(string name)
        {
            if (name.Length == 0) return "Enter a name.";
            return _localSettings.Engines.Keys.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) ? "There is already an engine \"" + name + "\"." : null;
        }

        /// <summary>Neue Engine anlegen und in der gezeigten Vorlage auswaehlen; null = in Ordnung, sonst die Meldung.</summary>
        private string AddEngine(string name, string path)
        {
            string error = CheckEngineName(name);
            if (error != null) return error;
            _localSettings.Engines[name] = path;
            _localSettingsManager.SaveSettings(_localSettings);
            Change(t => t.Engine = name);
            return null;
        }

        private static CommandTemplate SavedTemplate(TemplateEdit edit, string encoder) => edit != null ? FromJson(edit.Saved) : CommandTemplate.Load(encoder);

        /// <summary>Umbenennen; Vorlagen, die die Engine nennen, werden mitgeaendert (ungespeicherte Aenderungen bleiben ungespeichert).</summary>
        private string RenameEngine(string from, string to)
        {
            if (IsBuiltInEngine(from) || !_localSettings.Engines.TryGetValue(from, out var path)) return "\"" + from + "\" cannot be renamed.";
            string error = CheckEngineName(to);
            if (error != null) return error;
            _localSettings.Engines.Remove(from);
            _localSettings.Engines[to] = path;
            _localSettingsManager.SaveSettings(_localSettings);
            ReplaceEngine(from, to);
            ShowTemplate();
            return null;
        }

        /// <summary>In allen Vorlagen (gespeichert, in Arbeit, Undo/Redo) die Engine "from" durch "to" ersetzen.</summary>
        private void ReplaceEngine(string from, string to)
        {
            foreach (var encoder in EncoderHardware.Keys)
            {
                _templateEdits.TryGetValue(encoder, out var edit);
                var saved = SavedTemplate(edit, encoder);
                if (saved != null && saved.Engine == from)
                {
                    saved.Engine = to;
                    saved.Save(encoder);
                    if (edit != null) edit.Saved = Json(saved);
                }
                if (edit == null) continue;
                if (edit.Template.Engine == from) edit.Template.Engine = to;
                foreach (var stack in new[] { edit.Undo, edit.Redo })
                {
                    var states = stack.Reverse().Select(FromJson).ToList();
                    stack.Clear();
                    foreach (var t in states)
                    {
                        if (t.Engine == from) t.Engine = to;
                        stack.Push(Json(t));
                    }
                }
            }
        }

        /// <summary>Encoder, deren Vorlage (gespeichert oder in Arbeit) die Engine nennt.</summary>
        private List<string> EngineUsers(string name) => EncoderHardware.Keys.Where(encoder =>
        {
            _templateEdits.TryGetValue(encoder, out var edit);
            return SavedTemplate(edit, encoder)?.Engine == name || edit?.Template.Engine == name;
        }).ToList();

        /// <summary>Loeschen; Vorlagen, die die Engine nennen, gehen auf "ffmpeg" zurueck.</summary>
        private string DeleteEngine(string name)
        {
            if (IsBuiltInEngine(name) || !_localSettings.Engines.ContainsKey(name)) return "\"" + name + "\" cannot be deleted.";
            ReplaceEngine(name, "ffmpeg");
            _localSettings.Engines.Remove(name);
            _localSettingsManager.SaveSettings(_localSettings);
            ShowTemplate();
            return null;
        }

        private void NewEngine()
        {
            if (_editTemplate == null) return;
            using (var dlg = new OpenFileDialog { Title = "Program of the new engine", Filter = "Programs (*.exe)|*.exe" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string name = AskName("New engine", System.IO.Path.GetFileNameWithoutExtension(dlg.FileName));
                if (name != null) ShowEngineError(AddEngine(name, dlg.FileName));
            }
        }

        private void AskRenameEngine()
        {
            if (_editTemplate == null) return;
            string old = _editTemplate.Engine, name = AskName("Rename engine", old);
            if (name != null && name != old) ShowEngineError(RenameEngine(old, name));
        }

        private void AskDeleteEngine()
        {
            if (_editTemplate == null) return;
            string name = _editTemplate.Engine;
            var users = EngineUsers(name);
            string note = users.Count == 0 ? "" : "\n" + string.Join(", ", users) + " will use \"ffmpeg\" again.";
            if (MessageBox.Show(this, "Delete the engine \"" + name + "\"?" + note + "\nThe program file stays on disk.", "Engine", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                ShowEngineError(DeleteEngine(name));
        }

        private void ShowEngineError(string error)
        {
            if (error != null) MessageBox.Show(this, error, "Engine", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>Kleiner Dialog fuer einen Namen; null = abgebrochen.</summary>
        private string AskName(string title, string preset)
        {
            using (var f = new Form { Text = title, ClientSize = new Size(360, 96), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false })
            {
                var name = new TextBox { Left = 70, Top = 14, Width = 276, Text = preset };
                var ok = new FlexButton { Text = "OK", Left = 176, Top = 52, Width = 80, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new FlexButton { Text = "Cancel", Left = 266, Top = 52, Width = 80, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { new Label { Text = "Name", Left = 12, Top = 17, AutoSize = true }, name, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                DarkTheme.ApplyDialog(f);
                return f.ShowDialog(this) == DialogResult.OK ? name.Text.Trim() : null;
            }
        }

        /// <summary>Nimmt ein aktiver Teil das Ziel aus der App ({OUT_Host}/{OUT_Port})?</summary>
        private static bool UsesTarget(CommandTemplate t) => t.Parts.Any(p => p.Enabled && p.Text.Contains("{OUT_Host"));

        /// <summary>Alle Platzhalter mit den Werten, die gerade in der Maske stehen; destination = "host:port".</summary>
        private Dictionary<string, string> CommandValues(string key, string destination)
        {
            string encoder = EncoderHardware.CodecOf(key), hardware = EncoderHardware.HardwareOf(key);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            Set_SR_FactorFromFEC(CmbDatvMode.Text);
            Set_SR(CmbDatvSr.Text);
            double muxRate = ChannelMuxRate();

            // Audio-Bitrate, die der gewaehlte Codec wirklich sendet (z.B. AC-3 mindestens 32k)
            int audioKbit = Convert.ToInt32(AudioBitRate, inv), audioRate = Convert.ToInt32(AudioSampleRate, inv);
            int channels = ChkStereo.Checked ? 2 : 1;
            FfmpegArgs.AudioLimits(CmbAudioCodec.Text, channels, ref audioKbit, ref audioRate);

            // Videorate: Anteil "VideoUsage" an Muxrate - Audio, auf 1000 gerundet
            int video = (int)((muxRate - audioKbit * 1000.0) * EffectiveVideoUsage(encoder, hardware) / 100);
            int rest = video % 1000;
            video = rest >= 500 ? video + (1000 - rest) : video - rest;

            GetNvencFormat(out string pixFmt, out string profile);
            var a = new FfmpegArgs
            {
                VideoDevice = SelectedVideoName(), AudioDevice = SelectedAudioValue(), Preset = _profilePreset ?? ProfileValues.DefaultPresetFor(encoder),
                AudioDelay = AudioDelaySec.ToString("0.000", inv), PatPeriod = PAT_period.ToString("0.###", inv), Size = CmbVideoSize.SelectedItem,
                VideoRate = video, MuxRate = muxRate, Fps = FPS, Gop = GOP, Threads = FFMPEG_ThreadCount, PcrPeriod = PCR_period,
                AudioBitRate = AudioBitRate, AudioSampleRate = AudioSampleRate, AudioChannels = channels, AudioCodec = CmbAudioCodec.Text,
                Lookahead = RcLookahead, MaxDelay = encoder == "AV1" ? NudAv1Delay.Value : MaxDelaySec, BufSize = BufSizeSec, VvcGopSize = VvcGopSize,
            };
            int colon = destination.LastIndexOf(':');
            string host = colon < 0 ? destination : destination.Substring(0, colon), port = colon < 0 ? "" : destination.Substring(colon + 1);
            var values = a.Values(pixFmt, profile, host, port, encoder == "AV1" ? Math.Round(muxRate * Av1UdpPacingFactor) : muxRate);
            // Werte der Vorlagen fuer andere Hardware
            values["CAL_Preset"] = EncoderHardware.Preset(encoder, hardware, a.Preset);
            values["CAL_PixelFormat"] = EncoderHardware.PixelFormat(hardware, encoder == "AV1" ? 1 : _cmbPixFmt?.SelectedIndex ?? 0);
            values["CAL_BufSizeBits"] = Math.Round((decimal)video * BufSizeSec).ToString(inv);
            // Weitere Werte, die eigene Teile verwenden koennen
            values["PRF_Mode"] = CmbDatvMode.Text;
            values["PRF_SymbolRate"] = CmbDatvSr.Text;
            values["PRF_Rolloff"] = CmbDatvRolloff.Text;
            values["PRF_Pilots"] = ChkPilots.Checked ? "1" : "0";
            values["PRF_ShortFrame"] = ChkShortFrame.Checked ? "1" : "0";
            values["PRF_DRV"] = NudDrv.Value.ToString(inv);
            values["PRF_VideoUsage"] = NudVideoUsage.Value.ToString(inv);
            values["PRF_Quantification"] = NudQf.Value.ToString(inv);
            values["PRF_AudioCodec"] = CmbAudioCodec.Text;
            values["PRF_VvcGopSize"] = VvcGopSize.ToString(inv);
            values["STA_Callsign"] = txtOpCall?.Text.Trim() ?? "";
            values["STA_Provider"] = string.IsNullOrWhiteSpace(txtProvName?.Text) ? values["STA_Callsign"] : txtProvName.Text.Trim();   // ohne Provider das Rufzeichen
            values["STA_Locator"] = txtOpLocator?.Text.Trim() ?? "";
            var device = CurrentDevice();
            values["DEV_Name"] = device?.Name ?? "";
            values["DEV_MqttHost"] = device?.MqttHost ?? "";
            values["DEV_MqttPort"] = (device?.MqttPort ?? TezukaMqtt.DefaultPort).ToString(inv);
            values["OUT_EitPort"] = _localSettings.EitPort.ToString(inv);
            values["OUT_TspPort"] = _localSettings.TspPort.ToString(inv);
            values["SRC_VMixPort"] = _localSettings.VMixPort.ToString(inv);
            values["DEV_InputIp"] = device?.InputIp ?? "";
            return values;
        }
    }
}
