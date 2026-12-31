using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Serilog;

namespace DH1RK
{
    /// <summary>Ein Button im Tab "Programs" (settings\opentransmitter_programs.json).</summary>
    public sealed class ProgramEntry
    {
        public string Name = "";
        /// <summary>Verhalten, eines von <see cref="ProgramList.Types"/>.</summary>
        public string Type = ProgramList.Program;
        /// <summary>Programmdatei; %VARIABLEN% erlaubt.</summary>
        public string Path = "";
        public string Arguments = "";
        /// <summary>Nur "Web window": Teil des Fenstertitels, zum Schliessen.</summary>
        public string Title = "";
        /// <summary>Feld im Raster des Tabs "Programs"; -1 = noch keines (dann wird eines vergeben).</summary>
        public int Row = -1, Col = -1;
        /// <summary>Nur noch zum Uebernehmen alter Listen: dieser Button beginnt eine neue Zeile.</summary>
        public bool NewRow;
    }

    public sealed class ProgramList
    {
        public const string Program = "Program", Gentle = "Program, close gently", WebWindow = "Web window", VMix = "vMix", Command = "Command", Tezuka = "Tezuka page";
        public static readonly string[] Types = { Program, Gentle, WebWindow, VMix, Command, Tezuka };

        public List<ProgramEntry> Programs = new List<ProgramEntry>();
        /// <summary>Die Buttons der Gruppe "Player" im Tab "Profile".</summary>
        public List<ProgramEntry> Players = new List<ProgramEntry>();

        /// <summary>Platzhalter in den Argumenten: Adresse, auf der ein Player den Strom empfaengt (LOC: Local IP, sonst
        /// Empfaenger), und eine Playlist-Datei mit dieser Adresse (fuer Player, die udp:// nicht als Argument nehmen).</summary>
        public const string AddressHolder = "{CAL_PlayerAddress}", PlaylistHolder = "{CAL_PlayerPlaylist}";

        public static List<ProgramEntry> DefaultPlayers()
        {
            const string vlc = @"%ProgramW6432%\VideoLAN\VLC\vlc.exe";
            string mpv = ProgramFinder.Find("mpv.exe", "mpv", @"%ProgramW6432%\mpv", @"%ProgramW6432%\MPV Player") ?? @"%ProgramW6432%\mpv\mpv.exe";
            string ffplay = ProgramFinder.Find("ffplay.exe", @"ffmpeg\bin", @"%ProgramW6432%\ffmpeg\bin", @"C:\ffmpeg\bin") ?? @"C:\ffmpeg\bin\ffplay.exe";
            return new List<ProgramEntry>
            {
                new ProgramEntry { Name = "MPV", Path = mpv, Arguments = "udp://@" + AddressHolder },
                new ProgramEntry { Name = "VLC", Path = vlc, Arguments = "udp://@" + AddressHolder + " --avcodec-hw=none --network-caching=1500 --clock-synchro=0 --no-drop-late-frames --no-skip-frames" },
                new ProgramEntry { Name = "FFPL", Path = ffplay, Arguments = "udp://@" + AddressHolder },
                new ProgramEntry { Name = "MPC-BE", Path = @"%ProgramW6432%\MPC-BE\mpc-be64.exe", Arguments = "udp://" + AddressHolder },
            };
        }

