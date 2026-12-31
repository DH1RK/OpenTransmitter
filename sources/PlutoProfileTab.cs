using NAudio.CoreAudioApi;
using Serilog;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace DH1RK
{
    /// <summary>Aufbau des Tabs "Profile".</summary>
    public partial class PlutoForm
    {
        private void BuildProfileTab()
        {
            int top = 10;

            // Tab "Settings": links die Dropdowns und "Used"-Felder, rechts die Zahlenfelder, darunter "Encoder options".
            // Tab "Profile": Encoder und Player, Pluto TX, Profile, Spektrum.
            int totalWidth = Math.Max(300, panelProfile.ClientSize.Width - 30);
            int leftWidth = (totalWidth - 12) / 2;
            int rightLeft = 10 + leftWidth + 12;
            int rightWidth = totalWidth - leftWidth - 12;

            var grpSettings = NewGroupAt(panelSettings, "Settings", 10, top, leftWidth);
            var grpNum = NewGroupAt(panelSettings, "", rightLeft, top, rightWidth);

            CmbStreamMode = AddComboRow(grpSettings, "Stream Mode", StreamModeLabels, "DVB-S2/TS");
            CmbStreamMode.SelectionChangeCommitted += async (s, e) => await PublishStreamModeLiveAsync();

            CmbDatvMode = AddComboRow(grpSettings, "DATV Mode", DatvModeItems, "QPSK 2/5");
            CmbDatvMode.SelectedIndexChanged += (s, e) => Set_SR_FactorFromFEC(CmbDatvMode.Text);
            CmbDatvMode.SelectionChangeCommitted += async (s, e) => await PublishDatvModeLiveAsync();

            CmbDatvSr = AddComboRow(grpSettings, "DATV SR [KS]", new[] { "2000", "1500", "1000", "500", "333", "250", "125", "66", "33", "25", "20" }, "500");
            CmbDatvSr.SelectedIndexChanged += (s, e) => Set_SR(CmbDatvSr.Text);
            CmbDatvSr.SelectionChangeCommitted += async (s, e) => await PublishDatvSrLiveAsync();

            CmbAudioSr = AddComboRow(grpSettings, "Audio SR [Hz]", new[] { "96000", "88200", "64000", "48000", "44100", "32000", "24000", "22050", "16000", "12000", "11025", "8000" }, "48000");
            CmbAudioSr.SelectedIndexChanged += (s, e) => Set_AudioSampleRate(CmbAudioSr.Text);

            CmbAudioBr = AddComboRow(grpSettings, "Audio BR [kbit/s]", new[] { "320", "256", "192", "128", "64", "32", "16", "12", "8" }, "128");
            CmbAudioBr.SelectedIndexChanged += (s, e) => Set_AudioBitrate(CmbAudioBr.Text);
            // Checkbox "Stereo" hinter "Audio SR" (Position nach dem Setzen der Dropdown-Breiten unten).
            ChkStereo = new FlexCheckBox { Text = "Stereo", AutoSize = false, ForeColor = ThemeText, Font = InputFont() };
            grpSettings.Controls.Add(ChkStereo);
            // Audio-Codec ohne eigene Zeile, dicht hinter "Audio BR" (Position unten, wie "Stereo").
            CmbAudioCodec = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Height = RowHeight - 6 };
            CmbAudioCodec.Items.AddRange(FfmpegArgs.AudioCodecs);
            CmbAudioCodec.SelectedItem = ProfileValues.DefaultAudioCodec;
            StyleInput(CmbAudioCodec, grpSettings);
            grpSettings.Controls.Add(CmbAudioCodec);

            CmbVideoSize = AddComboRow(grpSettings, "Video Size [Px]", new[] { "3840x2160", "2560x1440", "1920x1080", "1600x900", "1280x720", "1024x576", "960x540", "854x480", "640x360", "426x240", "320x180", "256x144" }, "1920x1080");
            CmbVideoSize.SelectedIndexChanged += (s, e) => Set_VideoSize(CmbVideoSize.Text);

            CmbDatvRolloff = AddComboRow(grpSettings, "Rolloff", new[] { "0.20", "0.15" }, "0.20");   // Tezuka FIR: 0 = 0.20 (standard), 1 = 0.15 (narrow)
            CmbDatvRolloff.SelectedIndexChanged += (s, e) => Set_Rolloff(CmbDatvRolloff.Text);
            CmbDatvRolloff.SelectionChangeCommitted += async (s, e) => await PublishDatvRolloffLiveAsync();

            NudDrv = AddNumRow(grpNum, "DRV [dBm]", -80, 0, (decimal)DRV, 1);
            NudDrv.Increment = 0.1m;
            UseExactWheelStep(NudDrv);
            NudDrv.ValueChanged += (s, e) =>
            {
                DRV = (double)NudDrv.Value;
                if (_applyingDevicePower) return;
                // Tezuka: DRV wirkt live auf tx/gain (gebuendelt, damit Pfeiltasten/Mausrad nicht fluten).
                _drvLiveDebounce.Stop(); _drvLiveDebounce.Start();
            };
            _drvLiveDebounce.Tick += async (s, e) =>
            {
                _drvLiveDebounce.Stop();
                // Power-Regler (Pluto TX) mitziehen; PublishPowerLiveAsync() rechnet im Tezuka-Modus mit Offset auf tx/gain.
                tbPower.Value = Math.Max(tbPower.Minimum, Math.Min(tbPower.Maximum, (int)Math.Round(DRV * 10)));
                await PublishPowerLiveAsync();
            };

            NudGop = AddNumRow(grpNum, "GOP", 0, 200, GOP, 0);
            UseExactWheelStep(NudGop);
            NudGop.ValueChanged += (s, e) => GOP = (int)NudGop.Value;

            NudVideoUsage = AddNumRow(grpNum, "VideoUsage [%]", 0, 200, VideoUsagePercent, 0);   // >100 % moeglich: libvvenc nutzt das Ziel nur zu ~30-70 % (VVC 500 KS: 200 % ~ 60 % Kanalnutzung)
            UseExactWheelStep(NudVideoUsage);
            NudVideoUsage.ValueChanged += (s, e) => VideoUsagePercent = (int)NudVideoUsage.Value;

            NudFps = AddNumRow(grpNum, "FPS", 0, 30, FPS, 0);
            UseExactWheelStep(NudFps);
            NudFps.ValueChanged += (s, e) =>
            {
                // Lookahead steht auf dem Standard (= FPS): dann mit der Bildrate mitziehen.
                bool lookaheadFollows = NudLookahead != null && RcLookahead == FPS;
                FPS = (int)NudFps.Value;
                if (lookaheadFollows) SetNud(NudLookahead, FPS);
            };

            NudPcrPeriod = AddNumRow(grpNum, "PCR period [ms]", 0, 2000, PCR_period, 0);
            NudPcrPeriod.Increment = 5;
            UseExactWheelStep(NudPcrPeriod);
            NudPcrPeriod.ValueChanged += (s, e) => PCR_period = (int)NudPcrPeriod.Value;

            // UI in ms (50-ms-Schritte); intern (PAT_period, Profil-JSON, ffmpeg-Argument) bleibt es in Sekunden.
            NudPatPeriod = AddNumRow(grpNum, "PAT period [ms]", 0, 10000, SecToMs((decimal)PAT_period), 0);
            NudPatPeriod.Increment = 50;
            UseExactWheelStep(NudPatPeriod);
            NudPatPeriod.ValueChanged += (s, e) => PAT_period = (double)(NudPatPeriod.Value / 1000m);

            // UI in ms (25-ms-Schritte); intern (AudioDelaySec, Profil-JSON, ffmpeg-Argument) bleibt es in Sekunden.
            NudAudioDelay = AddNumRow(grpNum, "Audio Delay [ms]", 0, 5000, SecToMs((decimal)AudioDelaySec), 0);
            NudAudioDelay.Increment = 25;
            UseExactWheelStep(NudAudioDelay);
            NudAudioDelay.ValueChanged += (s, e) => AudioDelaySec = (double)(NudAudioDelay.Value / 1000m);

            NudQf = AddNumRow(grpNum, "Quantification", 0, 51, QuantificationParameter, 0);
            UseExactWheelStep(NudQf);
            NudQf.ValueChanged += (s, e) => QuantificationParameter = (int)NudQf.Value;

            TxtVideoRateUsed = AddTextRow(grpSettings, "Video Rate Used");
            TxtVideoRateUsed.ReadOnly = true;
            TxtTsRateUsed = AddTextRow(grpSettings, "TS Rate Used");
            TxtTsRateUsed.ReadOnly = true;

            // Short frame / Pilots (wie im DATV Controller) als Checkboxen; spiegeln die Modulator-Combos
            // cmbFrame / cmbPilots im Control-Tab, die weiterhin die Werte an Pluto/Tezuka liefern.
            // Short frame und Pilots in EINER Zeile, die Checkbox dicht hinter dem jeweiligen Label.
            int flagRowTop = NextRowTop(grpSettings);
            ChkShortFrame = AddInlineCheck(grpSettings, "Short frame", flagRowTop, 10);
            ChkShortFrame.Text = "on";
            ChkShortFrame.AutoSize = false;
            ChkShortFrame.CheckedChanged += (s, e) =>
            {
                if (cmbFrame != null && !_syncModChecks)
                    cmbFrame.SelectedItem = ChkShortFrame.Checked ? "ShortFrame" : "LongFrame";
            };
            ChkShortFrame.Click += (s, e) => { GuardSettingsFromDevice(); _ = TezukaMqtt.SetAsync("tx/dvbs2/frame", ChkShortFrame.Checked ? "short" : "long"); };
            ChkPilots = AddInlineCheck(grpSettings, "Pilots", flagRowTop, ChkShortFrame.Right + 20);
            ChkPilots.Text = "on";
            ChkPilots.AutoSize = false;
            ChkPilots.Checked = true;
            ChkPilots.CheckedChanged += (s, e) =>
            {
                if (cmbPilots != null && !_syncModChecks)
                    cmbPilots.SelectedItem = ChkPilots.Checked ? "On" : "Off";
            };
            ChkPilots.Click += (s, e) => { GuardSettingsFromDevice(); _ = TezukaMqtt.SetAsync("tx/dvbs2/pilots", ChkPilots.Checked ? "1" : "0"); };
            // "var." (FEC variable) steht in der Zeile von DATV Mode dicht hinter dem Dropdown (Position nach dem Setzen der Breiten unten).
            // Clipping / Underflow wie die LEDs im Tezuka-Dashboard (TX): gruen = ok, rot = Alarm (state/tx/overload, state/tx/underflow)
            int ledRowTop = flagRowTop + RowHeight + RowGap;
            AddAlarmLed(grpSettings, "Clipping", 10, ledRowTop, () => _txClipping, out _ledClipping);
            AddAlarmLed(grpSettings, "Underflow", 130, ledRowTop, () => _txUnderflow, out _ledUnderflow);
            // DMA-Balken wie "DMA" im Dashboard (state/tx/dma_transfer, Skala 0-500)
            AddDmaBar(grpSettings, ledRowTop + RowHeight + RowGap, leftWidth - 20);
            ChkVariable = new FlexCheckBox { Text = "var.", AutoSize = false, ForeColor = ThemeText, Font = InputFont() };
            grpSettings.Controls.Add(ChkVariable);
            ChkVariable.Click += async (s, e) =>
            {
                GuardSettingsFromDevice();
                // on = ACM/VCM: die Box waehlt die FEC selbst (fecmode variable); off = feste FEC aus DATV Mode.
                if (ChkVariable.Checked)
                    await TezukaMqtt.SetAsync("tx/dvbs2/fecmode", "variable");
                else
                {
                    await TezukaMqtt.SetAsync("tx/dvbs2/fecmode", "fixed");
                    string[] parts = (CmbDatvMode.Text ?? "").Split(' ');
                    if (parts.Length == 2) await TezukaMqtt.SetAsync("tx/dvbs2/fec", parts[1]);
                }
            };
            foreach (CheckBox c in new[] { ChkShortFrame, ChkPilots, ChkVariable })
                c.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            // Zahlenfelder in der Schriftgroesse von "DATV Mode".
            foreach (Control c in grpNum.Controls)
                if (c is NumericUpDown)
                    c.Font = new Font(CmbDatvMode.Font.FontFamily, CmbDatvMode.Font.SizeInPoints, CmbDatvMode.Font.Style, GraphicsUnit.Point);

            // Dropdowns und die beiden "Used"-Textfelder so breit wie das Zahlenfeld (GOP).
            foreach (Control c in new Control[] { CmbStreamMode, CmbDatvMode, CmbDatvSr, CmbAudioSr, CmbAudioBr, CmbVideoSize, CmbDatvRolloff, TxtVideoRateUsed, TxtTsRateUsed })
            {
                c.Width = NudGop.Width;
                c.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            }

            ((FlexCheckBox)ChkVariable).TextOffset = new Point(5, -1);   // Text 5 px nach rechts, mittig zur Box
            ((FlexCheckBox)ChkShortFrame).TextOffset = new Point(0, -1);   // "on" auf der Hoehe des Labels
            ((FlexCheckBox)ChkPilots).TextOffset = new Point(0, -1);
            ChkVariable.Width = TextRenderer.MeasureText("var.", ChkVariable.Font).Width + 35;
            ChkVariable.Height = RowHeight;
            ChkVariable.Left = CmbDatvMode.Right + 8;
            ChkVariable.Top = CmbDatvMode.Top + (CmbDatvMode.Height - ChkVariable.Height) / 2;

            // "Stereo" wie "var.": dicht hinter dem Dropdown, hier in der Zeile von "Audio SR".
            ((FlexCheckBox)ChkStereo).TextOffset = new Point(5, -1);
            ChkStereo.Width = TextRenderer.MeasureText("Stereo", ChkStereo.Font).Width + 35;
            ChkStereo.Height = RowHeight;
            ChkStereo.Left = CmbAudioSr.Right + 8;
            ChkStereo.Top = CmbAudioSr.Top + (CmbAudioSr.Height - ChkStereo.Height) / 2;

            CmbAudioCodec.Width = ChkStereo.Width;
            CmbAudioCodec.Left = CmbAudioBr.Right + 8;
            CmbAudioCodec.Top = CmbAudioBr.Top;
            CmbAudioCodec.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            // Beide "Used"-Felder halb so breit wie die anderen, das zweite direkt dahinter; dahinter in der TS-Zeile die Nullpakete in %.
            TxtVideoRateUsed.Width = TxtTsRateUsed.Width = NudGop.Width / 2;
            TxtVideoRateNeed = AddFieldBehind(grpSettings, TxtVideoRateUsed, TxtVideoRateUsed.Width);
            TxtTsRateNeed = AddFieldBehind(grpSettings, TxtTsRateUsed, TxtTsRateUsed.Width);
            LblNullShare = new Label { AutoSize = true, ForeColor = ThemeText, BackColor = Color.Transparent, Font = TxtTsRateNeed.Font, Left = TxtTsRateNeed.Right + 4, Top = TxtTsRateNeed.Top + 2 };
            grpSettings.Controls.Add(LblNullShare);

            // Die Eingabefelder ruecken um die Breite eines "Video Rate Used"-Feldes an ihre Beschriftung heran (#32): links
            // samt dem, was dahinter steht, rechts Beschriftung und Feld mit der linken Spalte und das Feld noch einmal.
            // hoechstens so weit, dass die Beschriftungen davor ganz bleiben
            int TextWidth(Control c) => TextRenderer.MeasureText(c.Text, c.Font).Width + 2;
            int fields = CmbStreamMode.Left;
            int shift = Math.Min(TxtVideoRateUsed.Width, fields - 12 - grpSettings.Controls.OfType<Label>().Where(c => c.Left == 10 && c.Top < ledRowTop).Max(TextWidth));
            foreach (Control c in grpSettings.Controls)
                if (c.Left >= fields && c.Top < ledRowTop && c != ChkPilots && c.Text != "Pilots") c.Left -= shift;
                else if (c is Label && c.Left == 10 && c.Width > fields - shift - 12) c.Width = fields - shift - 12;

            // Beide Spalten in EINEM Rahmen: die Zahlenfelder ruecken in die rechte Haelfte von "Einstellungen"
            // (gleiche Zeilenhoehen wie links, der linke Rahmen gibt die Linien vor).
            int column = Math.Max(leftWidth - shift, CmbAudioCodec.Right - 2);
            var captions = grpNum.Controls.OfType<Label>().ToList();
            int captionLeft = captions.Min(c => c.Left), captionWidth = captions.Max(TextWidth);
            foreach (Control c in grpNum.Controls.Cast<Control>().ToList())
            {
                grpNum.Controls.Remove(c);
                // Beschriftungen beginnen wie in "Control" unter dem "t" des Tabs; bis zum Rahmen muss noch die GOP-Zeit ("3.0 s") passen
                if (c is Label) { c.Left += column + 32; c.Width = captionWidth; }
                else
                {
                    c.Left = column + 32 + captionLeft + captionWidth + 6;
                    c.Width = Math.Min(c.Width, totalWidth - 40 - c.Left);
                }
                grpSettings.Controls.Add(c);
            }
            LblGopTime = new Label { AutoSize = true, ForeColor = ThemeText, BackColor = Color.Transparent, Font = NudGop.Font, Left = NudGop.Right + 4, Top = NudGop.Top + 2 };
            grpSettings.Controls.Add(LblGopTime);
            UpdateTimingChecks();
            panelSettings.Controls.Remove(grpNum);
            grpNum.Dispose();
            grpSettings.Width = totalWidth;
            FinishGroup(grpSettings);

            TezukaMqtt.TelemetryChanged += () =>
            {
                if (IsHandleCreated && !IsDisposed)
                    try { BeginInvoke((Action)UpdateTezukaBufferDisplay); } catch (InvalidOperationException) { }
            };
            TezukaMqtt.SettingReceived += (key, value) =>
            {
                if (IsHandleCreated && !IsDisposed)
                    try { BeginInvoke((Action)(() => ApplyDeviceSetting(key, value))); } catch (InvalidOperationException) { }
            };
            UpdateBufferDisplayMode();
            // Ohne neue Meldungen gibt es kein TelemetryChanged - der Timer sorgt dafuer, dass veraltete Werte verschwinden.
            var tzStaleTimer = new System.Windows.Forms.Timer { Interval = 500 };
            tzStaleTimer.Tick += (s, e) => { UpdateTezukaBufferDisplay(); UpdateNetworkInfo(); UpdateSdrStatus(); TryApplyInitialProfile(); };
            tzStaleTimer.Start();

            // Aktionen auf dem oberen Rahmen von "Settings" (rechtsbuendig): Store Profile | Default | Apply + Start TX.
            // Kinder des Panels (nicht der GroupBox), sonst wuerde die GroupBox den ueberstehenden Teil abschneiden.
            var btnApplyStart = AddSettingsActionButton("Apply + Start TX", grpSettings.Right - ButtonMinWidth - 10, grpSettings.Top - 7, ButtonMinWidth, BtnApplyStart_Click, panelSettings);
            btnDefaultProfile = AddSettingsActionButton("Default", btnApplyStart.Left - ButtonMinWidth - 6, btnApplyStart.Top, ButtonMinWidth, BtnDefaultProfile_Click, panelSettings);
            // Kurzer Klick: Default laden; 3 s halten: aktuelle Werte als neuen Default speichern.
            btnDefaultProfile.MouseDown += (s, ev) => { _defLongPressFired = false; _defLongPressTimer.Start(); };
            btnDefaultProfile.MouseUp += (s, ev) => _defLongPressTimer.Stop();
            btnDefaultProfile.MouseLeave += (s, ev) => _defLongPressTimer.Stop();
            _defLongPressTimer.Tick += (s, ev) => { _defLongPressTimer.Stop(); _defLongPressFired = true; DefaultUpdateFromCurrent(); };
            _slowTip.SetToolTip(btnDefaultProfile, "Click: reset the profile to its default\nHold 3 s: save the current values as new default");
            btnSaveProfile = AddSettingsActionButton("Store Profile", btnDefaultProfile.Left - ButtonMinWidth - 6, btnDefaultProfile.Top, ButtonMinWidth, BtnSaveProfile_Click, panelSettings);
            var btnCompare = AddSettingsActionButton("Compare", btnSaveProfile.Left - 116 - ButtonMinWidth - 6,   // links vom Status-Feld (PlutoNotes)
                 btnSaveProfile.Top, ButtonMinWidth, BtnCompareProfiles_Click, panelSettings);
            _slowTip.SetToolTip(btnCompare, "Compare two profiles, their defaults or the values on screen");

            // Werte je Encoder: Pixelformat und Latenz.
            var grpOptions = NewGroupAt(panelSettings, "Encoder options", 10, grpSettings.Bottom + 12, totalWidth);

            // Tab "Profile": Encoder-Auswahl links, Player-Auswahl rechts.
                        var grpEncoder = NewGroupAt(panelProfile, "Encoder", 10, 10, ProfileGroupWidth);   // so breit wie "Profile"
            var grpPlayer = NewGroupAt(panelProfile, "Player", 10 + ProfileGroupWidth + 12, 10, totalWidth - ProfileGroupWidth - 12);   // so breit wie "Transmit"
            var flowPlayer = new FlowLayoutPanel
            {
                Left = 10,
                Top = 18,
                Width = grpPlayer.ClientSize.Width - 20,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
            };
            grpPlayer.Controls.Add(flowPlayer);
            // Belegung aus der Programmliste (PlutoPrograms.cs); Hoehe fest fuer zwei Reihen
            flowPlayer.AutoSize = false;
            flowPlayer.Height = 2 * (ConnectButtonHeight + 6);
            _playerFlow = flowPlayer;
            EnableDrop(flowPlayer, true);
            var playerMenu = new ContextMenuStrip();
            playerMenu.Items.Add("Add player...", null, (ms, me) => EditProgram(null, Programs.Players, Programs.Players.Count));
            grpPlayer.ContextMenuStrip = flowPlayer.ContextMenuStrip = playerMenu;
            ShowPrograms();
            grpPlayer.Height = flowPlayer.Bottom + 10;

            var flowEncoder = new FlowLayoutPanel
            {
                Left = 10,
                Top = 18,
                Width = grpEncoder.ClientSize.Width - 20,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
            };
            grpEncoder.Controls.Add(flowEncoder);
            _btnH264 = AddProfileButton(flowEncoder, "H264", (s, e) => SelectEncoder("H264"));
            _btnHevc = AddProfileButton(flowEncoder, "HEVC", (s, e) => SelectEncoder("HEVC"));
            _btnVvc = AddProfileButton(flowEncoder, "VVC", (s, e) => SelectEncoder("VVC"));
            _btnAv1 = AddProfileButton(flowEncoder, "AV1", (s, e) => SelectEncoder("AV1"));
            _btnLoc = AddProfileButton(flowEncoder, "LOC", BtnLoc_Click);
            _slowTip.SetToolTip(_btnH264, "H.264 (AVC): every receiver decodes it, but it needs the most bit rate.\n4:2:0, 8 bit. Shows the H.264 profiles.");
            _slowTip.SetToolTip(_btnHevc, "H.265 (HEVC): much less bit rate than H.264 for the same picture.\nPixel format on tab \"Settings\". Shows the HEVC profiles.");
            _slowTip.SetToolTip(_btnVvc, "H.266 (VVC): needs even less bit rate, but is encoded by the CPU only (high load)\nand few receivers decode it. 4:2:0, 10 bit. Shows the VVC profiles.");
            _slowTip.SetToolTip(_btnAv1, "AV1: royalty free, needs much less bit rate than H.264; the receiver has to support it.\n4:2:0, 10 bit. Shows the AV1 profiles.");
            AddHardwareChoice(grpEncoder, flowEncoder.Bottom + 4);
            // Ziel des TS: nicht mehr angezeigt (#32, Tooltip an "LOC"); die Kompaktansicht liest den Text hier
            _lblLocInfo = new Label { Visible = false };
            // "LOC" ist kein Encoder: abgesetzt am rechten Rand der Gruppe
            flowEncoder.Controls.Remove(_btnLoc);
            grpEncoder.Controls.Add(_btnLoc);
            _btnLoc.Location = new Point(grpEncoder.ClientSize.Width - _btnLoc.Width - 12, flowEncoder.Top + _btnHevc.Top);
            _btnLoc.BringToFront();
            UpdateLocInfo();
            grpEncoder.Height = grpPlayer.Height = Math.Max(grpPlayer.Height, _lblEncoderInfo.Bottom + 8);

            // Pixelformat/Profil fuer hevc_nvenc (nur HEVC); H.264 (nur 4:2:0 8 Bit), VVC (libvvenc) und AV1 (libsvtav1) kennen hier nur 4:2:0 10 Bit, die Auswahl ist dort gesperrt.
            int latTop = 26;
            var lblPixFmt = new Label { Text = "Pixel format", Left = 13, Top = latTop, Height = RowHeight - 6, ForeColor = Color.White, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
            lblPixFmt.Width = TextRenderer.MeasureText(lblPixFmt.Text, lblPixFmt.Font).Width + 2;
            _cmbPixFmt = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = lblPixFmt.Right + 4, Top = latTop, Width = 120, Height = RowHeight - 6, Font = ListFont() };
            _cmbPixFmt.Items.AddRange(PixFmtLabels);
            _cmbPixFmt.SelectedIndex = 0;
            grpOptions.Controls.Add(lblPixFmt);
            grpOptions.Controls.Add(_cmbPixFmt);
            // Dahinter die Latenz-Werte des Profils (H264/HEVC: Lookahead/Delay/Buffer, VVC: GopSize/Delay), siehe ProfileValues.
            int latStart = _cmbPixFmt.Right + 20, latLeft = latStart;
            NumericUpDown AddLatencyField(string caption, decimal min, decimal max, decimal value, int decimals, string hint)
            {
                var lbl = new Label { Text = caption, Left = latLeft, Top = latTop, Height = RowHeight - 6, ForeColor = Color.White, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
                lbl.Width = TextRenderer.MeasureText(caption, lbl.Font).Width + 2;
                var nud = new NumericUpDown { Left = lbl.Right + 2, Top = latTop, Width = 50, DecimalPlaces = decimals, Minimum = min, Maximum = max, Increment = decimals > 0 ? 0.1m : 1, Value = value };
                StyleInput(nud, grpOptions);
                UseExactWheelStep(nud);
                grpOptions.Controls.Add(lbl);
                grpOptions.Controls.Add(nud);
                _latencyLabels[nud] = lbl;
                var tip = new ToolTip { AutoPopDelay = 20000 };
                tip.SetToolTip(lbl, hint);
                tip.SetToolTip(nud, hint);
                _latencyTips[nud] = tip;
                latLeft = nud.Right + 10;
                return nud;
            }
            NudLookahead = AddLatencyField("Lookahead", 0, 32, RcLookahead, 0,
                "-rc-lookahead [frames], default = FPS\neach frame of lookahead = one frame of delay; 0 = adds -delay 0");
            NudLookahead.ValueChanged += (s, e) => RcLookahead = (int)NudLookahead.Value;
            NudMaxDelay = AddLatencyField("Delay [s]", 0.1m, 5, MaxDelaySec, 1,
                "-max_delay: lead of the video time stamps over the sender clock, default H264 and HEVC 1.5 s / VVC 3.0 s\na player following the sender clock buffers twice as much\ntoo small: \"dts < pcr\" from ffmpeg, watch the buffer queue");
            NudMaxDelay.ValueChanged += (s, e) => MaxDelaySec = NudMaxDelay.Value;
            NudBufSize = AddLatencyField("Buffer [s]", 0.1m, 4, BufSizeSec, 1,
                "-bufsize in seconds of the video rate, default 2.0\nsmaller = smaller bitrate peaks, allows a smaller delay");
            NudBufSize.ValueChanged += (s, e) => BufSizeSec = NudBufSize.Value;
            latLeft = latStart;   // VVC-Feld auf dem Platz von "Lookahead"
            NudVvcGopSize = AddLatencyField("GopSize", 16, 32, VvcGopSize, 0,
                "libvvenc gopsize: number of frames the encoder arranges together (not the field \"GOP\")\n32 = default (about 3.4 s encoder delay at 25 fps), 16 = about 2.1 s");
            NudVvcGopSize.Increment = 16;
            NudVvcGopSize.ReadOnly = true;   // nur 16 oder 32 (Pfeile/Mausrad)
            NudVvcGopSize.ValueChanged += (s, e) => VvcGopSize = (int)NudVvcGopSize.Value;
            // "GopSize" ist schmaler als "Lookahead": Feld auf dessen Position ruecken.
            _latencyLabels[NudVvcGopSize].Width = _latencyLabels[NudLookahead].Width;
            NudVvcGopSize.Left = NudLookahead.Left;
            latLeft = latStart;   // AV1: einziges Feld, ganz links; eigener Wert, weil AV1 sich den Eintrag mit HEVC teilt
            NudAv1Delay = AddLatencyField("Delay [s]", 0.1m, 5, ProfileValues.DefaultMaxDelayAv1, 1,
                "-max_delay for AV1, default 3.0 s (independent of the HEVC delay)\na player following the sender clock buffers twice as much\ntoo small: \"dts < pcr\" from ffmpeg, watch the buffer queue");
            UpdateLatencyRow();
            grpOptions.Height = NudLookahead.Bottom + 10;
            InitProfileDirtyTracking();   // erst hier: alle Profil-Felder sind angelegt
            InitAudioChoices();   // danach: rot geht vor gelb

            // "Transmit" rechts neben den Profilen (vom Profil zur PTT-Taste ist es nah): links PTT, rechts daneben
            // untereinander die Buffer-Graphen, Fine Tune und Power.
            // "Player" braucht weniger Hoehe als "Encoder": die 20 px bekommt "Transmit" (#32)
            grpPlayer.Height = grpEncoder.Height - 20;
            var grpTx = NewGroupAt(panelProfile, "Transmit", 10 + ProfileGroupWidth + 12, grpPlayer.Bottom + 12, totalWidth - ProfileGroupWidth - 12);
            const int txLeft = 76;   // links davon DRV
            int txW = grpTx.ClientSize.Width - txLeft - 8;
            BuildTransmitControls(grpTx, txW);

            // tbPower haelt den DRV-Wert (Zehntel-dB); bedient wird der Regler wie in der Kompaktansicht (BuildDrvFader).
            lblPowerValue = new Label { ForeColor = ThemeAccent, Font = new Font(Font.FontFamily, 10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter };
            grpTx.Controls.Add(lblPowerValue);

            // PreciseTrackBar statt TrackBar: die native Mausrad->SmallChange-Umrechnung war ungenau
            // (0.6dB statt 0.5dB/Tick live bestaetigt) - siehe PreciseTrackBar-Dokumentation.
            // WheelStep=1 = 0.1dB/Tick (Rohwert ist Zehntel-dB, siehe /10.0-Skalierung unten).
            tbPower = new PreciseTrackBar { Visible = false, WheelStep = 1, Left = txLeft, Top = 0, Width = txW, Height = RowHeight - 8, Minimum = -800, Maximum = 0, LargeChange = 10, TickStyle = TickStyle.None, Anchor = AnchorStyles.Top | AnchorStyles.Left };
            grpTx.Controls.Add(tbPower);
            tbPower.Value = -340;
            tbPower.ValueChanged += (s, e) =>
            {
                lblPowerValue.Text = FormatSliderValue(tbPower.Value, 10.0, "0.0", " dBm");
                ShowDrvLimit();
                // DRV [dBm] im Settings-Rahmen parallel nachziehen (ohne dessen eigenes Live-Senden auszuloesen)
                if (NudDrv != null)
                {
                    decimal drv = Math.Max(NudDrv.Minimum, Math.Min(NudDrv.Maximum, tbPower.Value / 10m));
                    if (NudDrv.Value != drv)
                    {
                        bool prev = _applyingDevicePower;
                        _applyingDevicePower = true;
                        try { NudDrv.Value = drv; }
                        finally { _applyingDevicePower = prev; }
                    }
                }
                if (_applyingDevicePower) return;
                _lastPowerUserChange = DateTime.UtcNow;
                Log.Information("Power-Regler geaendert: {Value}", tbPower.Value / 10.0);
                // Jede Wertaenderung (Ziehen, Klick auf die Schiene, Pfeiltasten, Rad, Profil/DRV) geht nach
                // kurzer Ruhe live als tx/gain raus - nicht nur bei MouseUp/KeyUp.
                _powerApplyDebounce.Stop();
                _powerApplyDebounce.Start();
            };
            // Live an den Pluto senden - aber erst bei Loslassen (MouseUp/KeyUp), nicht bei jedem
            // Zwischenwert waehrend des Ziehens (sonst Flut von Requests waehrend des Schiebens).
            tbPower.MouseUp += async (s, e) => await PublishPowerLiveAsync();
            tbPower.KeyUp += async (s, e) => await PublishPowerLiveAsync();
            // Mausrad aendert den Wert ohne MouseUp/KeyUp auszuloesen (keine Taste wird losgelassen) -
            // deshalb per kurzem Debounce-Timer: jeder weitere Scroll-Tick verschiebt das Senden, erst
            // 500ms nach dem letzten Tick geht der Request raus (sonst Flut beim schnellen Scrollen).
            _powerApplyDebounce.Tick += async (s, e) =>
            {
                _powerApplyDebounce.Stop();
                await PublishPowerLiveAsync();
            };
            ((PreciseTrackBar)tbPower).WheelStepped += (s, e) =>
            {
                _powerApplyDebounce.Stop();
                _powerApplyDebounce.Start();
            };
            lblPowerValue.Text = FormatSliderValue(tbPower.Value, 10.0, "0.0", " dBm");

            // Fine Tune [kHz] - direkt unter Power, gleiches Live-Prinzip (MQTT statt vollem Modulator-
            // Save): Bereich +-150kHz laut Pluto.md ("finefreqtune (Feinabstimmung +-150 kHz)").
            int fineTop = 146;   // unter den Graphen, ueber der PTT-Taste
            lblFineFreqTuneValue = new Label { Left = txLeft + txW - 70, Top = fineTop, Width = 70, Height = 18, ForeColor = ThemeAccent, Font = new Font(Font, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Top | AnchorStyles.Left };
            grpTx.Controls.Add(lblFineFreqTuneValue);
            var lblFineFreqTuneCaption = new Label { Text = "Fine Tune [kHz]", Left = txLeft, Top = fineTop, Width = lblFineFreqTuneValue.Left - txLeft - 8, Height = 18, ForeColor = ThemeText, Font = new Font(Font, FontStyle.Bold), Anchor = AnchorStyles.Top | AnchorStyles.Left };
            grpTx.Controls.Add(lblFineFreqTuneCaption);

            int fineSliderTop = lblFineFreqTuneCaption.Bottom + 2;
            // PreciseTrackBar statt TrackBar: die native Mausrad->SmallChange-Umrechnung war ungenau
            // (SmallChange=5 ergab live 6kHz/Tick statt 5) - siehe PreciseTrackBar-Dokumentation.
            tbFineFreqTune = new PreciseTrackBar { WideKnob = true, WheelStep = 5, Left = txLeft + (txW - txW * 85 / 100) / 2, Top = fineSliderTop, Width = txW * 85 / 100, Height = 26, Minimum = -50, Maximum = 50, LargeChange = 10, TickStyle = TickStyle.None, Anchor = AnchorStyles.Top | AnchorStyles.Left };
            grpTx.Controls.Add(tbFineFreqTune);
            tbFineFreqTune.Value = 0;
            tbFineFreqTune.ValueChanged += (s, e) => lblFineFreqTuneValue.Text = tbFineFreqTune.Value + " kHz";
            // Rechtsklick setzt zurueck auf 0 - schneller Reset ohne den Regler erst manuell
            // zurueckzuziehen. MouseDoubleClick war unzuverlaessig (TrackBar's native Drag-Erfassung
            // schluckt das oft), Rechtsklick-MouseUp kommt dagegen zuverlaessig durch.
            tbFineFreqTune.MouseUp += async (s, e) =>
            {
                if (e.Button == MouseButtons.Right) tbFineFreqTune.Value = 0;
                await PublishTunedFreqLiveAsync();
            };
            tbFineFreqTune.KeyUp += async (s, e) => await PublishTunedFreqLiveAsync();
            _fineTuneApplyDebounce.Tick += async (s, e) =>
            {
                _fineTuneApplyDebounce.Stop();
                await PublishTunedFreqLiveAsync();
            };
            ((PreciseTrackBar)tbFineFreqTune).WheelStepped += (s, e) =>
            {
                _fineTuneApplyDebounce.Stop();
                _fineTuneApplyDebounce.Start();
            };
            lblFineFreqTuneValue.Text = "0 kHz";

            BuildTransmitButtons(grpTx);

            FinishGroup(grpTx);

            var grpProfiles = NewGroupAt(panelProfile, "Profile", 10, grpEncoder.Bottom + 12, ProfileGroupWidth);

            // REM | Store Profile | Stop | Restart auf dem oberen Rahmen von "Profile", rechtsbuendig.
            btnRestartProfile = AddSettingsActionButton("Restart", grpProfiles.Right - ButtonMinWidth - 10, grpProfiles.Top - 7, ButtonMinWidth, BtnRestartProfile_Click);
            btnStopProfile = AddSettingsActionButton("Stop", btnRestartProfile.Left - ButtonMinWidth - 6, btnRestartProfile.Top, ButtonMinWidth, BtnStopProfile_Click);
            var btnStore = AddSettingsActionButton("Store Profile", btnStopProfile.Left - ButtonMinWidth - 6, btnStopProfile.Top, ButtonMinWidth, BtnSaveProfile_Click);

            // Save/DEF sitzen in "Settings" - Profil-Buttons ruecken direkt unter den Gruppentitel.
            // Rahmen-Abstand oben knapper (17 statt 28px). AutoSize statt fester Height=280: die feste
            // Hoehe war deutlich groesser als die tatsaechlichen 3 Button-Reihen brauchen und liess
            // "Profile" unten unnoetig viel Leerraum (siehe info\ProfileProfileFrame.png).
            var flow = _profileGrid = new ButtonGrid
            {
                Left = 10,
                Top = 20,
                Width = grpProfiles.ClientSize.Width - 20,
                Height = ProfileRows * 32,
                Columns = ProfileColumns,
                FixedRows = ProfileRows,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            flow.Moved += SaveProfileCells;
            grpProfiles.Controls.Add(flow);

            // die gespeicherte Button-Liste muss vor dem Aufbau geladen sein (LoadLocalSettings kommt erst spaeter im Konstruktor)
            _localSettings = _localSettingsManager.LoadSettings(_localSettings);
            BuildProfileButtons(ProfileButtonEncoder);   // Buttons des Encoders, Plaetze und Breite inklusive

            // Rahmen-Abstand unten knapper (12 statt 20px) - Buttons selbst unveraendert.
            grpProfiles.Height = Math.Max(flow.Bottom + 12, grpTx.Height - 20) - 5;   // 5 weniger, dafuer das Spektrum hoeher (#32)
            grpTx.Height = grpProfiles.Bottom - grpTx.Top;
            _pttBig.Height = grpTx.Height - 8 - _pttBig.Top;   // 5 px Abstand zum 3 px breiten roten Rahmen (rechts ebenso)
            top = grpProfiles.Bottom + 12;

            // "Reception Spectrum": Live-QO-100-WB-Spektrum (BATC/AMSAT-UK-Feed) + Kanal-Leiste (echte
            // "Freq-Channel"-Liste des Pluto-Controllers, siehe pluto_channels.txt) mit Belegungs-Ampel
            // je Kanal-Slot - Kollisionsvermeidung vor dem Senden, Klick setzt direkt die
            // Pluto-Sendefrequenz (Freq/Fine Tune auf Tab "Control"). Siehe PlutoSpectrum.cs.
            var grpSpectrum = _grpSpectrum = NewGroup(panelProfile, "Reception Spectrum", top);

            // 3 Anzeigebereiche fuer den zuletzt angeklickten Kanal - Schriftart "DS-Digital Italic"
            // (auf diesem Rechner installiert: ds-digi/-b/-i/-t.ttf unter der Familie "DS-Digital").
            // Faellt WinForms-intern lautlos auf eine Systemschrift zurueck, falls "DS-Digital" auf
            // einem anderen Rechner nicht installiert ist.
            var digitalFont = new Font("Segoe UI Semibold", 12f);   // wie die PTT-Taste
            int infoTop = 28;
            int infoWidth = (grpSpectrum.ClientSize.Width - 20 - 16) / 3;
            lblChannelInfo = new Label { Text = "Channel: -", Left = 10, Top = infoTop, Width = infoWidth, Height = 30, ForeColor = ThemeAccent, Font = digitalFont, TextAlign = ContentAlignment.MiddleLeft, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.Black };
            grpSpectrum.Controls.Add(lblChannelInfo);
            lblDownlinkInfo = new Label { Text = "Downlink: -", Left = lblChannelInfo.Right + 8, Top = infoTop, Width = infoWidth, Height = 30, ForeColor = ThemeAccent, Font = digitalFont, TextAlign = ContentAlignment.MiddleLeft, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.Black };
            grpSpectrum.Controls.Add(lblDownlinkInfo);
            lblUplinkInfo = new Label { Text = "Uplink: -", Left = lblDownlinkInfo.Right + 8, Top = infoTop, Width = infoWidth, Height = 30, ForeColor = ThemeAccent, Font = digitalFont, TextAlign = ContentAlignment.MiddleLeft, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.Black };
            grpSpectrum.Controls.Add(lblUplinkInfo);

            // 1px-Rahmen um picSpectrum als Verbindungs-Ampel (PlutoSpectrumWidget faerbt ihn gruen/rot) -
            // BorderStyle.FixedSingle liesse sich nicht umfaerben, daher stattdessen ein Panel, das 1px
            // groesser ist und dessen BackColor durch den 1px-Rand um die PictureBox durchscheint.
            pnlSpectrumFrame = new Panel { Left = 10, Top = lblChannelInfo.Bottom + 6, Width = grpSpectrum.ClientSize.Width - 20, Height = 267, BackColor = Color.FromArgb(90, 90, 90), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            grpSpectrum.Controls.Add(pnlSpectrumFrame);
            picSpectrum = new PictureBox { Left = 1, Top = 1, Width = pnlSpectrumFrame.Width - 2, Height = pnlSpectrumFrame.Height - 2, BackColor = Color.Black, BorderStyle = BorderStyle.None, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            pnlSpectrumFrame.Controls.Add(picSpectrum);
            grpSpectrum.Height = pnlSpectrumFrame.Bottom + 15;
            InitNotes(btnStore);   // "REM" links daneben, Textfeld ueber dem Spektrum
            _btnProfileReorga = AddReorgaButton(panelProfile, btnNotes, _profileGrid);
            ShrinkFrameButtons(btnRestartProfile, btnStopProfile, btnStore, btnNotes, _btnProfileReorga);
            _slowTip.SetToolTip(btnNotes, "Notes of the selected profile, shown instead of the spectrum.\nOrange: there is a note.");
            _slowTip.SetToolTip(btnStore, "Save the values of tab \"Settings\" in the selected profile.");
            _slowTip.SetToolTip(btnStopProfile, "Stop the running profile (ends the encoder).");
            _slowTip.SetToolTip(btnRestartProfile, "Restart the encoder with the values of tab \"Settings\",\nalso unsaved ones; the profile is not loaded again.");
            // "Settings": Status-Feld und "Compare" ruecken mit
            ShrinkFrameButtons(btnApplyStart, btnDefaultProfile, btnSaveProfile);
            _slowTip.SetToolTip(btnApplyStart, "Start the selected profile with the values shown here (restart it if it is running)\nand go to tab \"Profile\". Unsaved values are used, but not stored.");
            _slowTip.SetToolTip(btnSaveProfile, "Save the values shown here in the selected profile.");
            InitSettingsHints();
            _cmbStatus.Left = btnSaveProfile.Left - 4 - _cmbStatus.Width;
            _cmbStatus.Top = btnSaveProfile.Top + (btnSaveProfile.Height - _cmbStatus.Height) / 2;
            ShrinkFrameButtons(btnCompare);
            btnCompare.Left = _cmbStatus.Left - 4 - btnCompare.Width;
            grpProfiles.ContextMenuStrip = _profileGrid.ContextMenuStrip = ProfileGridMenu();

            // Fensterhoehe: endet direkt unter dem Rahmen von "Reception Spectrum". Erst bei Load ist das
            // Docking der Tab-Panels fertig, die Differenz also die echte Rahmen-/Tab-Hoehe.
            Load += (s, e) =>
            {
                int delta = grpSpectrum.Bottom + 10 - tabControlMain.DisplayRectangle.Height;   // gilt auch, wenn ein anderer Tab vorn ist
                int maxH = Math.Min(MaxWindowHeight, Screen.FromControl(this).WorkingArea.Height) - (Height - ClientSize.Height);
                ClientSize = new Size(ClientSize.Width, Math.Min(ClientSize.Height + delta, maxH));
            };

            string channelListPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "pluto_channels.txt");
            _spectrumWidget = new PlutoSpectrumWidget(picSpectrum, pnlSpectrumFrame, channelListPath, () => _localSettings.SpectrumFallbackUrl);
            _spectrumWidget.SetSource(_localSettings.SpectrumSource);
            _spectrumWidget.SourceModeChanged += mode =>
            {
                _localSettings.SpectrumSource = mode;
                _localSettingsManager.SaveSettings(_localSettings);
            };
            UpdateSpectrumMarker();
            CmbDatvSr.TextChanged += (s, e) => UpdateChannelInfo();
            _spectrumWidget.ChannelSelected += async sel =>
            {
                // Per DevTools am echten Geraet verifiziert (info/ModulatorSave.png): die Seite sendet
                // beim Waehlen eines "Freq-Channel"-Presets NICHT freq=0 ("0 = auto" war eine falsche
                // Annahme meinerseits), sondern befuellt Freq-Manual/Fine-Tune gleichzeitig mit dem
                // tatsaechlichen Frequenzwert des gewaehlten Kanals - deshalb hier immer die echte
                // Frequenz setzen, nicht nur bei Freihand-Klicks. cmbChannel muss trotzdem auf den
                // passenden ComboValue (bzw. "Custom" bei Freihand) stehen, sonst gewinnt beim Senden
                // ein alter Preset-Kanal gegen die hier gesetzte Freq.
                _channelChosenSr = CmbDatvSr.Text;   // ausdrueckliche Wahl fuer die aktuelle SR
                ApplyChannelSelectionToUi(sel);
                RememberChannel(sel);
                await ApplyModulatorAsync();
            };


            // Initiale ComboBox/NumericUpDown-Werte (frueher Form1.PerformStartupSetup()).
            Init_Paramaters();
        }

        /// <summary>Erklaerung an den Beschriftungen des Tabs "Settings" (nicht ueber den Feldern: dort steht der Parametername), nach 2 s.</summary>
        private void InitSettingsHints()
        {
            var hints = new System.Collections.Generic.Dictionary<string, string>
            {
                { "Stream Mode", "What is sent to the modulator; \"DVB-S2/TS\" (transport stream) is the normal case." },
                { "DATV Mode", "Modulation and code rate (FEC). A higher FEC (5/6) carries more data,\na lower one (1/2) is more robust. \"var.\" shows further modes." },
                { "DATV SR [KS]", "Symbol rate in kS/s: the bandwidth on the satellite and how much data fits." },
                { "Audio SR [Hz]", "Sample rate of the audio. \"Stereo\": two channels instead of one." },
                { "Audio BR [kbit/s]", "Bit rate of the audio; what audio takes is missing for the video. The codec is chosen to the right." },
                { "Video Size [Px]", "Size of the picture sent. A smaller picture needs less bit rate." },
                { "Rolloff", "Roll-off of the transmit filter: 0.15 takes less bandwidth than 0.20." },
                { "Video Rate Used", "Video bit rate in kbit/s: what the channel allows, behind it what is needed." },
                { "TS Rate Used", "Bit rate of the transport stream: what the channel carries, behind it what is needed\nand the share of null packets." },
                { "Short frame", "Short DVB-S2 frames instead of normal ones: less delay, slightly less data." },
                { "Pilots", "DVB-S2 pilot symbols: help the receiver with a weak signal, cost a little data." },
                { "Clipping", "Red: the device reports that the transmit signal clips (level too high)." },
                { "Underflow", "Red: the device reports that the modulator ran out of data." },
                { "DRV [dBm]", "Drive level (tx/gain of the device), 0 dB is its maximum." },
                { "GOP", "Frames from one key frame to the next, the time is shown behind the field.\nLonger saves bit rate, shorter lets a receiver start sooner." },
                { "VideoUsage [%]", "Share of the possible video bit rate given to the encoder.\nAbove 100 % makes sense only for encoders that stay below their target (VVC)." },
                { "FPS", "Frames per second." },
                { "PCR period [ms]", "How often the clock reference (PCR) is sent in the transport stream." },
                { "PAT period [ms]", "How often the program tables (PAT, PMT) are sent; a receiver needs them to start." },
                { "Audio Delay [ms]", "Delays the audio against the picture (lip sync)." },
                { "Quantification", "Quantizer value; only used if the command template (tab \"Command\") contains it." },
                { "Pixel format", "Colour sampling and bit depth of the encoder (HEVC)." },
            };
            _slowTip.SetToolTip(_dmaBar, "DMA: data transfer to the transmitter inside the device.");
            foreach (var label in new[] { CmbStreamMode.Parent, _cmbPixFmt.Parent }.SelectMany(g => g.Controls.OfType<Label>()))
                if (hints.TryGetValue(label.Text, out string hint)) _slowTip.SetToolTip(label, hint);
        }
    }
}
