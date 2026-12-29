using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Serilog;

namespace DH1RK
{
    /// <summary>Gruppe "EIT" im Tab "EIT": kurze Nachricht, die mit dem Bild gesendet wird (Chat waehrend der
    /// Sendung, entlastet das Wideband-Chat; siehe EitRelay). Ohne Titel, nur der Text.</summary>
    public partial class PlutoForm
    {
        private const int EitMaxLength = 256;
        private EitRelay _eitRelay = new EitRelay(18310);   // Port aus den Einstellungen: EitRoute
        private RichTextBox _rtbEit;
        private Button _btnEitUpdate, _btnEitClear;
        private FlowLayoutPanel _eitSigns;   // die Zeichen wie in Teams
        private readonly ToolTip _eitSignTips = new ToolTip();
        private CheckBox _chkEit;
        private Label _lblEitStatus;
        private bool _eitInPath;   // der laufende Encoder sendet ueber das Relais
        private Label _lblEitSent;
        private string _eitMessage = "";   // die zuletzt mit "Update" gesendete Nachricht, sie wird weiter ausgestrahlt

        private void BuildEitGroup(int top)
        {
            var grp = NewGroup(panelEit, "EIT", top);

            // Schalter: aus = der Encoder sendet direkt an das Ziel (kein Relais in OT, kein EIT). Wirkt beim naechsten Start.
            _chkEit = new FlexCheckBox { Text = "EIT on", AutoSize = false, ForeColor = ThemeText, Font = InputFont(), Left = 10, Top = 28, Height = RowHeight, Anchor = AnchorStyles.Top | AnchorStyles.Left };
            ((FlexCheckBox)_chkEit).TextOffset = new Point(5, -1);
            _chkEit.Width = TextRenderer.MeasureText("EIT on", _chkEit.Font).Width + 35;
            _chkEit.Checked = _localSettings.EitEnabled;
            _chkEit.CheckedChanged += (s, e) =>
            {
                _localSettings.EitEnabled = _chkEit.Checked;
                _localSettingsManager.SaveSettings(_localSettings);
                Log.Warning("EIT: {State} (applies with the next start)", _chkEit.Checked ? "on" : "off");
                ShowEitEnabled();
            };
            grp.Controls.Add(_chkEit);

            // Anmerkung: was EIT im Strom kostet
            var remark = new Label
            {
                Text = "Remark: EIT is inserted by OT into the stream (about 6 kbit/s: the packets replace null packets; if the channel is full "
                    + "they are sent in addition). With a full channel or on a weak link switch it off: the encoder then sends straight to the target. "
                    + "Takes effect with the next start.",
                Left = 14, Top = 28 + RowHeight + 2, Width = grp.ClientSize.Width - 28, Height = 48, ForeColor = Color.Silver, UseMnemonic = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            grp.Controls.Add(remark);
            int dy = remark.Bottom - 26;   // der Rest rutscht um die Hoehe von Schalter und Anmerkung nach unten

            var hint = new Label { Text = "new message, at most " + EitMaxLength + " characters, Ctrl+Enter = Update", AutoSize = true, Left = 14, Top = 30 + dy, ForeColor = Color.Silver };

            // die gesendete Nachricht steht grau ueber dem Eingabefeld
            _lblEitSent = new Label
            {
                Left = 14, Top = 56 + dy, Width = grp.ClientSize.Width - 28, Height = 54, ForeColor = Color.Silver, AutoEllipsis = true, UseMnemonic = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };

            _rtbEit = new RichTextBox
            {
                Left = 14,
                Top = 114 + dy,
                Width = grp.ClientSize.Width - 28,
                Height = 80,
                MaxLength = EitMaxLength,
                BackColor = Color.FromArgb(63, 70, 76),
                ForeColor = ThemeText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI Semibold", 10f),
                AcceptsTab = false,
                DetectUrls = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            // Nur reinen Text einfuegen: Schrift und Farben aus der Zwischenablage lassen sich nicht senden
            _rtbEit.KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.Enter)
                {
                    SendEit();
                    e.SuppressKeyPress = true;
                }
                else if ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert))
                {
                    if (Clipboard.ContainsText())
                    {
                        // SelectedText beachtet MaxLength nicht: selbst auf den freien Platz kuerzen
                        string paste = Clipboard.GetText().Replace("\r", "");
                        int free = Math.Max(0, EitMaxLength - _rtbEit.TextLength + _rtbEit.SelectionLength);
                        _rtbEit.SelectedText = paste.Length > free ? paste.Substring(0, free) : paste;
                    }
                    e.SuppressKeyPress = true;
                }
            };

