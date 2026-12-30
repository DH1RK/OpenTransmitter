using Serilog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>DJ-Konsole (#22). OpenTransmitter gehoeren nur: rechter Play-Button = PTT, Browse drehen = DRV,
    /// Browse druecken = Profil speichern. Alles andere
    /// nutzt OpenReceiver (#512), hier wird es nur beim ersten Mal ins Log geschrieben.</summary>
    public partial class PlutoForm
    {
        private const int DjPttStatus = 0x91, DjPttNote = 0x00;      // Play, rechtes Deck
        private const int DjDrvStatus = 0xBF, DjDrvController = 0x00;   // Browse drehen
        private const int DjStoreStatus = 0x9F, DjStoreNote = 0x06;     // Browse druecken
        private const int DjLongPressMs = 600;

        private DjConsole _dj;
        private System.Windows.Forms.Timer _djTimer;
        private CheckBox _chkDj;
        private const string DjText = "DJ console DJ2GO2";
        private const string DjTip = "Numark DJ2GO2 Touch\nRight Play button: PTT (hold to switch on, press to switch off)\nBrowse: turn for DRV in steps of 0.1 dB, press to store the profile";

        private long _djHeldSince = -1;        // PTT gedrueckt, langer Druck noch offen; -1 = nicht
        private readonly Stopwatch _djClock = Stopwatch.StartNew();
        private long _djLedSent;
        private readonly HashSet<int> _djSeen = new HashSet<int>();

        /// <summary>In der Gruppe "Device", neben "StationControl"; gilt fuer alle Geraete.</summary>
        private void BuildDjConsoleRow(GroupBox grp, int left, int top)
        {
            _chkDj = new FlexCheckBox { Text = DjText, Left = left, Top = top, AutoSize = true, Checked = _localSettings.DjConsole };
            grp.Controls.Add(_chkDj);
            _netTip.SetToolTip(_chkDj, DjTip);
            _chkDj.CheckedChanged += (s, e) =>
            {
                _localSettings.DjConsole = _chkDj.Checked;
                _localSettingsManager.SaveSettings(_localSettings);
                if (_chkDj.Checked) StartDjConsole(); else StopDjConsole();
            };
            Shown += (s, e) => { if (_localSettings.DjConsole) StartDjConsole(); };
            FormClosed += (s, e) => StopDjConsole();
        }

        private void ShowDjState(string state, string tip)
        {
            if (_chkDj == null || _chkDj.IsDisposed) return;
            _chkDj.Text = state == null ? DjText : DjText + " (" + state + ")";
            _netTip.SetToolTip(_chkDj, tip == null ? DjTip : tip + "\n" + DjTip);
        }

        private void StartDjConsole()
        {
            if (_dj != null) return;
            _dj = DjConsole.Open(out string problem);
            ShowDjState(_dj == null ? "not available" : "connected", problem);
            if (_dj == null)
            {
                Log.Warning("DJ console: {Problem}", problem);
                return;
            }
            Log.Information("DJ console: connected");
            _djHeldSince = -1;
            _djTimer = new System.Windows.Forms.Timer { Interval = 25 };
            _djTimer.Tick += (s, e) => DjTick();
            _djTimer.Start();
        }

        private void StopDjConsole()
        {
            _djTimer?.Dispose();
            _djTimer = null;
            _dj?.Dispose();
            _dj = null;
            ShowDjState(null, null);
        }

        private void DjTick()
        {
            if (_dj == null) return;
            while (_dj.Received.TryDequeue(out var message)) DjMessage(message);

            if (_djHeldSince >= 0 && _djClock.ElapsedMilliseconds - _djHeldSince >= DjLongPressMs)
            {
                _djHeldSince = -1;
                DjPttOn();
            }

            // OpenReceiver loescht diese LED mit: solange gesendet wird, regelmaessig neu setzen
            if (_pttOn && _djClock.ElapsedMilliseconds - _djLedSent >= 500)
            {
                _djLedSent = _djClock.ElapsedMilliseconds;
                _dj.ForgetLed(DjPttStatus, DjPttNote);
            }
            _dj.SetLed(DjPttStatus, DjPttNote, _pttOn);
        }

        private void DjMessage(DjConsole.Message message)
        {
            // Note aus kommt als 8x oder als 9x mit Wert 0
            bool noteOff = (message.Status & 0xF0) == 0x80;
            int status = noteOff ? 0x90 | (message.Status & 0x0F) : message.Status;

            if (status == DjPttStatus && message.Data1 == DjPttNote)
            {
                if (noteOff || message.Data2 == 0)
                {
                    _djHeldSince = -1;
                    _dj.ForgetLed(DjPttStatus, DjPttNote);
                }
                else if (_pttOn || _pttWait != null)
                    BtnPTT_Click(btnPTT, EventArgs.Empty);     // Ausschalten sofort, schon beim Druecken
                else
                    _djHeldSince = _djClock.ElapsedMilliseconds;
            }
            else if (status == DjDrvStatus && message.Data1 == DjDrvController)
                DjDrv(message.Data2 < 64 ? message.Data2 : message.Data2 - 128);    // 1.. = rechts, ..127 = links
            else if (status == DjStoreStatus && message.Data1 == DjStoreNote)
            {
                if (!noteOff && message.Data2 > 0) DjStoreProfile();
            }
            else if (_djSeen.Add((status << 8) | message.Data1))
                Log.Information("DJ console: erste Meldung {Message} (hier ohne Funktion)", message.ToString());
        }

        /// <summary>Langer Druck: dieselben Sperren wie der PTT-Button.</summary>
        private void DjPttOn()
        {
            if (_pttOn || _pttWait != null) return;
            UpdatePttGate();
            if (!btnPTT.Enabled)
            {
                Log.Information("DJ console: PTT gesperrt, {Reason}", PttGateReason());
                return;
            }
            BtnPTT_Click(btnPTT, EventArgs.Empty);
        }

        /// <summary>Wie "Store Profile" (alle Werte samt DRV), aber ohne Meldung, wenn kein Profil gewaehlt ist.</summary>
        private void DjStoreProfile()
        {
            if (CurrentEncoderName() == null || _activeProfileMode == null)
            {
                Log.Information("DJ console: nichts zu speichern, kein Profil gewaehlt");
                return;
            }
            BtnSaveProfile_Click(btnSaveProfile, EventArgs.Empty);
            _compact?.ShowStored();
        }

        /// <summary>Browse: je Rastung 0,1 dB (tbPower zaehlt in Zehnteln), ausgehend vom aktuellen Wert. Nach oben nur bis
        /// DEV_DrvMax; ein von Hand hoeher gestellter Wert bleibt dabei stehen.</summary>
        private void DjDrv(int steps)
        {
            int current = tbPower.Value;
            int max = DrvMax == 0 ? tbPower.Maximum : Math.Min(tbPower.Maximum, (int)(DrvMax * 10));
            if (steps > 0) max = Math.Max(current, max);
            else max = tbPower.Maximum;
            tbPower.Value = Math.Max(tbPower.Minimum, Math.Min(max, current + steps));
        }
    }
}