        /// <summary>Erster Start ohne eigene Liste: nur, was auf jedem PC Sinn ergibt.</summary>
        public static ProgramList Default()
        {
            var obs = new ProgramEntry { Name = "OBS Studio", Path = @"%ProgramW6432%\obs-studio\bin\64bit\obs64.exe", Arguments = "--startvirtualcam --disable-shutdown-check" };
            var tezuka = new ProgramEntry { Name = "Tezuka", Type = Tezuka };
#if DEBUG
            var programs = new List<ProgramEntry>
            {
                obs,
                new ProgramEntry { Name = "vMix", Type = VMix, Path = @"%ProgramFiles(x86)%\vMix\vMix64.exe" },
                tezuka,
                new ProgramEntry { Name = "Wideband Chat", Type = WebWindow, Path = @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe",
                    Arguments = "--app=https://eshail.batc.org.uk/wb/chat/", Title = "QO-100 Wideband Chat" },
            };
#else
            // veroeffentlichte Fassung
            var programs = new List<ProgramEntry>
            {
                tezuka,
                new ProgramEntry { Name = "OpenReceiver", Type = Gentle, Path = ProgramFinder.Find("OpenReceiver.exe", "OpenReceiver", @"..\OpenReceiver")
                    ?? @"%ProgramW6432%\OpenReceiver\OpenReceiver.exe" },
                obs,
                new ProgramEntry { Name = "Notepad", Type = Gentle, Path = @"%SystemRoot%\System32\notepad.exe" },
            };
#endif
            return new ProgramList { Players = DefaultPlayers(), Programs = programs };
        }
    }

    /// <summary>Tab "Programs": frei belegbare Buttons. Klick startet, zweiter Klick beendet (je nach Typ);
    /// Rechtsklick bearbeitet oder loescht; "Reorga" ordnet die Buttons im Raster um.</summary>
    public partial class PlutoForm
    {
        private readonly SettingsManager<ProgramList> _programManager = new SettingsManager<ProgramList>("opentransmitter_programs");
        private ProgramList _programs;
        private const int ProgramColumns = 5;
        private FlowLayoutPanel _playerFlow;
        private ButtonGrid _programGrid;
        private Button _btnProgramReorga;
        private readonly HashSet<ProgramEntry> _runningPrograms = new HashSet<ProgramEntry>();
        private readonly ToolTip _programTips = new ToolTip();

        private void BuildProgramsTab()
        {
            var grp = NewGroup(panelPrograms, "Start/Stop", 10);
            _programGrid = new ButtonGrid
            {
                Left = 10, Top = 28, Width = grp.ClientSize.Width - 20, Height = 300, Columns = ProgramColumns, AutoScroll = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            _programGrid.Moved += () =>
            {
                foreach (var b in _programGrid.Controls.OfType<Button>())
                {
                    var entry = (ProgramEntry)b.Tag;
                    entry.Row = _programGrid.CellOf(b) / ProgramColumns;
                    entry.Col = _programGrid.CellOf(b) % ProgramColumns;
                }
                if (!_programManager.SaveSettings(_programs)) Log.Warning("Programmliste nicht gespeichert");
            };
            grp.Controls.Add(_programGrid);
            grp.Height = _programGrid.Bottom + 20;

            var add = AddSettingsActionButton("Add", grp.ClientSize.Width - 90, 0, 80, (s, e) => EditProgram(null, Programs.Programs, Programs.Programs.Count), grp);
            add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _programTips.SetToolTip(add, "Add a program button (right-click a button to edit or delete it)");

            _btnProgramReorga = AddReorgaButton(grp, add, _programGrid);
            grp.ContextMenuStrip = _programGrid.ContextMenuStrip = ReorgaMenu(_programGrid, _btnProgramReorga);
            add.Top = _btnProgramReorga.Top = -4;   // Kinder der Gruppe: nach dem Verkleinern buendig oben
            ShrinkFrameButtons(add, _btnProgramReorga);

            ShowPrograms();
        }

        private ProgramList Programs => _programs ?? (_programs = _programManager.LoadSettings(ProgramList.Default()));

        private List<ProgramEntry> ListOf(ProgramEntry entry) => Programs.Players.Contains(entry) ? Programs.Players : Programs.Programs;

        /// <summary>Die Buttons beider Gruppen neu aufbauen (soweit die Gruppe schon angelegt ist).</summary>
        private void ShowPrograms()
        {
            if (_programGrid != null)
            {
                _programGrid.AutoScrollPosition = Point.Empty;
                PlaceEntries(Programs.Programs);
                foreach (var b in FillButtons(_programGrid, Programs.Programs, true))
                {
                    var entry = (ProgramEntry)b.Tag;
                    b.Width = _programGrid.CellWidth - 6;   // alle gleich breit
                    _programGrid.Place(b, entry.Row * ProgramColumns + entry.Col);
                }
                _programGrid.Arrange();
            }
            if (_playerFlow != null)
            {
                var buttons = FillButtons(_playerFlow, Programs.Players, false);
                buttons.ForEach(b => { b.Margin = new Padding(3); b.Width = FittedWidth(b); });
                // zwei Reihen (#32), die erste mit fuenf; passen sie nicht, werden alle gleich schmaler (voller Name im Tooltip)
                int perRow = Math.Max(5, (buttons.Count + 1) / 2);
                if (buttons.Take(perRow).Sum(b => b.Width + 6) > _playerFlow.Width) perRow = (buttons.Count + 1) / 2;
                if (buttons.Take(perRow).Sum(b => b.Width + 6) > _playerFlow.Width || buttons.Skip(perRow).Sum(b => b.Width + 6) > _playerFlow.Width)
                    buttons.ForEach(b => b.Width = _playerFlow.Width / perRow - 6);
                for (int i = 0; i < buttons.Count; i++) _playerFlow.SetFlowBreak(buttons[i], i == perRow - 1);
            }
        }

        /// <summary>Eintraegen ohne Feld eines geben: alte Listen nach ihren Zeilen, neue Eintraege hinter den Vorgaenger.</summary>
        private static void PlaceEntries(List<ProgramEntry> list)
        {
            if (list.All(p => p.Row < 0))
            {
                int row = 0;
                foreach (var r in Rows(list))
                {
                    for (int i = 0; i < r.Count; i++) { r[i].Row = row + i / ProgramColumns; r[i].Col = i % ProgramColumns; }
                    row += (r.Count + ProgramColumns - 1) / ProgramColumns;
                }
                return;
            }
            var used = new HashSet<int>(list.Where(p => p.Row >= 0).Select(p => p.Row * ProgramColumns + p.Col));
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Row >= 0) continue;
                int cell = i == 0 ? 0 : list[i - 1].Row * ProgramColumns + list[i - 1].Col + 1;
                while (!used.Add(cell)) cell++;
                list[i].Row = cell / ProgramColumns;
                list[i].Col = cell % ProgramColumns;
            }
        }