            var flow = new FlowLayoutPanel { Left = 10, Top = _rtbEit.Bottom + 4, Width = grp.ClientSize.Width - 20, Height = ConnectButtonHeight + 10 };
            grp.Controls.Add(hint);
            grp.Controls.Add(_lblEitSent);
            grp.Controls.Add(_rtbEit);
            grp.Controls.Add(flow);
            _btnEitUpdate = AddProfileButton(flow, "Update", (s, e) => SendEit());
            _btnEitClear = AddProfileButton(flow, "Clear", (s, e) => ClearEit());
            _lblEitStatus = new Label { AutoSize = true, ForeColor = ThemeText, Margin = new Padding(10, 12, 0, 0) };
            flow.Controls.Add(_lblEitStatus);

            // Zeichen an die Empfaenger (#23), OpenReceiver blendet sie kurz ueber dem Bild ein
            _eitSigns = new FlowLayoutPanel { Left = 10, Top = flow.Bottom, Width = grp.ClientSize.Width - 20, Height = ConnectButtonHeight + 14 };
            grp.Controls.Add(_eitSigns);
            AddEitSign("hand", "Raise hand", EitCommand.RaiseHand);
            AddEitSign("like", "Like", EitCommand.Like);
            AddEitSign("heart", "Heart", EitCommand.Heart);
            AddEitSign("applause", "Applause", EitCommand.Applause);
            AddEitSign("laugh", "Laugh", EitCommand.Laugh);
            AddEitSign("surprised", "Surprised", EitCommand.Surprised);
            grp.Height = _eitSigns.Bottom + 12;

