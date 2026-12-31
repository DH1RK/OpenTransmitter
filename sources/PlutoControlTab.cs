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
    /// <summary>Aufbau des Tabs "Control": Station, Kalibrierung, Netzwerk.</summary>
    public partial class PlutoForm
    {
        // ------------------------------------------------------------------
        // Tab "Control": Modulator (Form1-Profil + Pluto-Zusatzfelder) + PTT/On-Air + Advanced
        // ------------------------------------------------------------------

        private void BuildControlTab()
        {
            int top = 10;

            // Alles Rechte rueckt um die Breite von "XO Freq. Correction" nach links (#32, fuer ein schmaleres Fenster).
            int shift;
            // Beschriftungen nur so breit wie die laengste (fett gesetzt), die Textfelder rutschen dadurch nach links.
            using (var boldFont = new Font(Font, FontStyle.Bold))
            {
                var labels = new List<string> { "Operator name", "Callsign", "Grid locator", "Provider Name", "Oscillator correction", "Modulator frequency", "Frequency deviation", "XO Freq. Correction", "TS source address" };
                labels.AddRange(NetworkFields.Select(f => f.label));
                labels.AddRange(new[] { "Ethernet: MAC", "USB: MAC", "DNS", "MQTT-Broker" });
                shift = TextRenderer.MeasureText("XO Freq. Correction", boldFont).Width;
                _labelWidthOverride = labels.Max(s => TextRenderer.MeasureText(s, boldFont).Width) + 12;
            }

            // Die Gruppe "Modulator" gibt es nicht mehr: beim Tezuka setzen die Controls im Tab "Profile" (Stream Mode,
            // DATV Mode, SR, Rolloff, Short frame, Pilots, FEC variable) die Werte direkt per MQTT. Die folgenden Controls
            // sind nur noch unsichtbare Backing-Felder (nicht in einem Container), damit BuildModulatorFieldsFromUi()/
            // ShowProfileFields()/ResolveManualChannel() unveraendert funktionieren.
            lblCurrentProfile = new Label();

            // Freq/Channel werden ausschliesslich vom Profilwechsel/Reception-Spectrum-Klick gesetzt
            // (PushToPluto()/ChannelSelected-Handler). Fine Tune ist ein Live-Regler unter "Power [dBm]" im Tab "Profile".
            txtFreq = new TextBox { Text = "0" };

            string channelListPathCtrl = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "pluto_channels.txt");
            var allChannels = PlutoChannelList.Load(channelListPathCtrl);
            cmbChannel = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDown, Font = ListFont() };
            cmbChannel.Items.AddRange(allChannels.Select(c => (object)c.ComboValue).ToArray());
            cmbChannel.Items.Add("Custom");

            cmbPilots = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbPilots.Items.AddRange(new object[] { "On", "Off" });
            cmbPilots.SelectedItem = "On";
            cmbFrame = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbFrame.Items.AddRange(new object[] { "LongFrame", "ShortFrame" });
            cmbFrame.SelectedItem = "LongFrame";
            cmbModRolloff = new FlexComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbModRolloff.Items.AddRange(new object[] { "0.20", "0.15" });
            cmbModRolloff.SelectedItem = "0.20";

            // Profile-Tab-Checkboxen "Short frame" / "Pilots" nachziehen.
            cmbFrame.SelectedIndexChanged += (s, e) => SyncModChecks();
            cmbPilots.SelectedIndexChanged += (s, e) => SyncModChecks();
            SyncModChecks();

            // "Configuration": lokale, rechnerspezifische Werte (NICHT auf dem Pluto gespeichert, siehe
            // PlutoLocalSettings) - Callsign/Provider Name/Frequenz-Korrektur. Bewusst von "Modulator"
            // getrennt. Callsign/ProvName: PushToPluto()/BuildModulatorFieldsFromUi() lesen _localSettings
            // (nicht die Textboxen live) - eine Aenderung wirkt sich erst nach "Save" aus, dann beim
            // naechsten Profil-/Apply-Klick. Frequency correction dagegen wirkt sofort live (wie Fine
            // Tune, siehe PublishTunedFreqLiveAsync()) - "Save" merkt sich hier nur den aktuellen Regler-
            // Stand als Startwert fuer den naechsten App-Start.
            // "Operator": Stationsdaten der Box (wie http://192.168.2.40/#operator), gelesen aus state/operator/*,
            // geschrieben per cmd/operator/* (der api_controller legt sie in den U-Boot-Variablen ab); die Aenderung
            // gilt live, auch beim Callsign.
            var grpOp = NewGroup(panelControl, "Operator", top);
            // 2. Spalte in allen zweispaltigen Gruppen: die Beschriftungen beginnen auf der Hoehe der Ueberschrift "Phase [°]"
            // in "Advanced" (zweite Spalte der Regler-Paare, siehe SliderPairGeometry).
            var pairGeo = SliderPairGeometry(grpOp);
            int col2 = pairGeo.x0 + pairGeo.cellW + pairGeo.gap - 10 - shift + 50;   // +50: gleicher Platz wie vor dem letzten Verschmaelern   // Versatz relativ zur linken Beschriftung (Left = 10)
            // Die rechte Spalte steht weiter rechts (#32): Beschriftungen um "move", ihre Felder etwas weniger, weil die
            // Beschriftungen dort knapper sind als links. Nach dem Aufbau einer Gruppe, vor FinishGroup.
            void MoveRight(GroupBox g)
            {
                const int move = 30, captions = 7;   // Beschriftungen und CheckBoxen stehen noch "captions" weiter rechts als die Felder
                int trim = Math.Max(0, _labelWidthOverride - shift - 6), limit = g.ClientSize.Width - 12;
                foreach (Control c in g.Controls)
                {
                    if (c.Left < col2 || c == lblFreqCorrectionValue) continue;   // die ppm-Anzeige gehoert zum Regler
                    bool caption = c.Left < col2 + 20;   // Beschriftung oder CheckBox
                    c.Left += caption ? move + captions : move - trim;
                    if (caption && c is Label) c.Width = TextRenderer.MeasureText(c.Text, c.Font).Width;   // einzeilig, Hoehe bleibt
                    if (!(c is CheckBox) && !(c is Label && c.AutoSize) && c.Right > limit) c.Width = limit - c.Left;
                }
            }
            // Zwei Spalten: links Callsign / Grid locator, rechts Operator name / Provider Name.
            int opRow = NextRowTop(grpOp);
            txtOpCall = AddTextRow(grpOp, "Callsign", true, opRow, 0);
            txtOpName = AddTextRow(grpOp, "Operator name", true, opRow, col2);
            opRow = NextRowTop(grpOp);
            txtOpLocator = AddTextRow(grpOp, "Grid locator", true, opRow, 0);
            txtProvName = AddTextRow(grpOp, "Provider Name", true, opRow, col2);
            // Provider Name ist nur lokal (PlutoLocalSettings): beim Verlassen des Feldes speichern.
            txtProvName.Leave += (s, e) => SaveLocalSettings();
            btnOpSave = AddFrameButton(panelControl, grpOp, "Save");
            ShrinkFrameButtons(btnOpSave);
            btnOpSave.Enabled = false;
            LightWhenEnabled(btnOpSave);
            btnOpSave.Click += async (s, e) => { FlashButtonActive((Button)s); await SaveOperatorAsync(); };
            txtOpName.TextChanged += (s, e) => UpdateOperatorDirty();
            txtOpLocator.TextChanged += (s, e) => UpdateOperatorDirty();
            txtOpCall.TextChanged += (s, e) =>
            {
                // "/" ist der MQTT-Topic-Trenner und im Callsign nicht erlaubt
                if (txtOpCall.Text.Contains("/"))
                {
                    int sel = txtOpCall.SelectionStart;
                    txtOpCall.Text = txtOpCall.Text.Replace("/", "");
                    txtOpCall.SelectionStart = Math.Min(sel, txtOpCall.Text.Length);
                }
                UpdateOperatorDirty();
            };
            MoveRight(grpOp);
            FinishGroup(grpOp);
            top = grpOp.Bottom + 12;

            var grpConfig = NewGroup(panelControl, "Calibration", top);

            // Referenzoszillator (TCXO) DIESER Box in ppm: der Regler setzt live main/freq_correction (Frequenz des
            // Oszillators in Hz = 40 MHz + ppm * 40, wie die Calibrate-Seite des Tezuka-Dashboards), die Box meldet den
            // Stand als state/system/xo_correction zurueck (Hz -> ppm). Aufloesung 0.1 ppm (Reglerwert = ppm * 10).
            // Der Regler nimmt nur die linke Spalte ein, rechts daneben steht die Frequenzabweichung.
            int xoSliderRow = NextRowTop(grpConfig);
            (tbFreqCorrection, lblFreqCorrectionValue) = AddSliderRow(grpConfig, "Oscillator correction", -2000, 2000, wheelStep: 1, rightEdge: 10 + col2 - 8 + 30);   // bis an die rechte Spalte
            tbFreqCorrection.BlueWhenDisabled = true;   // am PlutoDVB2 nur Anzeige
            tbFreqCorrection.SmallChange = 1;   // 0.1 ppm (Pfeiltasten, Mausrad)
            tbFreqCorrection.ValueChanged += (s, e) =>
            {
                lblFreqCorrectionValue.Text = FormatPpm(tbFreqCorrection.Value);
                UpdateXoDeviation();
                if (_applyingDevicePpm) return;
                _lastPpmUserChange = DateTime.UtcNow;
                _ppmApplyDebounce.Stop();
                _ppmApplyDebounce.Start();
            };
            _ppmApplyDebounce.Tick += async (s, e) =>
            {
                _ppmApplyDebounce.Stop();
                long hz = (long)Math.Round(XoBaseHz + tbFreqCorrection.Value / 10.0 * XoBaseHz / 1e6);
                await TezukaMqtt.SetGlobalAsync("main/freq_correction", hz.ToString(CultureInfo.InvariantCulture));
            };
            // Rechtsklick setzt zurueck auf 0 ppm.
            tbFreqCorrection.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) tbFreqCorrection.Value = 0; };
            lblFreqCorrectionValue.Text = FormatPpm(tbFreqCorrection.Value);

            // Was die Korrektur bei der zuletzt eingestellten Sendefrequenz (state/tx/frequency) in Hz ausmacht: f * ppm / 1e6.
            // Frequenzabweichung rechts neben dem Regler (zur Reglermitte versetzt: Regler ist hoeher als ein Textfeld), darunter links die Modulator-Frequenz.
            txtXoDeviation = AddReadOnlyRow(grpConfig, "Frequency deviation", xoSliderRow + 9, col2);
            int xoFreqRow = NextRowTop(grpConfig);
            txtXoFreq = AddReadOnlyRow(grpConfig, "Modulator frequency", xoFreqRow, 0);
            // Oszillator-Frequenz nach der Korrektur (nominal 40 MHz) und in Klammern die Differenz dazu - wie state/system/xo_correction.
            txtXoCorr = AddReadOnlyRow(grpConfig, "XO Freq. Correction", xoFreqRow, col2);
            UpdateXoDeviation();

            // Save: schreibt den eingestellten Oszillator-Wert (Hz, z.B. 40000080) dauerhaft in die Umgebungsvariable xo_correction
            // (cmd/system/setenv/xo_correction); der Regler wirkt sonst nur bis zum Neustart der Box.
            var btnXoSave = AddFrameButton(panelControl, grpConfig, "Save");
            ShrinkFrameButtons(btnXoSave);
            btnXoSave.Click += async (s, e) =>
            {
                FlashButtonActive((Button)s);
                string hz = ((long)Math.Round(XoBaseHz + tbFreqCorrection.Value / 10.0 * XoBaseHz / 1e6)).ToString(CultureInfo.InvariantCulture);
                await TezukaMqtt.SetGlobalAsync("system/setenv/xo_correction", hz);
                Log.Information("xo_correction = {Hz} gespeichert", hz);
            };

            MoveRight(grpConfig);
            FinishGroup(grpConfig);
            top = grpConfig.Bottom + 12;
            _grpCalibration = grpConfig;
            _btnXoSave = btnXoSave;

            // "Status" (ON AIR/PTT) und "Power [dBm]" sitzen jetzt in der Gruppe "Pluto TX" auf dem
            // Tab "Profile" - das ist die Hauptmaske nach dem Start der Programme.
            // "Network": Netzwerk-Einstellungen der Box. Die Originalwerte sind U-Boot-Umgebungsvariablen (S40network liest sie
            // beim Start per fw_printenv); die Box meldet sie als state/system/env/<name>, geschrieben wird per
            // cmd/system/setenv/<name> (fw_setenv). Eine Aenderung gilt erst nach einem Neustart der Box.
            var grpNetwork = NewGroup(panelControl, "Network", top);
            // Zwei Spalten, je Zeile links Hostname/Ethernet/WLAN und rechts USB bzw. DNS/Broker:
            //   Hostname
            //   Ethernet: IP-Adresse | USB: IP-Adresse       Ethernet: Netmask | USB: Host-IP (PC)
            //   Ethernet: Gateway    | USB: Netmask          Ethernet: MAC     | USB: MAC
            //   WLAN: SSID           | DNS                   WLAN: Passwort    | MQTT-Broker (+LED)
            //   WLAN: IP-Adresse
            // Eingabefelder sind die U-Boot-Variablen (state/system/env/*), MAC/DNS/Broker der Ist-Zustand wie auf
            // http://192.168.2.40/#network (state/net/*), nur zur Anzeige.
            void EnvCell(string env, int rowTop, int xOffset)
            {
                string label = NetworkFields.First(f => f.env == env).label;
                var box = AddTextRow(grpNetwork, label, true, rowTop, xOffset);
                if (env == "pwd_wlan") box.UseSystemPasswordChar = true;
                if (env == "ipaddr_eth") _netTip.SetToolTip(box, "empty = DHCP");
                box.TextChanged += (s, e) => UpdateNetworkDirty();
                _netBoxes[env] = box;
                _netSynced[env] = "";
            }
            void InfoCell(string key, string label, int rowTop, int xOffset) { _netInfoBoxes[key] = AddReadOnlyRow(grpNetwork, label, rowTop, xOffset); }

            int hostRow = NextRowTop(grpNetwork);
            EnvCell("hostname", hostRow, 0);

            // TS source address (dt/pluto/<call>/tx/dvbs2/tssourceaddress): UDP-Adresse, an der der Modulator den Transportstrom
            // erwartet. Anders als die U-Boot-Variablen gilt sie live; gesendet wird bei Enter oder beim Verlassen des Feldes.
            txtTsAddr = AddTextRow(grpNetwork, "TS source address", true, hostRow, col2);
            txtTsAddr.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _ = SendTsSourceAddressAsync(); } };
            txtTsAddr.Leave += (s, e) => _ = SendTsSourceAddressAsync();

            int rowN = NextRowTop(grpNetwork);
            EnvCell("ipaddr_eth", rowN, 0); EnvCell("ipaddr", rowN, col2);
            rowN = NextRowTop(grpNetwork);
            EnvCell("netmask_eth", rowN, 0); EnvCell("ipaddr_host", rowN, col2);
            rowN = NextRowTop(grpNetwork);
            EnvCell("gateway_eth", rowN, 0); EnvCell("netmask", rowN, col2);
            rowN = NextRowTop(grpNetwork);
            InfoCell("eth0/mac", "Ethernet: MAC", rowN, 0); InfoCell("usb0/mac", "USB: MAC", rowN, col2);

            rowN = NextRowTop(grpNetwork);
            EnvCell("ssid_wlan", rowN, 0); InfoCell("dns", "DNS", rowN, col2);
            rowN = NextRowTop(grpNetwork);
            EnvCell("pwd_wlan", rowN, 0); InfoCell("mqtt", "MQTT-Broker", rowN, col2);
            EnvCell("ipaddr_wlan", NextRowTop(grpNetwork), 0);
            // LED rechts neben dem Broker-Feld: gruen = verbunden (und Callsign bekannt), rot = nicht verbunden.
            var mqttBox = _netInfoBoxes["mqtt"];
            ledMqtt = new Panel { Left = mqttBox.Right + 8, Top = mqttBox.Top + (mqttBox.Height - 12) / 2, Width = 12, Height = 12, BackColor = grpNetwork.BackColor };
            ledMqtt.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(TezukaMqtt.IsReady ? ThemeSuccess : ThemeDanger))
                    e.Graphics.FillEllipse(brush, 0, 0, ledMqtt.Width - 1, ledMqtt.Height - 1);
                using (var pen = new Pen(ThemeFrame))
                    e.Graphics.DrawEllipse(pen, 0, 0, ledMqtt.Width - 1, ledMqtt.Height - 1);
            };
            grpNetwork.Controls.Add(ledMqtt);
            UpdateNetworkInfo();

            btnNetApply = AddFrameButton(panelControl, grpNetwork, "Apply \u26A0");
            ShrinkFrameButtons(btnNetApply);
            btnNetApply.Enabled = false;
            LightWhenEnabled(btnNetApply);
            btnNetApply.Click += async (s, e) => await SaveNetworkAsync();
            MoveRight(grpNetwork);
            // die LED an den rechten Rand, der Broker reicht bis davor
            ledMqtt.Left = grpNetwork.ClientSize.Width - 18;
            mqttBox.Width = ledMqtt.Left - 2 - mqttBox.Left;
            FinishGroup(grpNetwork);
            top = grpNetwork.Bottom + 12;
            // Zielgeraete (Tezuka / LibreSDR / PlutoSky ...): Auswahl schaltet MQTT-Broker, Weboberflaeche und
            // TS-Ziel um. Gespeichert in PlutoLocalSettings.Devices.
            var grpDev = NewGroup(panelControl, "Device", top);
            // zweispaltig wie "Network"; die Auswahllisten nutzen ihre Spalte ganz
            int leftRight = col2 + 2;
            int devRow = NextRowTop(grpDev);
            _cmbDevice = AddComboRow(grpDev, "Device", new string[0], null, devRow, 0, leftRight);
            _cmbDevice.Width = col2 + 32 - _cmbDevice.Left;   // bis kurz vor die rechte Spalte
            txtDeviceName = AddTextRow(grpDev, "Name", true, devRow, col2);
            devRow = NextRowTop(grpDev);
            txtMqttHost = AddTextRow(grpDev, "MQTT Host", true, devRow, 0);
            txtMqttPort = AddTextRow(grpDev, "MQTT Port", true, devRow, col2);
            txtPlutoIp = AddTextRow(grpDev, "Tezuka Input IP", true);
            _chkRxOnly = new FlexCheckBox { Text = "RX only (nothing is sent to it)", Left = col2 + 13, Top = txtPlutoIp.Top + 2, AutoSize = true };
            _chkRxOnly.CheckedChanged += (s, e) => OnRxOnlyChanged();
            grpDev.Controls.Add(_chkRxOnly);
            _chkStationControl = new FlexCheckBox { Text = "StationControl (MOX follows TX)", Left = 13, Top = NextRowTop(grpDev) + 2, AutoSize = true };
            _chkStationControl.CheckedChanged += (s, e) => OnStationControlChanged();
            grpDev.Controls.Add(_chkStationControl);
            _netTip.SetToolTip(_chkStationControl, "Only for the StationControl program; without it this option has no effect");
            BuildDjConsoleRow(grpDev, col2 + 13, _chkStationControl.Top);
            BuildDrvDeltaRows(grpDev);
            _cmbDevice.SelectedIndexChanged += (s, e) => OnDeviceSelected();
            // das Mausrad verstellt das Geraet nicht (nur in der geoeffneten Liste)
            _cmbDevice.MouseWheel += (s, e) => { if (!_cmbDevice.DroppedDown && e is HandledMouseEventArgs wheel) wheel.Handled = true; };
            txtDeviceName.Leave += (s, e) => OnDeviceFieldsChanged();
            txtMqttHost.Leave += (s, e) => OnDeviceFieldsChanged();
            txtMqttPort.Leave += (s, e) => OnDeviceFieldsChanged();
            txtPlutoIp.Leave += (s, e) => OnDeviceFieldsChanged();
            int devBtnY = grpDev.Top - 7;
            var btnDevDelete = AddSettingsActionButton("Delete", grpDev.Right - ButtonMinWidth - 10, devBtnY, ButtonMinWidth, (s, e) => DeleteDevice(), panelControl);
            var btnDevNew = AddSettingsActionButton("New", btnDevDelete.Left - ButtonMinWidth - 6, devBtnY, ButtonMinWidth, (s, e) => NewDevice(), panelControl);
            var btnDevScan = AddSettingsActionButton("Scan", btnDevNew.Left - ButtonMinWidth - 6, devBtnY, ButtonMinWidth, (s, e) => ScanDevices((Button)s), panelControl);
            new ToolTip().SetToolTip(btnDevScan, "Search the local network for Pluto, LibreSDR, PlutoSky ... and add them to the list");
            _btnSetDrvDelta = AddSettingsActionButton("Set as global delta", btnDevScan.Left - ButtonMinWidth - 6, devBtnY, ButtonMinWidth, BtnSetDrvDelta_Click, panelControl);
            _netTip.SetToolTip(_btnSetDrvDelta, "Takes the power set now, compared with the current profile, as DRV delta of this device");
            _btnSetDrvDelta.Enabled = false;   // erst mit gewaehltem Profil
            LightWhenEnabled(_btnSetDrvDelta);
            ShrinkFrameButtons(btnDevDelete, btnDevNew, btnDevScan, _btnSetDrvDelta);
            MoveRight(grpDev);
            FinishGroup(grpDev);
            top = grpDev.Bottom + 12;

            // Eingabegeraete (DirectShow) und UDP-Ziele von ffmpeg: wirken beim naechsten ffmpeg-Start,
            // werden sofort lokal gespeichert (PlutoLocalSettings), nicht in den Profilen.
            var grpFf = NewGroup(panelControl, "FFMPEG settings", top);
            int ffRow = NextRowTop(grpFf);
            _cmbVideoDev = AddComboRow(grpFf, "Video device", new string[0], null, ffRow, 0, leftRight);
            _cmbVideoDev.Width = (int)((leftRight + shift - 70 - _cmbVideoDev.Left) * 0.6);   // 60 % der bisherigen Breite
            _cmbAudioDev = AddComboRow(grpFf, "Audio device", new string[0], null, NextRowTop(grpFf), 0, leftRight);
            _cmbAudioDev.Width = 268;   // eigene Zeile: die Kanaele haben lange Namen
            _cmbVideoDev.SelectedIndexChanged += (s, e) => OnInputDeviceChanged();
            _cmbAudioDev.SelectedIndexChanged += (s, e) => OnInputDeviceChanged();
            ffRow = NextRowTop(grpFf);
            txtLocalIp = AddTextRow(grpFf, "Local IP", true, ffRow, 0);
            txtLocalIp.Leave += (s, e) => OnFfmpegTargetChanged();
            txtReceiverIp = AddTextRow(grpFf, "Receiver IP", true, ffRow, col2);   // Ziel der Player-Buttons ohne LOC
            txtReceiverIp.Leave += (s, e) => OnFfmpegTargetChanged();
            var nudCoresFree = AddNumRow(grpFf, "CPU cores kept free", 0, Math.Max(0, PhysicalCores - 1), _localSettings?.CoresFree ?? 2, 0);
            UseExactWheelStep(nudCoresFree);
            var lblThreads = new Label { Left = nudCoresFree.Right + 8, Top = nudCoresFree.Top + 3, Width = 320, Height = RowHeight - 6, TextAlign = ContentAlignment.MiddleLeft, ForeColor = ThemeMuted };   // Zeile wie MakeLabel
            grpFf.Controls.Add(lblThreads);
            void ShowThreads() => lblThreads.Text = "software encoders use " + FFMPEG_ThreadCount + " of " + PhysicalCores + " cores";
            nudCoresFree.ValueChanged += (s, e) =>
            {
                _localSettings.CoresFree = (int)nudCoresFree.Value;
                _localSettingsManager.SaveSettings(_localSettings);
                ShowThreads();
            };
            ShowThreads();
            MoveRight(grpFf);
            FinishGroup(grpFf);
            top = grpFf.Bottom + 12;

            // Ports auf diesem PC; wirken beim naechsten Start von Encoder bzw. vMix.
            var grpPorts = NewGroup(panelControl, "Local ports", top);
            int portRow = NextRowTop(grpPorts);
            txtEitPort = AddTextRow(grpPorts, "EIT relay", true, portRow, 0);
            txtVMixPort = AddTextRow(grpPorts, "vMix API", true, portRow, col2);
            txtTspPort = AddTextRow(grpPorts, "AV1 tsp");   // ganze Breite: dahinter der Programmpfad
            foreach (var box in new[] { txtEitPort, txtTspPort, txtVMixPort }) box.Leave += (s, e) => OnPortsChanged();
            // rechts neben dem tsp-Port: das Programm selbst
            MoveRight(grpPorts);
            int tspRight = txtVMixPort.Right;   // Pfad und "Spectrum fallback" enden wie das Feld "vMix API"
            txtTspPort.Width = 70;
            txtTspPath = new TextBox
            {
                Left = txtTspPort.Right + 8, Top = txtTspPort.Top, Width = tspRight - txtTspPort.Right - 8 - ButtonMinWidth - 6,
                Font = txtTspPort.Font, BackColor = txtTspPort.BackColor, ForeColor = txtTspPort.ForeColor, BorderStyle = txtTspPort.BorderStyle,
            };
            txtTspPath.Leave += (s, e) => SetTspPath(txtTspPath.Text);
            grpPorts.Controls.Add(txtTspPath);
            ShrinkButton(AddSettingsActionButton("...", tspRight - ButtonMinWidth, txtTspPort.Top - 2, ButtonMinWidth, (s, e) => BrowseTsp(), grpPorts));
            txtSpectrumFallback = AddTextRow(grpPorts, "Spectrum fallback");
            _netTip.SetToolTip(txtSpectrumFallback, "Spectrum used while the BATC server delivers nothing, empty: none.\nOpenReceiver with a WB SDR on this PC: ws://127.0.0.1:8096/wb/fft");
            txtSpectrumFallback.Leave += (s, e) =>
            {
                _localSettings.SpectrumFallbackUrl = txtSpectrumFallback.Text.Trim();
                _localSettingsManager.SaveSettings(_localSettings);
            };
            txtSpectrumFallback.Width = tspRight - txtSpectrumFallback.Left;
            FinishGroup(grpPorts);
            _labelWidthOverride = 0;
            WatchReadOnly(panelControl);
        }

        /// <summary>Schreibgeschuetzte Felder ohne Rahmen und Feldhintergrund zeigen (reiner Text), damit man sie von den
        /// Eingabefeldern unterscheidet. Folgt ReadOnly, weil SetUnsupported() Felder zur Laufzeit sperrt.</summary>
        private static void WatchReadOnly(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                if (control is TextBox box)
                {
                    box.ReadOnlyChanged += (s, e) => ShowReadOnly(box);
                    ShowReadOnly(box);
                }
                else WatchReadOnly(control);
            }
        }

        private static void ShowReadOnly(TextBox box)
        {
            if (box.ReadOnly == (box.BorderStyle == BorderStyle.None)) return;
            var color = box.ForeColor;
            box.BorderStyle = box.ReadOnly ? BorderStyle.None : BorderStyle.FixedSingle;
            box.BackColor = box.ReadOnly ? box.Parent.BackColor : DarkTheme.Input;
            box.ForeColor = color;
            // ohne Rahmen sitzt der Text weiter oben links: auf der Stelle halten
            int shift = box.ReadOnly ? 1 : -1;
            box.Left += shift;
            box.Top += 2 * shift;
        }

        private async Task PublishStreamModeLiveAsync()
        {
            GuardSettingsFromDevice();
            int i = CmbStreamMode.SelectedIndex;
            if (i < 0) return;
            _currentMode = StreamModeValues[i] == "dvbs" ? "DVBS" : "DVBS2";
            await TezukaMqtt.SetAsync("tx/stream/mode", StreamModeValues[i]);
        }

        /// <summary>PlutoDVB2 kennt nur das Rufzeichen: cmd/pluto/call -> mqtt_setcall.sh speichert es (fw_setenv) und startet
        /// die Box neu. Name und Locator gibt es dort nicht.</summary>
        private async Task SaveCallPlainDvb2Async(string call)
        {
            // Das Skript reicht den Wert ungeschuetzt an die Shell weiter, und er wird Teil des Topics: nur Buchstaben und Ziffern.
            if (!System.Text.RegularExpressions.Regex.IsMatch(call, "^[A-Z0-9]{3,10}$"))
            {
                MessageBox.Show(this, "PlutoDVB2 needs a callsign of 3 to 10 letters and digits.", "Operator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (call == TezukaMqtt.Call) return;
            if (MessageBox.Show(this, "Set callsign " + call + "?\n\nThe device reboots. Name and locator are not supported by this firmware.",
                    "Operator", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            await TezukaMqtt.SetAsync("tx/mute", "1");
            if (!await TezukaMqtt.SetGlobalAsync("pluto/call", call))
            {
                MessageBox.Show(this, "The callsign could not be sent (see log).", "Operator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _opCallSynced = call;
            UpdateOperatorDirty();
        }

        private static int _physicalCores;

        /// <summary>Echte Kerne (nicht die logischen mit Hyper-Threading).</summary>
        private static int PhysicalCores
        {
            get
            {
                if (_physicalCores > 0) return _physicalCores;
                try
                {
                    using (var search = new System.Management.ManagementObjectSearcher("SELECT NumberOfCores FROM Win32_Processor"))
                        foreach (var cpu in search.Get())
                            _physicalCores += Convert.ToInt32(cpu["NumberOfCores"]);
                }
                catch (Exception ex) { Log.Warning(ex, "Anzahl der Prozessorkerne nicht lesbar"); }
                if (_physicalCores <= 0) _physicalCores = Math.Max(1, Environment.ProcessorCount / 2);
                return _physicalCores;
            }
        }

        // ---- Geraet ohne die Tezuka-Funktionen (PlutoDVB2): alles ausgrauen, was dort nicht gesetzt werden kann ----

        private GroupBox _grpCalibration;
        private Button _btnXoSave;
        private bool _plainDvb2Ui;
        private readonly System.Collections.Generic.Dictionary<Control, Tuple<bool, bool, Color>> _supportedState =
            new System.Collections.Generic.Dictionary<Control, Tuple<bool, bool, Color>>();

        /// <summary>Vom Sekundentakt aufgerufen, sobald die Box erreichbar ist.</summary>
        private void UpdateDeviceCapabilities()
        {
            bool plain = TezukaMqtt.IsPlainDvb2;
            if (plain != _plainDvb2Ui)
            {
                _plainDvb2Ui = plain;
                foreach (var box in new Control[] { txtOpName, txtOpLocator }) SetUnsupported(box, plain);
                foreach (var box in _netBoxes.Values) SetUnsupported(box, plain);
                SetUnsupported(tbFreqCorrection, plain);
                SetUnsupported(_btnXoSave, plain);
                if (plain)
                {
                    // Name und Locator kennt die Box nicht: die zuletzt von einem Tezuka gemeldeten zeigen (sie gehen als STA_ in den Stream)
                    txtOpName.Text = _opNameSynced = _localSettings.LastOperatorName ?? "";
                    txtOpLocator.Text = _opLocatorSynced = _localSettings.LastLocator ?? "";
                    _plainReadHost = null;   // Netzwerk und Kalibrierung neu lesen (PlutoPlainDvb2.cs)
                    _txClipping = _txUnderflow = false;
                    _txDma = 0;
                }
                else
                {
                    UpdateNetworkDirty();
                    lblFreqCorrectionValue.Text = FormatPpm(tbFreqCorrection.Value);
                    UpdateXoDeviation();
                }
                _ledClipping?.Invalidate();
                _ledUnderflow?.Invalidate();
                _dmaBar?.Invalidate();
                UpdateOperatorDirty();
            }
            // Rufzeichen: die Box traegt es in den Topics ("nocall" = keines)
            if (plain) ApplyOperatorField(txtOpCall, ref _opCallSynced, TezukaMqtt.Call == "nocall" ? "" : TezukaMqtt.Call);
            if (plain) PollPlainDvb2Settings();
        }

        /// <summary>Feld samt Beschriftung ausgrauen bzw. wiederherstellen. Textfelder werden nur gesperrt und abgedunkelt,
        /// ein deaktiviertes Textfeld waere im dunklen Rahmen hell.</summary>
        private void SetUnsupported(Control control, bool unsupported)
        {
            if (unsupported)
            {
                var text = control as TextBox;
                if (!_supportedState.ContainsKey(control))
                    _supportedState[control] = Tuple.Create(control.Enabled, text != null && text.ReadOnly, control.ForeColor);
                if (text != null) { text.ReadOnly = true; text.ForeColor = ThemeMuted; }
                else if (control is Label) control.ForeColor = ThemeMuted;
                else control.Enabled = false;
            }
            else if (_supportedState.TryGetValue(control, out var old))
            {
                var text = control as TextBox;
                if (text != null) text.ReadOnly = old.Item2;
                else if (!(control is Label)) control.Enabled = old.Item1;
                control.ForeColor = old.Item3;
                _supportedState.Remove(control);
            }
            // Beschriftung links neben dem Feld
            if (control is TextBox && control.Parent != null)
            {
                var label = control.Parent.Controls.OfType<Label>()
                    .Where(l => Math.Abs(l.Top + l.Height / 2 - (control.Top + control.Height / 2)) <= 6 && l.Left < control.Left)
                    .OrderByDescending(l => l.Left).FirstOrDefault();
                if (label != null) SetUnsupported(label, unsupported);
            }
        }

        // Operator (state/operator/*): zuletzt von der Box gemeldete Werte; ein Feld, das der Nutzer noch nicht angefasst
        // hat (Text == gemeldeter Wert), folgt der Box, ein bearbeitetes bleibt stehen.
        private TextBox txtOpName, txtOpCall, txtOpLocator;
        private Button btnOpSave;
        private string _opNameSynced = "", _opCallSynced = "", _opLocatorSynced = "";

        private void ApplyOperatorField(TextBox box, ref string synced, string value)
        {
            if (box == null) return;
            if (box.Text == synced) box.Text = value;
            synced = value;
            UpdateOperatorDirty();
        }

        private void UpdateOperatorDirty()
        {
            if (btnOpSave == null) return;
            btnOpSave.Enabled = txtOpName.Text != _opNameSynced || txtOpCall.Text != _opCallSynced || txtOpLocator.Text != _opLocatorSynced;
        }

        private async Task SaveOperatorAsync()
        {
            string call = txtOpCall.Text.Trim().ToUpperInvariant();
            txtOpCall.Text = call;
            if (TezukaMqtt.IsPlainDvb2) { await SaveCallPlainDvb2Async(call); return; }
            bool ok = true;
            if (txtOpName.Text != _opNameSynced) ok &= await TezukaMqtt.SetGlobalAsync("operator/name", txtOpName.Text);
            if (call != _opCallSynced) ok &= await TezukaMqtt.SetGlobalAsync("operator/callsign", call);
            if (txtOpLocator.Text != _opLocatorSynced) ok &= await TezukaMqtt.SetGlobalAsync("operator/locator", txtOpLocator.Text);
            if (!ok)
                MessageBox.Show(this, "The operator data could not be sent (see log).", "Operator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Network (state/system/env/<name>): U-Boot-Variablen, die S40network der Box beim Start liest.
        private static readonly (string env, string label)[] NetworkFields =
        {
            ("hostname", "Hostname"),
            ("ipaddr", "USB: IP address"),
            ("ipaddr_host", "USB: Host-IP (PC)"),
            ("netmask", "USB: Netmask"),
            ("ipaddr_eth", "Ethernet: IP address"),   // leer = DHCP (Tooltip am Feld)
            ("netmask_eth", "Ethernet: Netmask"),
            ("gateway_eth", "Ethernet: Gateway"),
            ("ssid_wlan", "WLAN: SSID"),
            ("pwd_wlan", "WLAN: Password"),
            ("ipaddr_wlan", "WLAN: IP address"),
        };
        private readonly Dictionary<string, TextBox> _netBoxes = new Dictionary<string, TextBox>();
        private readonly Dictionary<string, string> _netSynced = new Dictionary<string, string>();
        private Button btnNetApply;

        // Ist-Zustand aus state/net/* (angezeigt werden "<iface>/mac" und "dns"; IP/Netmask/Gateway stehen schon in den Eingabefeldern)
        private readonly Dictionary<string, TextBox> _netInfoBoxes = new Dictionary<string, TextBox>();
        private readonly Dictionary<string, string> _netInfo = new Dictionary<string, string>();

        private Panel ledMqtt;
        private bool _ledMqttReady;
        private readonly ToolTip _netTip = new ToolTip();

        private TextBox AddReadOnlyRow(GroupBox g, string label, int? rowTop = null, int xOffset = 0)
        {
            var box = AddTextRow(g, label, true, rowTop, xOffset);
            box.ReadOnly = true;
            return box;
        }

        private string NetInfo(string key) { return _netInfo.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) ? v : "-"; }

        private void UpdateNetworkInfo()
        {
            if (_netInfoBoxes.Count == 0) return;
            _netInfoBoxes["eth0/mac"].Text = NetInfo("eth0/mac");
            _netInfoBoxes["usb0/mac"].Text = NetInfo("usb0/mac");
            _netInfoBoxes["dns"].Text = NetInfo("dns");
            _netInfoBoxes["mqtt"].Text = TezukaMqtt.Host + ":" + TezukaMqtt.Port;
            _netTip.SetToolTip(_netInfoBoxes["mqtt"], TezukaMqtt.IsReady ? "connected, callsign " + TezukaMqtt.Call : "not connected");
            if (_ledMqttReady != TezukaMqtt.IsReady) { _ledMqttReady = TezukaMqtt.IsReady; ledMqtt?.Invalidate(); }
        }

        private TextBox txtTsAddr;
        private string _tsAddrSynced = "";

        private async Task SendTsSourceAddressAsync()
        {
            string v = txtTsAddr.Text.Trim();
            if (v == _tsAddrSynced) return;
            // nur eine gueltige UDP-Adresse "host:port" senden (wie das Tezuka-Dashboard)
            if (!System.Text.RegularExpressions.Regex.IsMatch(v, @"^[A-Za-z0-9.\-]+:\d{1,5}$")) return;
            await TezukaMqtt.SetAsync("tx/dvbs2/tssourceaddress", v);
        }

        private void ApplyNetworkField(string env, string value)
        {
            if (!_netBoxes.TryGetValue(env, out var box)) return;
            if (box.Text == _netSynced[env]) box.Text = value;   // nur nachfuehren, wenn der Nutzer das Feld nicht angefasst hat
            _netSynced[env] = value;
            UpdateNetworkDirty();
        }

        private void UpdateNetworkDirty()
        {
            if (btnNetApply == null) return;
            btnNetApply.Enabled = _netBoxes.Any(kv => kv.Value.Text != _netSynced[kv.Key]);
        }

        private async Task SaveNetworkAsync()
        {
            var changed = _netBoxes.Where(kv => kv.Value.Text != _netSynced[kv.Key]).ToList();
            if (changed.Count == 0) return;
            var confirm = MessageBox.Show(this,
                "This changes the network settings of the box (" + string.Join(", ", changed.Select(kv => kv.Key)) + "). " +
                "They are stored in the U-Boot variables and apply after the next reboot of the box. " +
                "With wrong values the box may no longer be reachable.\n\nContinue?",
                "Netzwerk-Einstellungen aendern", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;

            bool ok = true;
            foreach (var kv in changed)
                ok &= await TezukaMqtt.SetGlobalAsync("system/setenv/" + kv.Key, kv.Value.Text.Trim());
            if (!ok)
                MessageBox.Show(this, "Not all values could be sent (see log).", "Network", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