        private List<Button> FillButtons(Control flow, List<ProgramEntry> entries, bool icons)
        {
            if (!icons) EndMove();   // "Move" gibt es nur bei den Playern
            flow.SuspendLayout();
            foreach (var old in flow.Controls.Cast<Control>().ToList())
            {
                old.ContextMenuStrip?.Dispose();
                old.Dispose();
            }
            var buttons = new List<Button>();
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var btn = AddProfileButton(flow, entry.Name, (s, e) => ProgramClicked((Button)s, entry));
                btn.Tag = entry;
                EnableDrag(btn, entry);
                if (entry.Type == ProgramList.Tezuka) btn.Image = TezukaIcon();
                else if (icons) btn.Image = ProgramIcon(entry);
                SetToggleImage(btn, _runningPrograms.Contains(entry));
                btn.ContextMenuStrip = ProgramMenu(entry, entries);
                string target = entry.Type == ProgramList.Tezuka ? "Tezuka web page of the active device" : (entry.Path + " " + entry.Arguments).Trim();
                _programTips.SetToolTip(btn, entry.Name + ": " + target + "\nRight-click: edit, add, " + (icons ? "reorga" : "move") + ", delete");
                buttons.Add(btn);
            }
            flow.ResumeLayout();
            return buttons;
        }

        private static string Expanded(string path) => Environment.ExpandEnvironmentVariables(path ?? "").Trim().Trim('"');

        private static Image TezukaIcon()
        {
            using (var stream = typeof(ProgramList).Assembly.GetManifestResourceStream("DH1RK.tezuka_icon.png"))
            using (var full = Image.FromStream(stream))
                return new Bitmap(full, 18, 18);
        }

        private static Image ProgramIcon(ProgramEntry entry)
        {
            try
            {
                string path = Expanded(entry.Path);
                if (!File.Exists(path)) return null;
                using (var icon = Icon.ExtractAssociatedIcon(path))
                using (var full = icon.ToBitmap())
                    return new Bitmap(full, 18, 18);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Kein Icon fuer {Path}", entry.Path);
                return null;
            }
        }

        private ContextMenuStrip ProgramMenu(ProgramEntry entry, List<ProgramEntry> list)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Edit...", null, (s, e) => EditProgram(entry, list, list.IndexOf(entry)));
            menu.Items.Add("Add after this...", null, (s, e) => EditProgram(null, list, list.IndexOf(entry) + 1));
            if (list == Programs.Programs)
                menu.Items.Add("Reorga", null, (s, e) => SetReorga(_programGrid, _btnProgramReorga, true));
            else
                menu.Items.Add("Move", null, (s, e) => StartMove(entry));
            menu.Items.Add("Delete", null, (s, e) =>
            {
                if (MessageBox.Show(this, "Delete the button \"" + entry.Name + "\"? The program itself stays.", "Programs", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    DeleteProgram(entry);
            });
            return menu;
        }

        private static List<List<ProgramEntry>> Rows(List<ProgramEntry> list)
        {
            var rows = new List<List<ProgramEntry>>();
            foreach (var p in list)
            {
                if (p.NewRow || rows.Count == 0) rows.Add(new List<ProgramEntry>());
                rows[rows.Count - 1].Add(p);
            }
            return rows;
        }

        private void StoreRows(List<ProgramEntry> list, List<List<ProgramEntry>> rows)
        {
            list.Clear();
            foreach (var r in rows.Where(r => r.Count > 0))
                for (int i = 0; i < r.Count; i++)
                {
                    r[i].NewRow = i == 0 && list.Count > 0;
                    list.Add(r[i]);
                }
            StorePrograms();
        }

        /// <summary>Ziehen mit der Maus: vor bzw. hinter den Button "target" (in dessen Zeile). Ohne target ans Ende der
        /// Zeile von "rowOf"; ohne beides in eine neue Zeile unten.</summary>
        private void DropProgram(ProgramEntry entry, ProgramEntry target, bool after, ProgramEntry rowOf = null)
        {
            var list = ListOf(entry);
            if (entry == target || (target != null && ListOf(target) != list)) return;
            var rows = Rows(list);
            rows.ForEach(r => r.Remove(entry));
            if (target != null)
            {
                var row = rows.First(r => r.Contains(target));
                row.Insert(row.IndexOf(target) + (after ? 1 : 0), entry);
            }
            else
            {
                var row = rowOf == null ? null : rows.FirstOrDefault(r => r.Contains(rowOf));
                if (row != null) row.Add(entry);
                else if (rowOf == entry) return;   // auf die eigene, sonst leere Zeile
                else if (list == Programs.Players && rows.Count > 0) rows[0].Add(entry);
                else rows.Add(new List<ProgramEntry> { entry });
            }
            StoreRows(list, rows);
        }

        private bool _programDragged;
        private ProgramEntry _movingProgram;   // nach "Move" im Menue, sonst null
        private Label _moveHint;

        private IEnumerable<Button> ProgramButtons => _playerFlow == null ? Enumerable.Empty<Button>() : _playerFlow.Controls.OfType<Button>();

        /// <summary>"Move": der Button ist markiert und kann an seine neue Stelle gezogen oder dort angeklickt werden.
        /// Nochmal anklicken oder Esc bricht ab.</summary>
        private void StartMove(ProgramEntry entry)
        {
            EndMove();
            _movingProgram = entry;
            var flow = _playerFlow;
            foreach (var b in ProgramButtons.Where(b => b.Tag == entry)) SetToggleImage(b, true);
            flow.Cursor = Cursors.SizeAll;
            _moveHint = new Label { AutoSize = true, BackColor = ThemeAccent, ForeColor = Color.Black, Text = "Move \"" + entry.Name + "\": click the new place (Esc cancels)" };
            flow.Parent.Controls.Add(_moveHint);
            _moveHint.Location = new Point(flow.Left + 90, 0);
            _moveHint.BringToFront();
        }

        private void EndMove()
        {
            if (_movingProgram == null) return;
            var entry = _movingProgram;
            _movingProgram = null;
            foreach (var b in ProgramButtons.Where(b => b.Tag == entry)) SetToggleImage(b, _runningPrograms.Contains(entry));
            if (_playerFlow != null) _playerFlow.Cursor = Cursors.Default;
            _moveHint?.Dispose();
            _moveHint = null;
        }

        /// <summary>Ziel im Verschiebe-Modus: ein Button (davor/dahinter) oder freie Flaeche (Zeilenende bzw. neue Zeile).</summary>
        private void PlaceMoving(ProgramEntry target, bool after, ProgramEntry rowOf = null)
        {
            var entry = _movingProgram;
            if (entry == null) return;
            if (target != null && ListOf(target) != ListOf(entry)) return;   // andere Gruppe: Modus bleibt
            EndMove();
            DropProgram(entry, target, after, rowOf);
        }

        private void ProgramClicked(Button btn, ProgramEntry entry)
        {
            if (_programDragged) return;
            if (_programGrid.Reorga && Programs.Programs.Contains(entry)) return;   // beim Umordnen startet nichts
            if (_movingProgram == null) ClickProgram(btn, entry);
            else if (_movingProgram == entry) EndMove();
            else PlaceMoving(entry, btn.PointToClient(Cursor.Position).X > btn.Width / 2);
        }

        /// <summary>Ziehen geht nur mit dem Button, fuer den "Move" gewaehlt wurde.</summary>
        private void EnableDrag(Button btn, ProgramEntry entry)
        {
            var from = Point.Empty;
            btn.MouseDown += (s, e) => { _programDragged = false; from = e.Button == MouseButtons.Left ? e.Location : Point.Empty; };
            btn.MouseMove += (s, e) =>
            {
                if (e.Button != MouseButtons.Left || from.IsEmpty || _movingProgram != entry) return;
                var size = SystemInformation.DragSize;
                if (Math.Abs(e.X - from.X) <= size.Width && Math.Abs(e.Y - from.Y) <= size.Height) return;
                from = Point.Empty;
                _programDragged = true;   // das Loslassen ist dann kein Klick
                btn.DoDragDrop(entry, DragDropEffects.Move);
            };
            btn.AllowDrop = true;
            btn.DragEnter += (s, e) => e.Effect = DragEffect(e, ListOf(entry));
            btn.DragDrop += (s, e) => PlaceMoving(entry, btn.PointToClient(new Point(e.X, e.Y)).X > btn.Width / 2);
            btn.PreviewKeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) EndMove(); };
        }

        private DragDropEffects DragEffect(DragEventArgs e, List<ProgramEntry> list)
        {
            return e.Data.GetData(typeof(ProgramEntry)) is ProgramEntry dragged && ListOf(dragged) == list ? DragDropEffects.Move : DragDropEffects.None;
        }

        /// <summary>Freie Flaeche als Ziel: ans Ende der Zeile auf dieser Hoehe, darunter in eine neue Zeile.</summary>
        private void EnableDrop(FlowLayoutPanel flow, bool players)
        {
            void Place(int y)
            {
                if (_movingProgram == null || (ListOf(_movingProgram) == Programs.Players) != players) return;
                var inRow = flow.Controls.Cast<Control>().LastOrDefault(c => y >= c.Top - c.Margin.Top && y < c.Bottom + c.Margin.Bottom);
                PlaceMoving(null, false, inRow?.Tag as ProgramEntry);
            }
            flow.AllowDrop = true;
            flow.DragEnter += (s, e) => e.Effect = DragEffect(e, players ? Programs.Players : Programs.Programs);
            flow.DragDrop += (s, e) => Place(flow.PointToClient(new Point(e.X, e.Y)).Y);
            flow.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Place(e.Y); };
        }

        private void DeleteProgram(ProgramEntry entry)
        {
            var list = ListOf(entry);
            int i = list.IndexOf(entry);
            if (i < 0) return;
            if (entry.NewRow && i + 1 < list.Count) list[i + 1].NewRow = true;
            list.RemoveAt(i);
            _runningPrograms.Remove(entry);
            StorePrograms();
        }

        private void StorePrograms()
        {
            if (!_programManager.SaveSettings(_programs))
                MessageBox.Show(this, "The program list could not be saved (see log).", "Programs", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            // erst nach dem Klick neu aufbauen: das Menue gehoert zu einem der Buttons
            if (IsHandleCreated) BeginInvoke((Action)ShowPrograms);
            else ShowPrograms();
        }

        private async void ClickProgram(Button btn, ProgramEntry entry)
        {
            string path = Expanded(entry.Path), args = PlayerArguments(entry.Arguments ?? "");
            if (entry.Type == ProgramList.Command)
            {
                RunCommand(btn, entry.Name, path, args);
                return;
            }

            bool start = !_runningPrograms.Contains(entry);
            if (start && entry.Type != ProgramList.Tezuka && System.IO.Path.IsPathRooted(path) && !File.Exists(path))
            {
                MessageBox.Show(this, "Program not found:\n" + path + "\n\nRight-click the button to edit it.", entry.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (start) _runningPrograms.Add(entry); else _runningPrograms.Remove(entry);
            SetToggleImage(btn, start);

            string dir = System.IO.Path.IsPathRooted(path) ? System.IO.Path.GetDirectoryName(path) : "";
            switch (entry.Type)
            {
                case ProgramList.Tezuka:
                    if (start) { OpenTezukaPage(); PlaceTezukaWindowAsync(); }
                    else { SaveTezukaPlacement(); CloseWindow("Tezuka"); }
                    break;
                case ProgramList.WebWindow:
                    if (start) Programm_Call(dir, path, args, true);
                    else CloseWindow(entry.Title);
                    break;
                case ProgramList.Gentle:
                    if (start) Programm_Call(dir, path, args, true);
                    else CloseGently(path, args);
                    break;
                case ProgramList.VMix:
                    if (start)
                    {
                        Programm_Call(dir, path, args, true);
                        if (await WaitForVMixApiReady(TimeSpan.FromSeconds(40))) await Task.Delay(2000);
                        await SendVMixFunction("StartExternal");
                    }
                    else
                    {
                        await SendVMixFunction("StopExternal");
                        Programm_Call("", System.IO.Path.GetFileName(path), "", false);
                    }
                    break;
                default:
                    Programm_Call(dir, start ? path : System.IO.Path.GetFileName(path), start ? args : "", start);
                    break;
            }
        }

        private string PlayerAddress => Btn_Status_LOCAL ? Local_IP : ReceiverIp;

        private string PlayerArguments(string args)
        {
            if (args.Contains(ProgramList.PlaylistHolder))
            {
                // PotPlayer ignoriert eine udp://-Adresse auf der Kommandozeile; eine kleine m3u-Datei startet sofort (Test 09.12.).
                string m3u = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "datv_live.m3u");
                File.WriteAllText(m3u, "#EXTM3U\r\n#EXTINF:-1,DATV - udp://" + PlayerAddress + "\r\nudp://@" + PlayerAddress + "\r\n", System.Text.Encoding.ASCII);
                args = args.Replace(ProgramList.PlaylistHolder, m3u);
            }
            return args.Replace(ProgramList.AddressHolder, PlayerAddress);
        }

        private void CloseWindow(string titlePart)
        {
            if (string.IsNullOrWhiteSpace(titlePart)) return;   // ein leerer Titel traefe jedes Fenster
            IntPtr h = FindEdgeAppWindow(titlePart);
            if (h != IntPtr.Zero)
                SendMessage((int)h, WM_SYSCOMMAND, SC_CLOSE, 0);
        }

        /// <summary>Laeuft ohne Fenster im Hintergrund (z.B. ssh); nur ein Fehler wird gemeldet.</summary>
        private void RunCommand(Button btn, string name, string program, string arguments)
        {
            FlashButtonActive(btn, 1500);
            Task.Run(() =>
            {
                string error = null;
                try
                {
                    var psi = new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                    using (var proc = Process.Start(psi))
                    {
                        var err = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(30000))
                        {
                            proc.Kill();
                            error = "no answer within 30 s";
                        }
                        else if (proc.ExitCode != 0)
                            error = err.Result.Trim().Length > 0 ? err.Result.Trim() : "exit code " + proc.ExitCode;
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                if (error != null)
                    BeginInvoke((Action)(() => MessageBox.Show(name + " failed:\n" + error, "Programs")));
                else
                    Log.Information("Programs: {Name} ausgefuehrt", name);
            });
        }

        /// <summary>Dialog fuer einen Button; entry null = neuer Button an Position index der Liste.</summary>
        private void EditProgram(ProgramEntry entry, List<ProgramEntry> list, int index)
        {
            var shown = entry ?? new ProgramEntry();
            using (var f = new Form { Text = entry == null ? "New program" : "Edit program", ClientSize = new Size(620, 250), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false })
            {
                Label Caption(string text, int y) => new Label { Text = text, Left = 12, Top = y + 3, AutoSize = true };
                var name = new TextBox { Left = 120, Top = 12, Width = 485, Text = shown.Name };
                var type = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 120, Top = 46, Width = 200 };
                type.Items.AddRange(ProgramList.Types);
                type.SelectedItem = ProgramList.Types.Contains(shown.Type) ? shown.Type : ProgramList.Program;
                var path = new TextBox { Left = 120, Top = 80, Width = 435, Text = shown.Path };
                var browse = new FlexButton { Text = "...", Left = 565, Top = 77, Width = 40, Height = 28 };
                browse.Click += (s, e) =>
                {
                    using (var dlg = new OpenFileDialog { Filter = "Programs (*.exe;*.bat;*.cmd)|*.exe;*.bat;*.cmd|All files|*.*" })
                    {
                        if (dlg.ShowDialog(f) != DialogResult.OK) return;
                        path.Text = dlg.FileName;
                        if (name.Text.Trim().Length == 0) name.Text = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
                    }
                };
                var args = new TextBox { Left = 120, Top = 114, Width = 485, Text = shown.Arguments };
                var title = new TextBox { Left = 120, Top = 148, Width = 485, Text = shown.Title };
                var hint = new Label { Left = 12, Top = 182, Width = 440, Height = 56 };
                void ShowType()
                {
                    string t = type.Text;
                    path.Enabled = browse.Enabled = args.Enabled = t != ProgramList.Tezuka;
                    title.Enabled = t == ProgramList.WebWindow;
                    hint.Text = t == ProgramList.Gentle ? "Second click closes the window normally, so that the program can finish its work."
                        : t == ProgramList.WebWindow ? "Second click closes the window whose title contains \"Window title\"."
                        : t == ProgramList.VMix ? "Starts vMix and its external output; second click stops both."
                        : t == ProgramList.Command ? "Runs once without a window (e.g. ssh); only errors are shown."
                        : t == ProgramList.Tezuka ? "Opens the web page of the active device; second click closes it."
                        : "Second click ends all processes with this program name.";
                    if (list == Programs.Players)
                        hint.Text += "\nArguments may use " + ProgramList.AddressHolder + " and " + ProgramList.PlaylistHolder + ".";
                }
                type.SelectedIndexChanged += (s, e) => ShowType();
                ShowType();
                var ok = new FlexButton { Text = "OK", Left = 435, Top = 206, Width = 80, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new FlexButton { Text = "Cancel", Left = 525, Top = 206, Width = 80, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[]
                {
                    Caption("Name", 12), name, Caption("Type", 46), type, Caption("Program", 80), path, browse,
                    Caption("Arguments", 114), args, Caption("Window title", 148), title, hint, ok, cancel,
                });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                DarkTheme.ApplyDialog(f);
                if (f.ShowDialog(this) != DialogResult.OK || name.Text.Trim().Length == 0) return;

                shown.Name = name.Text.Trim();
                shown.Type = type.Text;
                shown.Path = path.Text.Trim();
                shown.Arguments = args.Text.Trim();
                shown.Title = title.Text.Trim();
            }
            if (entry == null) list.Insert(Math.Min(index, list.Count), shown);
            StorePrograms();
        }
    }
}
