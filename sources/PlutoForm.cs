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
    /// <summary>
    /// "DATV Pluto Control" - die einzige Form der Anwendung (Ersatz fuer das fruehere Form1/
    /// "QO-100 ProfileSwitcher"). Buendelt App-Launcher (Tab "Programs"), DATV-Profil-Buttons +
    /// ffmpeg-Start (Tab "Profile"), Operator/Konfiguration/Netzwerk der Box (Tab "Control")
    /// und Status/Neustart der Box (Tab "Monitor") - Layout angelehnt an OpenTuners
    /// TabControl + gruppierte Properties-Panels (D:\repos\open_tuner\Utilities\DynamicPropertyGroups.cs,
    /// siehe info\OpenTunerLock.png: helles Grundlayout, alternierende Tan/Rose-Werte-Chips je Zeile).
    ///
    /// Alle Pluto-Endpunkte sind unauthentifizierte HTML-Form-POSTs/GETs (siehe Pluto.md) - HTTP-Zugriff
    /// und Formular-Scraping liegen in PlutoApi.cs.
    /// </summary>
    public partial class PlutoForm : Form
    {
        // Farbschema wie im urspruenglichen Form1 ("QO-100 ProfileSwitcher"): grauer Hintergrund,
        // orange Beschriftungen, Buttons als glaenzende Bitmaps (FlexBottonVeryVeryWideOn/Off aus
        // Properties.Resources) statt flacher Farben - siehe info\BackgroundColor.png/ButtonAktiv.png/
        // ButtonInaktiv.png.
        private static readonly Color ThemeBg = DarkTheme.Frame;
        private static readonly Color ThemeSurface = DarkTheme.Frame;
        private static readonly Color ThemeBorder = Color.FromArgb(90, 90, 90);
        // Rahmenfarbe der GroupBox-Frames, siehe info\FrameColor.png (per Pixel-Sampling ermittelt).
        private static readonly Color ThemeFrame = Color.FromArgb(75, 75, 75);
        private static readonly Color ThemeText = Color.White;
        private static readonly Color ThemeMuted = Color.Gainsboro;
        private static readonly Color ThemeAccent = Color.Orange;
        private static readonly Color ThemeDanger = Color.Red;
        private static readonly Color ThemeSuccess = Color.LimeGreen;

        // +1/5 (20%) gegenueber der urspruenglichen Zeilenhoehe (26px) - bessere Lesbarkeit fuer die
        // jetzt fett dargestellten Labels/Eingabefelder.
        private const int RowHeight = 31;
        private const int RowGap = 7;

        // Control-Tab (Modulator/Status) - Modulation/FEC/Symbolrate/Mode kommen vom zuletzt gepushten
        // Profil (Tab "Profile"), siehe ShowProfileFields()/_current*.
        private Label lblCurrentProfile;
        private string _currentModulation = "QPSK", _currentFec = "23", _currentSr = "500", _currentMode = "DVBS2";
        private TextBox txtProvName, txtFreq;
        private CheckBox _chkRxOnly, _chkStationControl;
        private Label _lblTxDevice;   // unter der PTT-Taste
        private FlexSlider tbPower, tbFineFreqTune, tbFreqCorrection;
        private Label lblFreqCorrectionValue;
        private readonly SettingsManager<PlutoLocalSettings> _localSettingsManager = new SettingsManager<PlutoLocalSettings>("opentransmitter_local_settings");
        private PlutoLocalSettings _localSettings = new PlutoLocalSettings();
        // Profil-Werte je Modulation/SR/Encoder, eine Datei je Eintrag (profiles\\), siehe PlutoProfileSettings.
        private PlutoProfileSettings _profileSettings = new PlutoProfileSettings();
        private readonly System.Windows.Forms.Timer _powerApplyDebounce = new System.Windows.Forms.Timer { Interval = 500 };
        private readonly System.Windows.Forms.Timer _drvLiveDebounce = new System.Windows.Forms.Timer { Interval = 400 };
        private readonly System.Windows.Forms.Timer _fineTuneApplyDebounce = new System.Windows.Forms.Timer { Interval = 500 };
        private Label lblPowerValue, lblFineFreqTuneValue;
        private ComboBox cmbChannel, cmbPilots, cmbFrame, cmbModRolloff;
        private Button btnPTT;
        private Label lblOnAir;
        private bool _pttOn = false;
        /// <summary>"DATV Selection" = Tezuka: PTT laeuft dann per MQTT (TezukaMqtt) statt requests.php.</summary>
        private GroupBox _grpTx;

        /// <summary>Rahmen von "Pluto TX": bei aktivem PTT rot/solid/3px (siehe GroupBox_Paint).</summary>
        private void UpdateTxFrame()
        {
            if (_grpTx == null || (_grpTx.Tag is bool cur && cur == _pttOn)) return;
            _grpTx.Tag = _pttOn;
            _grpTx.Invalidate();
        }

        // "Reception Spectrum" auf Tab "Profile" (siehe PlutoSpectrum.cs).
        private PictureBox picSpectrum;
        private Label lblChannelInfo, lblDownlinkInfo, lblUplinkInfo;
        private Panel pnlSpectrumFrame;
        private PlutoSpectrumWidget _spectrumWidget;

        // Tezuka: "Buffer queue" und "Input bitrate" nebeneinander (je LED + Beschriftung + Trace).
        private TraceBar traceTzQueue, traceTzInput;
        private Color _tzQueueLedColor, _tzInputLedColor;
        private readonly List<Control> _tzControls = new List<Control>();

        /// <summary>True, waehrend Call_FFMPEG(true) zuletzt erfolgreich gestartet und noch nicht
        /// wieder gestoppt wurde - treibt den Video-Buffer-Trace (nur aktiv waehrend ffmpeg laeuft).</summary>
        internal bool FfmpegActive { get; private set; }

        internal CheckBox ChkShortFrame, ChkPilots, ChkVariable;
        internal ComboBox CmbStreamMode, CmbDatvMode, CmbDatvSr, CmbAudioSr, CmbAudioBr, CmbVideoSize, CmbDatvRolloff;
        internal CheckBox ChkStereo;   // hinter "Audio SR": an = Stereo, aus = Mono
        internal ComboBox CmbAudioCodec;   // hinter "Audio BR"
        internal NumericUpDown NudDrv, NudGop, NudVideoUsage, NudFps, NudPcrPeriod, NudPatPeriod, NudAudioDelay, NudQf;
        internal TextBox TxtTsRateUsed, TxtVideoRateUsed;
        internal TextBox TxtTsRateNeed, TxtVideoRateNeed;   // hinter den "Used"-Feldern: was die Einstellung braucht
        internal Label LblGopTime;   // hinter "GOP": GOP / FPS in Sekunden
        internal Label LblNullShare;   // hinter "TS Rate Used": erwarteter Anteil Nullpakete
        // Latenz-Zeile in der Gruppe "Encoder" (Felder je Encoder sichtbar, siehe UpdateLatencyRow).
        internal NumericUpDown NudLookahead, NudMaxDelay, NudBufSize, NudVvcGopSize, NudAv1Delay;
        private readonly Dictionary<NumericUpDown, Label> _latencyLabels = new Dictionary<NumericUpDown, Label>();
        private Button btnSaveProfile, btnDefaultProfile, btnRestartProfile, btnStopProfile;

        // Tab "Profile", Gruppe "Profile": haelt den Button des aktuell aktiven Sendeprofils, damit
        // beim Wechsel auf ein anderes Profil zuerst das alte per PerformClick() (= zweiter Klick,
        // identischer Stop-Pfad wie manuell) deaktiviert wird - sonst blieb der alte ffmpeg-Prozess
        // weiterlaufen, wenn direkt ein neues Profil angeklickt wurde. Siehe DeactivatePreviousProfile().
        private Button _activeProfileButton;

        // Backing-Properties der Profil-Parameter, von Call_FFMPEG() gelesen. Als Properties (nicht
        // Felder) deklariert, um den Compiler-Hinweis CS1690 zu vermeiden (Methodenaufruf wie .ToString()
        // direkt auf einem Feld einer Form/MarshalByRefObject-Unterklasse). Defaults wie urspruenglich.
        internal double SR_factor { get; set; } = 0;
        // Muss zum Default von CmbDatvSr ("500") passen - sonst bleibt SymbolRate beim allerersten
        // Profil-Klick stehen, falls dessen SR zufaellig ebenfalls 500 ist (ComboBox-Wert aendert sich
        // dann nicht, SelectedIndexChanged feuert nicht). Init_Paramaters() erzwingt den Wert zusaetzlich.
        internal double SymbolRate { get; set; } = 500;
        internal string AudioSampleRate { get; set; } = "44100";
        internal string AudioBitRate { get; set; } = "192";
        internal string VideoSize { get; set; } = "1280";
        internal string Rolloff { get; set; } = "0.20";
        internal int GOP { get; set; } = 75;
        internal int VideoUsagePercent { get; set; } = 65;
        internal double DRV { get; set; } = -34;
        internal int FPS { get; set; } = 25;
        internal int PCR_period { get; set; } = 10;
        internal double PAT_period { get; set; } = 0.1;
        internal double AudioDelaySec { get; set; } = 1.0;
        // Threads fuer die Software-Encoder: eine Eigenschaft des PCs, nicht des Profils (CAL_Threads = Kerne - freigehaltene)
        internal int FFMPEG_ThreadCount => Math.Max(1, PhysicalCores - (_localSettings?.CoresFree ?? 2));
        internal int QuantificationParameter { get; set; } = 38;
        internal int RcLookahead { get; set; } = 25;                                    // Standard = FPS
        internal decimal MaxDelaySec { get; set; } = ProfileValues.DefaultMaxDelay;
        internal decimal BufSizeSec { get; set; } = ProfileValues.DefaultBufSize;
        internal int VvcGopSize { get; set; } = ProfileValues.DefaultVvcGopSize;

        // Programs-Tab: je App-Launcher-Button ein Status-Bool, 1:1 aus Form1 uebernommen.

        // Profile-Tab, Gruppe "Player"/"Encoder": Status-Bools + Buttons fuer Farb-Feedback.
        private Button _btnH264, _btnHevc, _btnVvc, _btnAv1, _btnLoc;

        public PlutoForm()
        {
            InitializeComponent();
            // Standardschrift. AutoScale vorher aus, sonst verschiebt der Schriftwechsel die festen Positionen.
            AutoScaleMode = AutoScaleMode.None;
            Font = DarkTheme.StandardFont();

            // kein Maximieren: die Titelleiste bleibt fuer den Titel und die Buttons "Boost your Karma" und "Help"
            MaximizeBox = false;

#if DEBUG
            // von einem Branch "issue-35_..." nur "#35", sonst verdraengt der Titel den Button "Help"
            var issue = System.Text.RegularExpressions.Regex.Match(BuildInfo.GitBranch, @"^issue-(\d+)");
            string branch = issue.Success ? "#" + issue.Groups[1].Value : BuildInfo.GitBranch;
            Text = $"OpenTransmitter ({BuildInfo.GitUser}) - {Application.ProductVersion} - {branch}";
#else
            Text = $"OpenTransmitter ({BuildInfo.GitUser}) - {Application.ProductVersion}";
#endif

            // Designer-Hoehe (ClientSize) ist bewusst hoch gesetzt, damit weniger AutoScroll-Balken
            // in den Tab-Panels noetig sind - auf kleineren Bildschirmen hier auf die tatsaechliche
            // Arbeitsflaeche begrenzen, statt einen zweiten, separat zu pflegenden Hoehenwert zu hardcoden.
            Height = Math.Min(Height, Screen.PrimaryScreen.WorkingArea.Height);

            CheckForIllegalCrossThreadCalls = false;

            BackColor = ThemeBg;
            panelPrograms.BackColor = ThemeBg;
            panelProfile.BackColor = ThemeBg;
            panelControl.BackColor = ThemeBg;
            panelPluto.BackColor = ThemeBg;

            // TabControl.BackColor wird vom nativen Win32-Tabcontrol grundsaetzlich ignoriert (auch
            // ohne Theme) - der helle Kopfstreifen/Rahmen der Form selbst (info\FrameColor.png-Anfrage)
            // laesst sich nur per eigenem Owner-Paint auf ThemeBg umfaerben.
            SetWindowTheme(tabControlMain.Handle, "", "");
            tabControlMain.BackColor = ThemeBg;
            tabPagePrograms.BackColor = ThemeBg;
            tabPageProfile.BackColor = ThemeBg;
            tabPageControl.BackColor = ThemeBg;
            tabPagePluto.BackColor = ThemeBg;
            SetupTabHeaderTheming();

            DarkTheme.ApplyTitleBar(this);

            CreateExtraPages();
            BuildProgramsTab();
            BuildProfileTab();
            BuildEitGroup(10);
            BuildControlTab();
            BuildPlutoTab();
            BuildCommandTab();
            OrderTabs();
            BuildTitleBarButtons();
            Controls.Add(_engineOutput);   // zuletzt hinzugefuegt, belegt unten die ganze Breite

            LoadLocalSettings();
            ApplyFolds();

            SetupStartupTimer();
            CheckTools();
            Activated += (s, e) => CheckTools();

            FormClosing += (s, e) => _spectrumWidget?.Stop();
            FormClosing += (s, e) => StopTransmissionOnClose();
            FormClosing += (s, e) => SaveWindowPosition();
            FormClosing += (s, e) => SaveTezukaPlacement();
            FormClosing += (s, e) => SaveCompactPlacement();
            // zuletzt kompakt: wieder so starten
            Shown += (s, e) => { if (_localSettings.CompactView) BeginInvoke((Action)ShowCompact); };
            Shown += (s, e) => NarrowScrollBars(tabControlMain);
        }

        // Waehlt 5s nach dem Start den zuletzt benutzten Encoder, beim ersten Start HEVC (frueher Form1.MyTimer_Tick).
        private static readonly System.Windows.Forms.Timer _startupTimer = new System.Windows.Forms.Timer();

        private void SetupStartupTimer()
        {
            _startupTimer.Tick += (s, e) =>
            {
                _startupTimer.Stop();
                // schon von Hand gewaehlt: dabei bleiben (ein zweites Waehlen wuerde abwaehlen)
                if (CurrentEncoderName() == null) SelectEncoder(_localSettings.LastEncoder ?? "HEVC");
            };
            _startupTimer.Interval = 5000;
            _startupTimer.Start();
        }

        private TabRowStrip _tabStrip;

        /// <summary>
        /// Wie OpenTuner (MainForm): die Reiterkoepfe des TabControls sind versteckt (ItemSize 0 x 1),
        /// TabRowStrip zeichnet sie als Flex-Buttons (blau = aktiver Reiter) auf dunklem Grund.
        /// </summary>
        private void SetupTabHeaderTheming()
        {
            tabControlMain.SizeMode = TabSizeMode.Fixed;
            tabControlMain.ItemSize = new Size(0, 1);
            _tabStrip = new TabRowStrip(tabControlMain);
            _tabStrip.InfoFont = new Font(Font, FontStyle.Bold);   // wie die Labels ("DATV Mode")
            _tabStrip.InfoColor = ThemeAccent;
            Controls.Add(_tabStrip);   // nach dem TabControl (Dock Fill) hinzugefuegt, dockt also oben
            AddCompactButton();
        }


        internal void OpenControlTab() => tabControlMain.SelectedTab = tabPageControl;

        public void SelectTab(int index)
        {
            if (index >= 0 && index < tabControlMain.TabCount)
                tabControlMain.SelectedIndex = index;
        }

        /// <summary>
        /// Wird von PushToPluto() nach jedem SR-Profil-Klick aufgerufen - aktualisiert die
        /// Anzeige/vorbefuellten Controls, unabhaengig davon ob das Fenster gerade sichtbar ist.
        /// </summary>
        public void ShowProfileFields(PlutoModulatorFields f)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<PlutoModulatorFields>(ShowProfileFields), f);
                return;
            }

            _currentModulation = f.Modulation;
            _currentFec = f.Fec;
            _currentSr = f.SymbolRate;
            _currentMode = f.Mode;

            lblCurrentProfile.Text = $"Current profile: {f.Modulation} {FormatFec(f.Fec)} @ {f.SymbolRate} KS/s, {f.Mode}, Power {f.Power} dBm";

            txtProvName.Text = f.ProvName;
            tbPower.Value = ParseSliderValue(f.Power, 10.0, tbPower.Minimum, tbPower.Maximum);
            lblPowerValue.Text = FormatSliderValue(tbPower.Value, 10.0, "0.0", " dBm");
            txtFreq.Text = f.Freq;
            if (int.TryParse(f.FineFreqTune, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fineVal))
                tbFineFreqTune.Value = Math.Max(tbFineFreqTune.Minimum, Math.Min(tbFineFreqTune.Maximum, fineVal));
            lblFineFreqTuneValue.Text = tbFineFreqTune.Value + " kHz";
            cmbChannel.Text = f.Channel;
            cmbPilots.Text = f.Pilots;
            cmbFrame.Text = f.Frame;
            cmbModRolloff.Text = f.Rolloff;
        }

        /// <summary>"56" -&gt; "5/6", "910" -&gt; "9/10" (Pluto-FEC-Code ohne Trennzeichen).</summary>
        private static string FormatFec(string code)
        {
            if (string.IsNullOrEmpty(code)) return code;
            if (code.Length == 2) return $"{code[0]}/{code[1]}";
            if (code.Length == 3) return $"{code[0]}/{code.Substring(1)}";
            return code;
        }

        private async void PlutoForm_Load(object sender, EventArgs e)
        {
            // Bekannte WinForms-Eigenheit bei OwnerDrawFixed-TabControls: der initial selektierte
            // Reiter (Index 0) wird beim allerersten Anzeigen trotz DrawItem-Handler nativ (weiss)
            // gezeichnet. Ein Reselect-Roundtrip nach dem Laden erzwingt den korrekten Owner-Draw.
            if (tabControlMain.TabCount > 1)
            {
                int original = tabControlMain.SelectedIndex;
                tabControlMain.SelectedIndex = (original + 1) % tabControlMain.TabCount;
                tabControlMain.SelectedIndex = original;
            }

            // Timer zuerst: die Tezuka-Verbindung (PTT, Status) soll nicht auf die F5OEO-Setup-Abfrage unten warten.
            timerOnAir.Start();
            _pttGateTimer.Tick += (s, ev) => { UpdatePttGate(); UpdateTxClock(); };
            _pttGateTimer.Start();
            timerLocalHw.Start();
        }

        // ------------------------------------------------------------------
        // Tab "Profile" (Index 1): DATV-Profil-Parameter + die 15 SR-Profil-Buttons. Call_FFMPEG()
        // liest die Backing-Properties oben (SymbolRate/SR_factor/.../DRV) direkt.
        // ------------------------------------------------------------------

        private static readonly string[] DatvModeItems =
        {
            "QPSK 1/4", "QPSK 1/3", "QPSK 2/5", "QPSK 1/2", "QPSK 3/5", "QPSK 2/3", "QPSK 3/4", "QPSK 4/5",
            "QPSK 5/6", "QPSK 8/9", "QPSK 9/10",
            "8PSK 3/5", "8PSK 2/3", "8PSK 3/4", "8PSK 5/6", "8PSK 8/9", "8PSK 9/10",
            "16APSK 2/3", "16APSK 3/4", "16APSK 4/5", "16APSK 5/6", "16APSK 8/9", "16APSK 9/10",
            "32APSK 3/4", "32APSK 4/5", "32APSK 5/6", "32APSK 8/9", "32APSK 9/10",
        };

        /// <summary>Laedt Callsign/ProvName/Frequenz-Korrektur aus der lokalen JSON-Settings-Datei
        /// (settings\opentransmitter_local_settings.json, siehe PlutoLocalSettings) - Konvention
        /// 1:1 aus open_tuner uebernommen. Wird einmalig im Konstruktor nach BuildControlTab() gerufen.</summary>
        private void LoadLocalSettings()
        {
            _localSettings = _localSettingsManager.LoadSettings(_localSettings);
            _localSettings.Engines.Remove("dvb-tx");   // wird nicht mehr unterstuetzt
            _profileSettings = PlutoProfileSettings.LoadUser();
            MigrateNotes();
            RefreshProfileLabels();
            LogProfileDeviations();
            txtProvName.Text = _localSettings.ProvName;
            if (!string.IsNullOrWhiteSpace(_localSettings.LocalIp)) Local_IP = _localSettings.LocalIp;
            LoadDevices();
            txtLocalIp.Text = Local_IP;
            if (!string.IsNullOrWhiteSpace(_localSettings.ReceiverIp)) ReceiverIp = _localSettings.ReceiverIp;
            txtReceiverIp.Text = ReceiverIp;
            ShowPorts();
            LoadEit();
            PopulateInputDevices(null);
            _ = ScanInputDevicesAsync();
            InitNameTooltips();

            // Zuletzt geschlossene Fensterposition wiederherstellen - nur wenn sie noch auf einem
            // aktuell angeschlossenen Bildschirm liegt (sonst z.B. nach Monitor-Wechsel komplett
            // unsichtbares Fenster), sonst bleibt es beim Designer-Default (CenterScreen).
            if (_localSettings.WindowX.HasValue && _localSettings.WindowY.HasValue)
            {
                var savedLocation = new Point(_localSettings.WindowX.Value, _localSettings.WindowY.Value);
                var savedBounds = new Rectangle(savedLocation, Size);
                if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(savedBounds)))
                {
                    StartPosition = FormStartPosition.Manual;
                    Location = savedLocation;
                }
            }
        }

        private void SaveLocalSettings()
        {
            _localSettings.ProvName = txtProvName.Text;
            _localSettingsManager.SaveSettings(_localSettings);
        }

        /// <summary>Beendet beim Schliessen der App zuerst ein laufendes Profil und DANACH PTT/TX,
        /// damit der Pluto nicht sendend haengen bleibt und kein ffmpeg-Prozess verwaist, nur weil die
        /// App zu ist. Reihenfolge bewusst so: erst Encoder stoppen, dann erst PTT aus. ffmpeg wird
        /// HART/unconditional per Reset_SR_ButtonAction() beendet statt nur ueber _activeProfileButton?.
        /// PerformClick() zu simulieren - live bestaetigt, dass ffmpeg dabei stehen blieb (TX/PTT ging
        /// aus, ffmpeg lief weiter). _activeProfileButton kann in Randfaellen hinter dem echten Zustand
        /// zurueckbleiben; das direkte Kill trifft ffmpeg garantiert, falls es ueberhaupt laeuft.</summary>
        private void StopTransmissionOnClose()
        {
            CancelPttWait("App wird beendet");
            Reset_SR_ButtonAction("ffmpeg");
            if (_engineProcess != null) Reset_SR_ButtonAction(_engineProcess);
            Reset_SR_ButtonAction("tsp");      // AV1: TSDuck hinter ffmpeg, sonst sendet es nach dem Schliessen weiter

            if (_pttOn || _pttSending)   // _pttSending: ein "ein" ist evtl. unterwegs
            {
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                    {
                        TezukaMqtt.SetOnAirAsync(false, cts.Token).GetAwaiter().GetResult();
                    }
                    _pttOn = false;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "PTT-Off beim Schliessen fehlgeschlagen");
                }
            }
        }

        /// <summary>Merkt sich die aktuelle Fensterposition fuer den naechsten Start (siehe
        /// LoadLocalSettings()) - unabhaengig vom "Save"-Button der Configuration-Gruppe, da das eine
        /// reine Fenster-UX-Sache ist, keine Modulator-Einstellung.</summary>
        private void SaveWindowPosition()
        {
            _localSettings.WindowX = Location.X;
            _localSettings.WindowY = Location.Y;
            _localSettingsManager.SaveSettings(_localSettings);
        }

        // Die Dropdowns DATV Mode / DATV SR / Rolloff im Profile-Tab setzen bei Tezuka direkt Konstellation + FEC,
        // Symbolrate bzw. FIR-Rolloff per MQTT. Nur bei Bedienung durch den Nutzer (Combo hat den Fokus) - beim
        // Profilwechsel setzt ApplyProfile() die Combos programmatisch und pusht den Modulator ohnehin komplett.
        // Stream Mode: Anzeige -> Wert von tx/stream/mode (wie im Tezuka-Dashboard)
        private static readonly string[] StreamModeLabels = { "Test tone", "Passthrough", "DVB-S2/TS", "DVB-S2/GSE", "DVB-S" };
        private static readonly string[] StreamModeValues = { "test", "pass", "dvbs2-ts", "dvbs2-gse", "dvbs" };

        // ------------------------------------------------------------------
        // Laden/Speichern der beiden setup.php-Formulare (#general/#configtxt) - HTTP/Scraping in PlutoApi
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // Migriert aus dem frueheren Form1 ("QO-100 ProfileSwitcher"): ffmpeg-Start, externe
        // Programm-Aufrufe, MOTU-Erkennung, vMix-/Edge-Fenster-Helfer. PlutoForm ist jetzt die
        // einzige Form der Anwendung (siehe Program.cs).
        // ------------------------------------------------------------------

        // vMix HTTP Web-API (Port 8088) - wird erst erreichbar, sobald der Web Controller
        // (im DATV.vmix Preset gespeichert) beim Laden aktiviert wurde.
        private static readonly HttpClient vMixHttpClient = new HttpClient();


        private const string PlutoIp_Tezuka = TezukaMqtt.DefaultHost + ":5004";
        private string Pluto_IP = PlutoIp_Tezuka;                   //UDP-Ziel des TS-Streams
        private string Local_IP = "127.0.0.1:8282";                //Local HOST IP
        private string ReceiverIp = "127.0.0.1:5000";             // UDP-Ausgang des Empfaengers (MiniTiouner), hier lauschen die Player


        private double MuxRate = 0;
        private string _engineProcess;   // Prozessname der zuletzt gestarteten Engine

        /// <summary>AV1-Zweig (siehe dort): bitrate= = Muxrate x Faktor. Der Pacer arbeitet mit grossen Datagrammen genau genug, 5 % Reserve genuegen.</summary>
        private const double Av1UdpPacingFactor = 1.05;

        private double ForcedSymbolRate = 0;

        private bool Btn_Status_H264 = false;
        private bool Btn_Status_HEVC = false;
        private bool Btn_Status_VVC = false;
        private bool Btn_Status_AV1 = false;
        private ComboBox _cmbPixFmt;
        private static readonly string[] PixFmtLabels = { "4:2:0 8 Bit", "4:2:0 10 Bit", "4:4:4 8 Bit", "4:4:4 10 Bit" };

        /// <summary>-pix_fmt und -profile:v fuer hevc_nvenc nach der Auswahl im Dropdown (Turing/RTX 2070 SUPER kann HEVC 4:4:4).</summary>
        private void GetNvencFormat(out string pixFmt, out string profile)
        {
            switch (_cmbPixFmt == null ? 0 : _cmbPixFmt.SelectedIndex)
            {
                case 1: pixFmt = "p010le"; profile = "main10"; break;
                case 2: pixFmt = "yuv444p"; profile = "rext"; break;
                case 3: pixFmt = "yuv444p16le"; profile = "rext"; break;
                default: pixFmt = "yuv420p"; profile = "main"; break;
            }
        }
        private bool Btn_Status_LOCAL = false;

        /// <summary>DirectShow-Geraet fuer die ffmpeg-Eingabe. Alt = "Alternative name" (@device_...), bei Audio
        /// bevorzugt, weil Doppelpunkte im Klartextnamen die video=..:audio=..-Syntax stoeren.</summary>
        private sealed class DshowDevice
        {
            public string Name;
            public string Alt;
            // in der Liste ohne den Zusatz, der bei allen MOTU-Kanaelen gleich ist; gespeichert und an ffmpeg geht der volle Name
            public override string ToString() { return System.Text.RegularExpressions.Regex.Replace(Name, @"\s*\(MOTU Audio Wave[^)]*\)|(?<=MOTU 896mk3) Hybrid", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
        }

        private ComboBox _cmbVideoDev, _cmbAudioDev;
        private TextBox txtPlutoIp, txtLocalIp, txtReceiverIp, txtMqttHost, txtMqttPort, txtDeviceName;
        private TextBox txtEitPort, txtTspPort, txtTspPath, txtVMixPort, txtSpectrumFallback;
        private ComboBox _cmbDevice;
        private bool _populatingDevices;
        private bool _loadingDevice;
    }
}