            var timer = new Timer { Interval = 1000 };
            timer.Tick += (s, e) => ShowEitStatus();
            timer.Start();
            FormClosed += (s, e) => { timer.Stop(); _eitRelay.Dispose(); };
        }

        // Die Bilder sind "Fluent Emoji" von Microsoft (MIT, siehe THIRD-PARTY.md), wie in Teams
        private void AddEitSign(string picture, string name, EitCommand command)
        {
            var button = AddProfileButton(_eitSigns, "", (s, e) => SendEitCommand(command));
            using (var stream = typeof(PlutoForm).Assembly.GetManifestResourceStream("DH1RK.sign_" + picture + ".png"))
            using (var image = Image.FromStream(stream))
                button.Image = new Bitmap(image, ConnectButtonHeight - 2, ConnectButtonHeight - 2);
            button.Width = button.Image.Width + 14;      // das Bild steht 7 vom Rand
            button.Height = ConnectButtonHeight + 6;
            _eitSignTips.SetToolTip(button, name);
        }

        /// <summary>Gespeicherten Stand anzeigen und uebernehmen (nach dem Laden der Einstellungen).</summary>
        private void LoadEit()
        {
            string saved = _localSettings.EitText ?? "";
            _eitMessage = saved.Length > EitMaxLength ? saved.Substring(0, EitMaxLength) : saved;
            ApplyEit();
            ShowEitEnabled();
            _rtbEit.TextChanged += (s, e) => { SetToggleImage(_btnEitUpdate, _rtbEit.TextLength > 0); ShowEitStatus(); };
        }

        /// <summary>"Update": die neue Nachricht senden, das Feld wird frei fuer die naechste.</summary>
        private void SendEit()
        {
            string text = string.Join("\n", (_rtbEit.Text ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim())).Trim();
            if (text.Length == 0) return;

            _eitMessage = text;
            _localSettings.EitTime = DateTime.Now.ToString("HH:mm:ss");
            // Warning: die Nachrichten sollen auch beim normalen Log-Level im Log stehen
            Log.Warning("EIT gesendet: {Text}", text.Replace("\n", " / "));
            _rtbEit.Clear();
            ApplyEit();
        }

        /// <summary>"Clear": nichts mehr senden, und OpenReceiver loescht die Texte dieser Station.</summary>
        private void ClearEit()
        {
            if (_eitMessage.Length > 0) Log.Warning("EIT: Nachricht geloescht");
            _eitMessage = "";
            _localSettings.EitTime = "";
            ApplyEit();
            SendEitCommand(EitCommand.Clear);
        }

        /// <summary>Kommando an OpenReceiver mitsenden (#23); braucht EIT und den laufenden Encoder.</summary>
        private void SendEitCommand(EitCommand command)
        {
            if (!_localSettings.EitEnabled) return;

            _eitRelay.Send(command);
            Log.Warning("EIT: Kommando {Command}", command);
            ShowEitStatus();
        }

        /// <summary>Gesendete Nachricht ans Relais geben und speichern.</summary>
        private void ApplyEit()
        {
            if (_eitMessage.Length > 0 && _localSettings.EitEnabled) _eitRelay.SetText("", _eitMessage);
            else _eitRelay.SetText(null, null);

            _lblEitSent.Text = _eitMessage.Length == 0 ? "last sent: -" : "last sent " + _localSettings.EitTime + ": " + _eitMessage;
            _localSettings.EitText = _eitMessage;
            _localSettingsManager.SaveSettings(_localSettings);
            ShowEitStatus();
        }

        /// <summary>Ziel fuer den Encoder: immer das Relais (ohne Nachricht reicht es den Strom unveraendert weiter),
        /// damit eine Nachricht jederzeit ohne Neustart gesendet werden kann.</summary>
        private string EitRoute(string finalDest)
        {
            // EIT aus: direkt zum Ziel. Beim PlutoDVB2 laeuft der Strom trotzdem durch das Relais (ohne Text), weil dort
            // die Input bitrate gemessen wird.
            if (!_localSettings.EitEnabled && !TezukaMqtt.IsPlainDvb2)
            {
                _eitInPath = false;
                Log.Information("EIT aus: sende direkt an {Dest}", finalDest);
                return finalDest;
            }
            if (_eitRelay.ListenPort != _localSettings.EitPort)   // Port geaendert: neues Relais mit demselben Text
            {
                _eitRelay.Dispose();
                _eitRelay = new EitRelay(_localSettings.EitPort);
                if (_eitMessage.Length > 0) _eitRelay.SetText("", _eitMessage);
            }
            if (!_localSettings.EitEnabled) _eitRelay.SetText(null, null);
            else if (_eitMessage.Length > 0) _eitRelay.SetText("", _eitMessage);
            _eitInPath = _eitRelay.Start(finalDest);
            if (!_eitInPath)
                Log.Warning("EIT: Relais nicht verfuegbar, sende ohne Text direkt an {Dest}", finalDest);
            return _eitInPath ? _eitRelay.ListenAddress : finalDest;
        }

        /// <summary>Eingabefeld und Knoepfe nur bedienbar, solange EIT an ist.</summary>
        private void ShowEitEnabled()
        {
            bool on = _localSettings.EitEnabled;
            _rtbEit.Enabled = _btnEitUpdate.Enabled = _btnEitClear.Enabled = _eitSigns.Enabled = on;
            ShowEitStatus();
        }

        private void ShowEitStatus()
        {
            if (_lblEitStatus == null) return;

            bool encoderRuns = Process.GetProcessesByName("ffmpeg").Length > 0;
            string status;
            if (!_localSettings.EitEnabled) status = encoderRuns && _eitInPath ? "off, takes effect with the next start (Restart)" : "off, the encoder sends straight to the target";
            else if (encoderRuns && !_eitInPath) status = "takes effect with the next start (Restart)";
            else if (_eitMessage.Length == 0 && !_eitRelay.SendingCommand) status = "no message, nothing is sent";
            else if (!encoderRuns) status = "ready, will be sent with the next start";
            else if ((DateTime.UtcNow - _eitRelay.LastGuideUtc).TotalSeconds < 5) status = "being sent";
            else if ((DateTime.UtcNow - _eitRelay.LastReceivedUtc).TotalSeconds < 5) status = "stream is running, text not inserted yet";
            else status = "no stream from the encoder";

            _lblEitStatus.Text = status + "   (" + _rtbEit.TextLength + " / " + EitMaxLength + ")";
        }
    }
}
