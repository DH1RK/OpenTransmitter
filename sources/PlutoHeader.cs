using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Gruppe "Transmit" (PTT, Sendestatus, Buffer), Raster der Profile, Reihenfolge der Tabs und was die Tabs
    /// "Profile" und "Settings" verbindet.</summary>
    public partial class PlutoForm
    {
        private const int MaxWindowHeight = 1080;

        private TabPage _tabSettings, _tabEit;
        private Panel panelSettings, panelEit;
        private GroupBox _grpSpectrum;
        private bool _keepUiValues;   // "Apply + Start TX": der Profilklick uebernimmt die Maske statt der Profildatei

        private const int ProfileColumns = 4, ProfileRows = 7;
        private const int ProfileGroupWidth = 350;   // Gruppe "Profile" links, "Transmit" rechts daneben
        private ButtonGrid _profileGrid;
        private Button _btnProfileReorga;
        private bool _programmaticClick;

        /// <summary>Menue "Reorga" (rechte Maustaste): nur so beginnt das Umordnen.</summary>
        private ContextMenuStrip ReorgaMenu(ButtonGrid grid, Button reorga)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Reorga", null, (s, e) => SetReorga(grid, reorga, true));
            return menu;
        }

        /// <summary>Der gerastete Button "Reorga" auf dem Rahmen links neben "rightOf": nur beim Umordnen sichtbar, ein
        /// Klick beendet es.</summary>
        private Button AddReorgaButton(Control parent, Button rightOf, ButtonGrid grid)
        {
            var btn = AddSettingsActionButton("Reorga", rightOf.Left - ButtonMinWidth - 6, rightOf.Top, ButtonMinWidth, null, parent);
            btn.Click += (s, e) => SetReorga(grid, btn, false);
            SetToggleImage(btn, true);
            btn.Visible = false;
            return btn;
        }

        private void SetReorga(ButtonGrid grid, Button reorga, bool on)
        {
            grid.Reorga = on;
            reorga.Visible = on;
        }

        /// <summary>Felder der Buttons des gezeigten Encoders merken und speichern.</summary>
        private void SaveProfileCells()
        {
            var cells = ProfileCellsOf(_shownButtonEncoder ?? ProfileButtonEncoder);
            cells.Clear();
            foreach (var b in _srProfileButtons) cells[(string)b.Tag] = _profileGrid.CellOf(b);
            _localSettings.ProfileGridColumns = ProfileColumns;
            _localSettingsManager.SaveSettings(_localSettings);
        }

        /// <summary>Eigene Seiten fuer "Settings" und "EIT", so gross wie die vorhandenen, damit die Gruppen richtig rechnen.</summary>
        private void CreateExtraPages()
        {
            (_tabSettings, panelSettings) = CreatePage("Settings");
            (_tabEit, panelEit) = CreatePage("EIT");
        }

        private (TabPage, Panel) CreatePage(string title)
        {
            var page = new TabPage(title) { BackColor = ThemeBg, Size = tabPageProfile.Size };
            var panel = new Panel { Size = panelProfile.Size, Dock = DockStyle.Fill, AutoScroll = true, BackColor = ThemeBg };
            page.Controls.Add(panel);
            tabControlMain.TabPages.Add(page);
            return (page, panel);
        }

        /// <summary>Programs, EIT, Profile, Settings, dann der Rest; beim Start steht der erste Tab vorn.</summary>
        private void OrderTabs()
        {
            var first = new[] { tabPagePrograms, _tabEit, tabPageProfile, _tabSettings, tabPageControl, tabPagePluto };
            var pages = first.Concat(tabControlMain.TabPages.Cast<TabPage>().Except(first)).ToArray();
            tabControlMain.TabPages.Clear();
            tabControlMain.TabPages.AddRange(pages);
            tabControlMain.SelectedTab = tabPagePrograms;
            _tabStrip.Rebuild();
        }

        /// <summary>Strg+Pfeil links/rechts blaettert durch die Tabs (die Pfeiltasten allein bleiben den Eingabefeldern).</summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Left) || keyData == (Keys.Control | Keys.Right))
            {
                int step = keyData == (Keys.Control | Keys.Right) ? 1 : tabControlMain.TabCount - 1;
                tabControlMain.SelectedIndex = (tabControlMain.SelectedIndex + step) % tabControlMain.TabCount;
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>PTT, Sendestatus (links) und die Buffer-Graphen (rechts) der Gruppe "Transmit"; dazwischen stehen die
        /// Regler (PlutoProfileTab.cs). Bei aktivem PTT bekommt die Gruppe den roten Rahmen (siehe UpdateTxFrame).</summary>
        private void BuildTransmitControls(GroupBox grp, int graphWidth)
        {
            _grpTx = grp;
            var bold = new Font(Font, FontStyle.Bold);

            btnPTT = new FlexButton { Text = "PTT", Left = 10, Top = 92, Width = 110, Height = 54, Font = new Font(Font.FontFamily, 14f, FontStyle.Bold), ForeColor = Color.Red, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            btnPTT.FlatAppearance.BorderSize = 0;
            SetToggleImage(btnPTT, false);
            btnPTT.Click += BtnPTT_Click;
            btnPTT.Enabled = false;   // erst aktiv, sobald TimerOnAir_Tick den Pluto erreicht hat
            if (btnPTT is FlexButton ptt) ptt.DimWhenDisabled = true;
            btnPTT.Visible = false;   // haelt nur noch den Zustand, bedient wird _pttBig
            grp.Controls.Add(btnPTT);

            lblOnAir = new LedLabel { Visible = false, Text = "○ Standby", Left = 10, Top = 22, Width = 122, Height = 42, ForeColor = ThemeMuted, Font = bold };
            lblTxClock = new Label { Visible = false, Left = 10, Top = 66, Width = 110, TextAlign = ContentAlignment.MiddleCenter, Height = 22, ForeColor = ThemeMuted, Font = bold };
            grp.Controls.AddRange(new Control[] { lblOnAir, lblTxClock });
            _lblTxDevice = new Label { Visible = false, Left = 64, Top = 150, Width = 104, Height = 18, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White };
            grp.Controls.Add(_lblTxDevice);
            if (CurrentDevice() != null) ShowRxOnly(CurrentDevice());

            // Buffer queue + Input bitrate (Tezuka-Telemetrie), je LED + Beschriftung und darunter der Trace.
            // Buffer queue gilt nur bei aktivem PTT, Input bitrate wird gegen die Kapazitaet (ts/bitrate) geprueft.
            _tzQueueLedColor = _tzInputLedColor = ThemeFrame;

            TraceBar Graph(string caption, string unit, int y, System.Func<Color> color)
            {
                var trace = new TraceBar(caption, unit) { Left = grp.ClientSize.Width - graphWidth - 8, Top = y, Width = graphWidth, Height = 58, Led = color };   // Hoehe wie "ADC peak" in OpenReceiver
                grp.Controls.Add(trace);
                _tzControls.Add(trace);
                return trace;
            }
            traceTzQueue = Graph("Buffer queue", " fr", 20, () => _tzQueueLedColor);
            traceTzInput = Graph("Input bitrate", " kbit/s", 82, () => _tzInputLedColor);
        }

        private readonly CompactPttButton _pttBig = new CompactPttButton();
        private readonly CompactFader _drvFader = new CompactFader { DarkFill = true };

        /// <summary>PTT und DRV wie in der Kompaktansicht (#32): links der senkrechte Regler mit seinem Wert, rechts unten
        /// PTT quer (darueber die Graphen und Fine Tune).</summary>
        private void BuildTransmitButtons(GroupBox grp)
        {
            _pttBig.SetBounds(81, 198, grp.ClientSize.Width - 81 - 8, 43);
            _pttBig.Click += (s, e) => PttClicked();
            grp.Controls.Add(_pttBig);

            const int column = 8;
            grp.Controls.Add(new Label { Text = "DRV", Left = column, Top = 18, Width = 52, Height = 18, ForeColor = ThemeText, TextAlign = ContentAlignment.MiddleCenter });
            _drvFader.SetBounds(column + 4, 36, 44, 212);   // die Schiene endet mit PTT
            _drvFader.BackColor = grp.BackColor;
            _drvFader.Moved += value => tbPower.Value = value;
            _drvFader.ResetAsked += () => ResetDrvToProfile();
            _drvFader.StoreAsked += () => StoreDrvInProfile();
            grp.Controls.Add(_drvFader);
            lblPowerValue.SetBounds(5, 247, 74, 16);   // unter Regler und PTT
            BuildStoredHint(grp, column + 4, 18);
            _netTip.SetToolTip(_drvFader, "PRF_DRV [dBm] = tx/gain of the device, 0 dB is its maximum; limited to DEV_DrvMax (red line)\nRight-click: back to the value of the profile\nHold the right button 3 s: store it in the profile");

            var sync = new System.Windows.Forms.Timer { Interval = 150 };
            sync.Tick += (s, e) => SyncTransmitButtons();
            sync.Start();
            Disposed += (s, e) => sync.Dispose();
        }

        private void SyncTransmitButtons()
        {
            if (!_pttBig.Visible) return;   // anderer Tab oder Kompaktansicht
            SyncPttButton(_pttBig);
            string tip = _pttTip.GetToolTip(btnPTT);
            if (_netTip.GetToolTip(_pttBig) != tip) _netTip.SetToolTip(_pttBig, tip);
            _drvFader.Show(tbPower.Value, (int)(DrvMax * 10));
        }

        /// <summary>Warum PTT nicht eingeschaltet werden darf; null = frei. Ausschalten ist immer moeglich.</summary>
        private string PttLockText()
        {
            if (CurrentDevice()?.RxOnly == true) return "locked: device is RX only";
            if (!_plutoReachable) return "locked: device not reachable";
            if (Btn_Status_LOCAL) return "locked: LOC, local only";
            if (BandPlanLock() != null) return "locked: 500 kS+ above " + PlutoSpectrumWidget.No500KsAboveMHz.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MHz";
            if (OccupiedChannel() != null) return "locked: channel occupied";
            return FfmpegActive ? null : "locked: pick a preset first";
        }

        private void PttClicked()
        {
            if (!_pttOn && _pttWait == null && PttLockText() != null) return;   // ohne laufenden Encoder gesperrt: den startet der Anwender
            BtnPTT_Click(btnPTT, System.EventArgs.Empty);
        }

        /// <summary>Der grosse PTT-Button beider Ansichten.</summary>
        private void SyncPttButton(CompactPttButton button)
        {
            string locked = PttLockText();
            if (_pttOn) button.Show(CompactPttButton.Look.OnAir, "ON AIR", lblTxClock.Text);
            else if (_pttWait != null) button.Show(CompactPttButton.Look.Starting, "WAIT", "click: cancel");
            else if (locked != null) button.Show(CompactPttButton.Look.Locked, "PTT", locked);
            else button.Show(CompactPttButton.Look.Idle, "PTT", "encoder running");
        }

        /// <summary>"Apply + Start TX" (Tab "Settings"): den Encoder mit den Werten der Maske (neu) starten und zu "Profile"
        /// wechseln. PTT bleibt, wie es ist.</summary>
        private void BtnApplyStart_Click(object sender, System.EventArgs e)
        {
            if (_activeProfileButton != null)
                BtnRestartProfile_Click(sender, e);
            else
            {
                var button = _srProfileButtons.FirstOrDefault(b => (string)b.Tag == _activeProfileMode + "|" + _activeProfileSr);
                if (button == null)
                {
                    MessageBox.Show(this, "No profile selected. Pick a profile on the \"Profile\" tab first.", "OpenTransmitter", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                _keepUiValues = true;
                try { ClickProfileButton(button); }
                finally { _keepUiValues = false; }
            }
            tabControlMain.SelectedTab = tabPageProfile;
        }
    }
}
