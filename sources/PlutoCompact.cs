using Serilog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Kompaktansicht der Profile (#8): ein kleines Fenster anstelle des Hauptfensters. Sie hat keine eigene
    /// Sendelogik, sondern bedient die Buttons und Regler des ausgeblendeten Hauptfensters.</summary>
    public partial class PlutoForm
    {
        private CompactView _compact;
        private Button _btnCompact;

        /// <summary>"Compact" rechts aussen in der Zeile der Tabs; PlaceCompactButton setzt ihn unter "Maximieren".</summary>
        private void AddCompactButton()
        {
            _btnCompact = new FlexButton { Text = "Compact", ForeColor = Color.White, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, TabStop = false };
            _btnCompact.FlatAppearance.BorderSize = 0;
            _btnCompact.Click += (s, e) => ShowCompact();
            _tabStrip.Controls.Add(_btnCompact);
            ShrinkButton(_btnCompact);
            _btnCompact.Top = (TabRowStrip.TabHeight - _btnCompact.Height) / 2;
            _btnCompact.Left = _tabStrip.Width - _btnCompact.Width - 8;
            new ToolTip().SetToolTip(_btnCompact, "Small window with presets, PTT, DRV and spectrum");
        }

        /// <param name="centerX">Mitte des Fensterknopfs "Maximieren" in Bildschirmkoordinaten.</param>
        private void PlaceCompactButton(int centerX)
        {
            if (_btnCompact == null) return;
            int left = centerX - PointToScreen(Point.Empty).X - _btnCompact.Width / 2;
            _btnCompact.Left = Math.Min(left, ClientSize.Width - _btnCompact.Width - 2);
            _tabStrip.Invalidate();   // die Geraete-Info endet links vom Button
        }

        /// <summary>Das Hauptfenster ausblenden und die Kompaktansicht zeigen.</summary>
        private void ShowCompact()
        {
            if (_compact != null) return;
            _compact = new CompactView(this);
            _compact.Show();
            Hide();
            PlaceTitleBarButtons();   // die Buttons der Titelzeile gehen mit
            _compact.Activate();
            _localSettings.CompactView = true;
            _localSettingsManager.SaveSettings(_localSettings);
        }

        private void ShowFull()
        {
            if (_compact == null) return;
            var view = _compact;
            SaveCompactPlacement();
            _compact = null;
            Show();
            PlaceTitleBarButtons();
            Activate();
            view.CloseForSwitch();
            _localSettings.CompactView = false;
            _localSettingsManager.SaveSettings(_localSettings);
        }

        private void SaveCompactPlacement()
        {
            if (_compact == null || _compact.WindowState != FormWindowState.Normal) return;
            _localSettings.CompactWindow = new[] { _compact.Left, _compact.Top, _compact.ClientSize.Width, _compact.ClientSize.Height };
            _localSettingsManager.SaveSettings(_localSettings);
        }

        private sealed class CompactView : Form
        {
            private const int BaseWidth = 400, BaseHeight = 420;
            // die Zeilen "VN", "Narrow", "Wide" im Reception Spectrum des Hauptfensters
            private static readonly string[] Groups = { "NARROW", "TYPICAL", "WIDE" };

            private readonly PlutoForm _main;
            private bool _switching, _syncing;

            // Grundmasse bei 400 x 420; Layout() rechnet sie auf die Fenstergroesse um
            private readonly Dictionary<Control, Rectangle> _places = new Dictionary<Control, Rectangle>();
            private Font _font, _presetFont;
            private float _zoom = 1;

            private readonly Label _lblTarget, _lblDrv, _lblDrvUnit, _lblQueue;
            private readonly FlexButton _btnTop, _btnFull, _btnLoc, _btnStop;
            private readonly FlexComboBox _cmbEncoder;
            private readonly FlexButton[] _tabs = new FlexButton[Groups.Length];
            private readonly List<FlexButton> _presets = new List<FlexButton>();
            private readonly List<Button> _sources = new List<Button>();   // die Profil-Buttons dazu
            private readonly List<FlexButton> _players = new List<FlexButton>();
            private readonly CompactPttButton _ptt = new CompactPttButton();
            private readonly CompactFader _drv = new CompactFader();
            private readonly CompactQueueBar _queue = new CompactQueueBar();
            private readonly CompactSpectrum _spectrum = new CompactSpectrum();
            private readonly ToolTip _tip = new ToolTip { AutoPopDelay = 20000 };
            private readonly System.Windows.Forms.Timer _sync = new System.Windows.Forms.Timer { Interval = 150 };

            private int _group;
            private string _presetSignature, _playerSignature, _followedSr;

            // PTT ohne laufenden Encoder: erst den Encoder starten, dann PTT
            private DateTime? _pttPending;

            private DateTime _drvStored;   // kurze Rueckmeldung unter dem Regler

            /// <summary>"stored" unter dem Regler, auch wenn die DJ-Konsole gespeichert hat.</summary>
            public void ShowStored() { _drvStored = DateTime.UtcNow; }

            private sealed class Encoder
            {
                public string Codec, Hardware;
                public override string ToString() { return Codec + (Hardware == "SW" ? " software" : " " + Hardware); }
            }

            public CompactView(PlutoForm main)
            {
                _main = main;
                AutoScaleMode = AutoScaleMode.None;
                Font = DarkTheme.StandardFont();
                Text = "OpenTransmitter";
                Icon = main.Icon;
                BackColor = DarkTheme.Frame;
                ForeColor = Color.White;
                MaximizeBox = false;
                SizeGripStyle = SizeGripStyle.Show;

                _lblTarget = Add(new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }, 6, 4, 240, 23);
                _btnTop = AddButton("On Top", 250, 4, 62, 23, () =>
                {
                    TopMost = !TopMost;
                    _main._localSettings.CompactOnTop = TopMost;
                    _main._localSettingsManager.SaveSettings(_main._localSettings);
                    _btnTop.Active = TopMost;
                });
                _btnFull = AddButton("Full view", 316, 4, 78, 23, () => _main.ShowFull());
                _tip.SetToolTip(_btnTop, "Keep this window on top");
                _tip.SetToolTip(_btnFull, "Back to the full window");

                _cmbEncoder = Add(new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 6, 34, 107, 23);
                foreach (var codec in PlutoProfileSettings.Encoders)
                    foreach (var hardware in EncoderHardware.All.Where(h => EncoderHardware.FfmpegName(codec, h) != null))
                        _cmbEncoder.Items.Add(new Encoder { Codec = codec, Hardware = hardware });
                _cmbEncoder.SelectedIndexChanged += (s, e) => { if (!_syncing) SelectEncoder((Encoder)_cmbEncoder.SelectedItem); };
                _tip.SetToolTip(_cmbEncoder, "Encoder - stop the running profile before changing it");
                _btnLoc = AddButton("LOC", 117, 34, 36, 23, () => { _pttPending = null; _main.BtnLoc_Click(_main._btnLoc, EventArgs.Empty); });

                for (int i = 0; i < Groups.Length; i++)
                {
                    int group = i;
                    _tabs[i] = AddButton(Groups[i], 6 + i * 104, 62, 100, 23, () => { _group = group; Sync(); });
                }
                _tip.SetToolTip(_tabs[0], "Narrow: 125 kS and less");
                _tip.SetToolTip(_tabs[1], "Typical: 500, 333 and 250 kS");
                _tip.SetToolTip(_tabs[2], "Wide: 1000 kS and more");

                Add(_ptt, 6, 184, 242, 94);
                _ptt.Click += (s, e) => PttClicked();
                _btnStop = AddButton("Stop", 252, 184, 62, 94, async () => await StopAllAsync());
                _btnStop.LitWhenEnabled = true;
                _btnStop.DimWhenDisabled = true;
                _tip.SetToolTip(_btnStop, "PTT off and stop ffmpeg");

                Add(new Label { Text = "DRV", TextAlign = ContentAlignment.MiddleCenter }, 320, 32, 44, 18);
                Add(_drv, 320, 50, 44, 192);
                _lblDrv = Add(new Label { TextAlign = ContentAlignment.TopCenter }, 318, 244, 48, 18);
                _lblDrvUnit = Add(new Label { TextAlign = ContentAlignment.TopCenter }, 318, 262, 48, 18);   // "dBm" bzw. rot "stored"
                _drv.Moved += value => _main.tbPower.Value = value;
                _drv.ResetAsked += () => _main.ResetDrvToProfile();
                _drv.StoreAsked += () => { if (_main.StoreDrvInProfile()) _drvStored = DateTime.UtcNow; Sync(); };
                _tip.SetToolTip(_drv, "PRF_DRV [dBm], limited to DEV_DrvMax (red line)\nRight-click: back to the value of the profile\nHold the right button 3 s: store it in the profile");

                Add(new Label { Text = "Q", TextAlign = ContentAlignment.MiddleCenter }, 370, 32, 24, 18);
                Add(_queue, 370, 50, 24, 210);
                _lblQueue = Add(new Label { TextAlign = ContentAlignment.TopCenter }, 364, 262, 36, 18);
                _tip.SetToolTip(_queue, "Buffer queue, 0 to 100 frames (only while transmitting)");

                Add(_spectrum, 0, 284, BaseWidth, BaseHeight - 284);
                _spectrum.Chosen += ChannelChosen;

                _group = GroupOf(CurrentSymbolRate());
                Place();
                _sync.Tick += (s, e) => Sync();
                _sync.Start();
                Sync();
                DarkTheme.ApplyTitleBar(this);

                Resize += (s, e) => LayoutScaled();
                // das Seitenverhaeltnis erst beim Loslassen herstellen, sonst springt der Rahmen beim Ziehen
                ResizeEnd += (s, e) =>
                {
                    var size = new Size((int)Math.Round(BaseWidth * _zoom), (int)Math.Round(BaseHeight * _zoom));
                    if (ClientSize != size) ClientSize = size;
                    _main.SaveCompactPlacement();
                };
                // Schliessen (X, Taskleiste, Task-Manager) beendet die App wie im Hauptfenster (Encoder und PTT aus). Sonst
                // liefe sie ohne sichtbares Fenster weiter. Beim Abmelden bekommt das Hauptfenster selbst Bescheid.
                FormClosing += (s, e) =>
                {
                    if (_switching || e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.ApplicationExitCall) return;
                    e.Cancel = true;
                    _main.SaveCompactPlacement();
                    _switching = true;
                    _main.BeginInvoke((Action)_main.Close);
                };
            }

            public void CloseForSwitch()
            {
                _switching = true;
                _pttPending = null;
                Close();
                Dispose();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _sync.Dispose();
                    _tip.Dispose();
                    _font?.Dispose();
                    _presetFont?.Dispose();
                }
                base.Dispose(disposing);
            }

            private void Place()
            {
                Rectangle wanted;
                var saved = _main._localSettings.CompactWindow;
                StartPosition = FormStartPosition.Manual;
                var zoom = saved != null && saved.Length == 4 ? Math.Max(0.7f, Math.Min(2f, saved[2] / (float)BaseWidth)) : 1f;
                ClientSize = new Size((int)(BaseWidth * zoom), (int)(BaseHeight * zoom));
                MinimumSize = SizeFromClientSize(new Size(BaseWidth * 7 / 10, BaseHeight * 7 / 10));
                wanted = saved != null && saved.Length == 4 ? new Rectangle(saved[0], saved[1], Width, Height) : new Rectangle(_main.Left, _main.Top, Width, Height);
                Location = OnScreen(wanted) ? wanted.Location : Screen.PrimaryScreen.WorkingArea.Location;
                TopMost = _main._localSettings.CompactOnTop;
                _btnTop.Active = TopMost;
                LayoutScaled();
            }

            private T Add<T>(T control, int x, int y, int width, int height) where T : Control
            {
                _places[control] = new Rectangle(x, y, width, height);
                Controls.Add(control);
                return control;
            }

            private FlexButton AddButton(string text, int x, int y, int width, int height, Action click)
            {
                var button = new FlexButton { Text = text, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
                button.FlatAppearance.BorderSize = 0;
                button.Click += (s, e) => click();
                return Add(button, x, y, width, height);
            }

            private Rectangle Scaled(Rectangle r)
            {
                return new Rectangle((int)Math.Round(r.X * _zoom), (int)Math.Round(r.Y * _zoom), (int)Math.Round(r.Width * _zoom), (int)Math.Round(r.Height * _zoom));
            }

            private void LayoutScaled()
            {
                if (WindowState == FormWindowState.Minimized || _places.Count == 0) return;
                _zoom = Math.Max(0.5f, Math.Min(ClientSize.Width / (float)BaseWidth, ClientSize.Height / (float)BaseHeight));
                // Neue Schriften nur bei neuer Groesse: eine gleiche Schrift uebernimmt ein Control nicht, es behielte die
                // alte, die dann nicht freigegeben werden darf
                Font oldFont = null, oldPreset = null;
                if (_font == null || Math.Abs(_font.Size - 9f * _zoom) > 0.01f)
                {
                    oldFont = _font;
                    oldPreset = _presetFont;
                    _font = new Font("Segoe UI Semibold", 9f * _zoom);
                    _presetFont = new Font("Segoe UI Semibold", 9.5f * _zoom);
                }
                SuspendLayout();
                foreach (var place in _places)
                {
                    place.Key.Font = _presets.Contains(place.Key) ? _presetFont : _font;
                    place.Key.Bounds = Scaled(place.Value);
                }
                ResumeLayout();
                oldFont?.Dispose();
                oldPreset?.Dispose();
                Invalidate(true);
            }

            // ---- Profile ---------------------------------------------------------------------------------------------

            private static int GroupOf(double sr) { return sr < 250 ? 0 : sr < 1000 ? 1 : 2; }

            private static double SymbolRateOf(Button source)
            {
                return double.TryParse(((string)source.Tag).Split('|')[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var sr) ? sr : 0;
            }

            private double CurrentSymbolRate()
            {
                return double.TryParse(_main._activeProfileSr ?? _main.CmbDatvSr.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var sr) ? sr : 500;
            }

            private Button CurrentSource()
            {
                return _main._srProfileButtons.FirstOrDefault(b => (string)b.Tag == _main._activeProfileMode + "|" + _main._activeProfileSr);
            }

            private void SelectEncoder(Encoder encoder)
            {
                if (encoder == null) return;
                if (_main._activeProfileButton != null)
                {
                    // nach der Liste, sonst bleibt sie hinter der Meldung offen; Sync() stellt die Auswahl zurueck
                    BeginInvoke((Action)(() =>
                    {
                        MessageBox.Show(this, "A profile is running - stop it first, then change the encoder.", "Profile", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Sync();
                    }));
                    return;
                }
                _pttPending = null;
                if (_main.CurrentEncoderName() != encoder.Codec) _main.SelectEncoder(encoder.Codec);
                if (_main.HardwareFor(encoder.Codec) != encoder.Hardware) _main.SelectHardware(encoder.Hardware);
                _main.ShowHardware();
                Sync();
            }

            /// <summary>Die Preset-Buttons des Tabs neu aufbauen, wenn sich die Profil-Buttons geaendert haben.</summary>
            private void SyncPresets()
            {
                var wanted = _main._srProfileButtons.Where(b => GroupOf(SymbolRateOf(b)) == _group)
                    .OrderBy(SymbolRateOf).ThenBy(b => _main._profileGrid.CellOf(b)).ToList();
                string signature = _group + ":" + _main._shownButtonEncoder + ":" + string.Join(",", wanted.Select(b => b.Tag + "#" + b.GetHashCode()));
                if (signature != _presetSignature)
                {
                    _presetSignature = signature;
                    foreach (var old in _presets) { _places.Remove(old); old.Dispose(); }
                    _presets.Clear();
                    _sources.Clear();
                    // 4 je Reihe in 88 Punkt Hoehe; mehr als zwei Reihen werden niedriger
                    int rows = Math.Max(2, (wanted.Count + 3) / 4), height = (88 - (rows - 1) * 4) / rows;
                    for (int i = 0; i < wanted.Count; i++)
                    {
                        var source = wanted[i];
                        var button = AddButton("", 6 + (i % 4) * 78, 90 + (i / 4) * (height + 4), 74, height, () => PresetClicked(source));
                        _presets.Add(button);
                        _sources.Add(source);
                    }
                    LayoutScaled();
                }

                string encoder = _main.CurrentTemplateKey() ?? "HEVC";
                for (int i = 0; i < _presets.Count; i++)
                {
                    var button = _presets[i];
                    var source = (FlexButton)_sources[i];
                    var id = ((string)source.Tag).Split('|');
                    _main._profileSettings.Profiles.TryGetValue(PlutoProfileSettings.Key(id[0], id[1], encoder), out var profile);
                    string mode = string.IsNullOrEmpty(profile?.Mode) ? id[0] : profile.Mode;
                    // ab drei Reihen ist nur Platz fuer eine Zeile: dann wie im Hauptfenster beschriftet
                    string text = _presets.Count > 8 ? source.Text : id[1] + "\n" + mode;
                    if (button.Text != text)
                    {
                        button.Text = text;
                        _tip.SetToolTip(button, mode + ", " + id[1] + " kS - " + (profile?.Status ?? "no profile") + "\nClick: start, click again: stop");
                    }
                    if (button.ForeColor != source.ForeColor) button.ForeColor = source.ForeColor;
                    if (button.Alarm != source.Alarm) button.Alarm = source.Alarm;
                    if (button.Active != source.Active) button.Active = source.Active;
                }
            }

            private async void PresetClicked(Button source)
            {
                if (source == _main._activeProfileButton) { await StopAllAsync(); return; }
                if (_main._pttOn || _main._pttWait != null) return;   // waehrend der Sendung bleibt das Profil
                _pttPending = null;
                _main.ClickProfileButton(source);
                Sync();
            }

            private async System.Threading.Tasks.Task StopAllAsync()
            {
                _pttPending = null;
                _main.CancelPttWait("Stop");
                if (_main._pttOn) await _main.SendPttAsync(false, System.Threading.CancellationToken.None);
                if (_main._activeProfileButton != null) _main.ClickProfileButton(_main._activeProfileButton);
                if (!IsDisposed) Sync();
            }

            // ---- PTT -------------------------------------------------------------------------------------------------

            /// <summary>Warum PTT nicht eingeschaltet werden darf; null = frei. Ausschalten ist immer moeglich.</summary>
            private string LockReason()
            {
                if (_main.CurrentDevice()?.RxOnly == true) return "locked: device is RX only";
                if (!_main._plutoReachable) return "locked: device not reachable";
                if (_main.Btn_Status_LOCAL) return "locked: LOC, local only";
                if (_main.BandPlanLock() != null) return "locked: 500 kS+ above " + PlutoSpectrumWidget.No500KsAboveMHz.ToString("0", CultureInfo.InvariantCulture) + " MHz";
                return _main.OccupiedChannel() != null ? "locked: channel occupied" : null;
            }

            private void PttClicked()
            {
                if (_main._pttOn || _main._pttWait != null) { _main.BtnPTT_Click(_main.btnPTT, EventArgs.Empty); return; }
                if (_pttPending != null) { _pttPending = null; Sync(); return; }   // zweiter Klick: doch nicht senden
                if (LockReason() != null) return;
                if (_main.FfmpegActive) { _main.BtnPTT_Click(_main.btnPTT, EventArgs.Empty); return; }

                var source = CurrentSource();
                if (source == null)
                {
                    MessageBox.Show(this, "Pick a preset first.", "OpenTransmitter", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (_main._activeProfileButton != null) _main.ClickProfileButton(_main._activeProfileButton);   // steht, lief aber nicht
                _main.ClickProfileButton(source);
                if (_main.FfmpegActive) _pttPending = DateTime.UtcNow;
                Sync();
            }

            private bool EngineRunning()
            {
                return _main.FfmpegActive && _main._engineProcess != null && Process.GetProcessesByName(_main._engineProcess).Length > 0;
            }

            private void SyncPtt()
            {
                string locked = LockReason();
                if (_pttPending != null)
                {
                    double waited = (DateTime.UtcNow - _pttPending.Value).TotalSeconds;
                    if (!_main.FfmpegActive || locked != null || waited > 10)
                    {
                        Log.Information("Kompakt: PTT nach Encoderstart verworfen ({Reason})", locked ?? "Encoder nicht bereit");
                        _pttPending = null;
                    }
                    else if (waited >= 2 && EngineRunning() && _main.PttGateOpen())
                    {
                        _pttPending = null;
                        _main.btnPTT.Enabled = true;
                        _main.BtnPTT_Click(_main.btnPTT, EventArgs.Empty);
                    }
                }

                if (_main._pttOn)
                    _ptt.Show(CompactPttButton.Look.OnAir, "ON AIR", _main.lblTxClock.Text);
                else if (_main._pttWait != null)
                    _ptt.Show(CompactPttButton.Look.Starting, "WAIT", "click: cancel");
                else if (_pttPending != null)
                    _ptt.Show(CompactPttButton.Look.Starting, "ENCODER", "starting, then PTT - click: cancel");
                else if (locked != null)
                    _ptt.Show(CompactPttButton.Look.Locked, "PTT", locked);
                else
                    _ptt.Show(CompactPttButton.Look.Idle, "PTT", _main.FfmpegActive ? "encoder running" : "starts encoder and transmitter");
            }

            // ---- Spektrum, Regler, Player ----------------------------------------------------------------------------

            private bool Sending() { return _main._pttOn || _main._pttWait != null || _pttPending != null; }

            private static string Key(double sr) { return sr.ToString(CultureInfo.InvariantCulture); }

            /// <summary>Symbolrate, deren Kanalraster das Spektrum zeigt: die des Tabs; beim Senden immer die eigene.</summary>
            private double ShownSymbolRate()
            {
                double current = CurrentSymbolRate();
                if (Sending() || GroupOf(current) == _group) return current;
                return _sources.Count > 0 ? SymbolRateOf(_sources[0]) : new double[] { 125, 500, 1000 }[_group];
            }

            /// <summary>Ein Kanal gilt fuer alle Presets des Tabs. Ist das laufende Profil aus einem anderen Tab, wird er nur
            /// gemerkt und geht erst mit dem Preset an die Box.</summary>
            private void ChannelChosen(SpectrumChannel channel)
            {
                var widget = _main._spectrumWidget;
                if (widget == null) return;   // auch waehrend der Sendung, wie im Hauptfenster
                double sr = ShownSymbolRate(), current = CurrentSymbolRate();
                LastChannelInfo info;
                if (GroupOf(sr) == GroupOf(current))
                {
                    widget.SelectChannel(current, channel.DownlinkMHz);   // merkt ihn fuer die eigene SR und sendet ihn
                    _main._localSettings.LastChannelBySr.TryGetValue(Key(current), out info);
                }
                else
                {
                    info = widget.ChannelInfo(sr, channel.DownlinkMHz);
                    _main._channelChosenSr = null;   // das naechste Preset holt den gemerkten Kanal
                }
                if (info == null) return;
                foreach (var other in _main._srProfileButtons.Select(SymbolRateOf).Where(o => GroupOf(o) == GroupOf(sr)))
                    _main._localSettings.LastChannelBySr[Key(other)] = info;
                _main._localSettingsManager.SaveSettings(_main._localSettings);
                Sync();
            }

            private void SyncSpectrum()
            {
                var widget = _main._spectrumWidget;
                if (widget == null) return;
                double sr = ShownSymbolRate();
                bool own = GroupOf(sr) == GroupOf(CurrentSymbolRate());
                double? marker = own ? _main._markerDownlinkMHz : _main.RecallChannel(Key(sr))?.DownlinkMHz;
                var channels = widget.Channels(sr);
                if (!_main._pttOn)
                    foreach (var c in channels) c.Occupied = widget.OccupiedBy(c.DownlinkMHz, sr) != null;
                _spectrum.Show(widget.Fft, widget.StartMHz, widget.SpanMHzTotal, channels, sr, marker, _main._pttOn,
                    _main._pttOn && _main._markerDownlinkMHz is double mhz ? widget.Dbb(mhz, sr) : null);
            }

            private static readonly string[] DefaultPlayerNames = { "MPV", "VLC", "FFPL" };

            /// <summary>Bis zu drei Player der Gruppe "Player": die gewaehlten Namen; fehlt einer, rueckt der naechste nach.</summary>
            private List<ProgramEntry> ShownPlayers()
            {
                var all = _main.Programs.Players;
                var shown = (_main._localSettings.CompactPlayers ?? DefaultPlayerNames)
                    .Select(name => all.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                    .Where(p => p != null).Distinct().Take(3).ToList();
                shown.AddRange(all.Where(p => !shown.Contains(p)).Take(3 - shown.Count).ToList());
                return shown;
            }

            /// <summary>Rechtsbuendig neben dem Regler; Rechtsklick waehlt den Player fuer diesen Platz.</summary>
            private void SyncPlayers()
            {
                var entries = ShownPlayers();
                string signature = string.Join(",", entries.Select(p => p.Name + "#" + p.GetHashCode()));
                if (signature != _playerSignature)
                {
                    _playerSignature = signature;
                    foreach (var old in _players) { _places.Remove(old); old.ContextMenuStrip?.Dispose(); old.Dispose(); }
                    _players.Clear();
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var entry = entries[i];
                        // kurz, damit er auf den Button passt: "MPC-BE" heisst "MPC"
                        string text = entry.Name.Split('-', ' ')[0];
                        var button = AddButton(text.Length > 5 ? text.Substring(0, 5) : text, 314 - (entries.Count - i) * 48 + 4, 34, 44, 23, () =>
                        {
                            var source = _main._playerFlow.Controls.OfType<Button>().FirstOrDefault(b => b.Tag == entry);
                            _main.ClickProfileButton(source);
                        });
                        button.Tag = entry;
                        button.ContextMenuStrip = PlayerMenu(i);
                        _tip.SetToolTip(button, "Start/stop " + entry.Name + "\nRight-click: choose another player");
                        _players.Add(button);
                    }
                    LayoutScaled();
                }
                foreach (var button in _players) button.Active = _main._runningPrograms.Contains((ProgramEntry)button.Tag);
            }

            private ContextMenuStrip PlayerMenu(int slot)
            {
                var menu = new ContextMenuStrip();
                menu.Opening += (s, e) =>
                {
                    menu.Items.Clear();
                    var shown = ShownPlayers();
                    foreach (var player in _main.Programs.Players)
                    {
                        var chosen = player;
                        var item = new ToolStripMenuItem(player.Name, null, (ms, me) => ChoosePlayer(slot, chosen)) { Checked = slot < shown.Count && shown[slot] == player };
                        menu.Items.Add(item);
                    }
                    DarkTheme.ApplyMenu(menu);
                    e.Cancel = menu.Items.Count == 0;
                };
                return menu;
            }

            /// <summary>Steht der Player schon auf einem anderen Platz, tauschen beide.</summary>
            private void ChoosePlayer(int slot, ProgramEntry player)
            {
                var shown = ShownPlayers();
                if (slot >= shown.Count) return;
                int other = shown.IndexOf(player);
                if (other >= 0) shown[other] = shown[slot];
                shown[slot] = player;
                _main._localSettings.CompactPlayers = shown.Select(p => p.Name).ToArray();
                _main._localSettingsManager.SaveSettings(_main._localSettings);
                // der naechste Takt von Sync() baut die Buttons neu auf, dann ist das Menue zu
            }

            private void Sync()
            {
                if (IsDisposed || _switching) return;
                string codec = _main.CurrentEncoderName();
                var encoder = codec == null ? null : _cmbEncoder.Items.Cast<Encoder>().FirstOrDefault(e => e.Codec == codec && e.Hardware == _main.HardwareFor(codec));
                _syncing = true;
                if (!_cmbEncoder.DroppedDown && _cmbEncoder.SelectedItem != encoder) _cmbEncoder.SelectedItem = encoder;
                _syncing = false;
                // ein neu geladenes Profil: seinen Tab zeigen (danach darf man frei blaettern)
                if (_followedSr != _main._activeProfileSr)
                {
                    _followedSr = _main._activeProfileSr;
                    _group = GroupOf(CurrentSymbolRate());
                }

                _btnLoc.Active = _main.Btn_Status_LOCAL;
                string target = _main._lblLocInfo?.Text ?? "";
                if (_lblTarget.Text != target) _lblTarget.Text = target;
                for (int i = 0; i < _tabs.Length; i++) _tabs[i].Active = i == _group;
                SyncPresets();
                SyncPlayers();
                SyncPtt();
                _btnStop.Enabled = _main._activeProfileButton != null || _main._pttOn;

                int drv = _main.tbPower.Value;
                decimal limit = _main.DrvMax;
                _drv.Show(drv, (int)(limit * 10));
                string text = (drv / 10.0).ToString("0.0", CultureInfo.InvariantCulture);
                if (_lblDrv.Text != text) _lblDrv.Text = text;
                bool stored = (DateTime.UtcNow - _drvStored).TotalSeconds < 2;
                string unit = stored ? "stored" : "dBm";
                if (_lblDrvUnit.Text != unit) _lblDrvUnit.Text = unit;
                _lblDrvUnit.ForeColor = stored ? Color.FromArgb(255, 90, 90) : Color.White;
                _lblDrv.ForeColor = limit != 0 && drv / 10m > limit ? Color.FromArgb(255, 90, 90) : Color.White;

                double queue = _main._pttOn ? TezukaMqtt.QueueFrames : double.NaN;
                _queue.Show(queue);
                _lblQueue.Text = double.IsNaN(queue) ? "-" : ((int)queue).ToString(CultureInfo.InvariantCulture);
                SyncSpectrum();
            }
        }
    }
}
