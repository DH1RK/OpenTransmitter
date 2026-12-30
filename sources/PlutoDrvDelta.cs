using Serilog;
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Pegel je Geraet (Tab "Control"): DEV_DrvDelta kommt auf den DRV jedes Profils, DEV_DrvMax begrenzt das
    /// Ergebnis. Maske und Regler zeigen den Wert, der ans Geraet geht; in der Profildatei steht der Wert ohne Delta.</summary>
    public partial class PlutoForm
    {
        private NumericUpDown _nudDrvDelta, _nudDrvMax;
        private Button _btnSetDrvDelta;

        private decimal DrvDelta => CurrentDevice()?.DrvDelta ?? 0m;
        private decimal DrvMax => CurrentDevice()?.DrvMax ?? 0m;   // 0 = keine Grenze

        /// <summary>DRV aus der Profildatei -&gt; Wert fuer das gewaehlte Geraet.</summary>
        private decimal EffectiveDrv(decimal profileDrv) => Math.Max(NudDrv.Minimum, Math.Min(DrvMax == 0 ? NudDrv.Maximum : DrvMax, profileDrv + DrvDelta));

        /// <summary>Gegenrichtung fuer "Save". Unveraendert uebernommene (auch begrenzte) Werte behalten den Profilwert.</summary>
        private decimal ProfileDrv(ProfileValues stored) => stored != null && NudDrv.Value == EffectiveDrv(stored.Drv)
            ? stored.Drv : Math.Max(-80m, Math.Min(10m, NudDrv.Value - DrvDelta));

        private ProfileValues ActiveStoredProfile()
        {
            if (_activeProfileMode == null || CurrentEncoderName() == null) return null;
            _profileSettings.Profiles.TryGetValue(PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, CurrentTemplateKey()), out var stored);
            return stored;
        }

        /// <summary>Den Regler auf den DRV des gewaehlten Profils zurueckstellen (mit DEV_DrvDelta und DEV_DrvMax).</summary>
        private bool ResetDrvToProfile()
        {
            var stored = ActiveStoredProfile();
            if (stored == null) return false;
            tbPower.Value = (int)Math.Round(EffectiveDrv(stored.Drv) * 10);
            return true;
        }

        /// <summary>Nur den DRV in das gewaehlte Profil speichern, alle anderen Werte der Datei bleiben. Wie bei "Store
        /// Profile" steht ein geaendertes Profil danach auf "In work".</summary>
        private bool StoreDrvInProfile()
        {
            var stored = ActiveStoredProfile();
            if (stored == null) return false;
            var values = Newtonsoft.Json.JsonConvert.DeserializeObject<ProfileValues>(Newtonsoft.Json.JsonConvert.SerializeObject(stored));
            values.Drv = ProfileDrv(stored);
            if (values.Drv == stored.Drv) { ShowStored(); return true; }   // steht schon so im Profil
            values.Status = ProfileValues.States[1];
            string key = PlutoProfileSettings.Key(_activeProfileMode, _activeProfileSr, CurrentTemplateKey());
            if (!StoreProfile(key, values)) return false;
            Log.Information("Profil {Key}: DRV {Drv} gespeichert", key, values.Drv);
            _profileBaseline[NudDrv] = FieldValue(NudDrv);
            UpdateFieldChanged(NudDrv);
            ShowStoredNote();
            RefreshProfileLabels();
            ShowStored();
            return true;
        }

        private Label _lblStored;
        private Timer _storedTimer;

        /// <summary>Rotes "stored" neben "Power [dBm]", nach dem Speichern 2 s sichtbar.</summary>
        private void BuildStoredHint(Control parent, int left, int top)
        {
            _lblStored = new Label { Text = "stored", Left = left, Top = top, Width = 60, Height = 18, ForeColor = StoredColor, Visible = false };
            parent.Controls.Add(_lblStored);
            _lblStored.BringToFront();
            _storedTimer = new Timer { Interval = 2000 };
            _storedTimer.Tick += (s, e) => { _storedTimer.Stop(); _lblStored.Visible = false; };
            Disposed += (s, e) => _storedTimer.Dispose();
        }

        private static readonly Color StoredColor = Color.FromArgb(255, 90, 90);

        /// <summary>Rueckmeldung nach dem Speichern eines Profils, in beiden Ansichten.</summary>
        private void ShowStored()
        {
            _compact?.ShowStored();
            if (_lblStored == null) return;
            _lblStored.Visible = true;
            _storedTimer.Stop();
            _storedTimer.Start();
        }

        private void BuildDrvDeltaRows(GroupBox grpDev)
        {
            _nudDrvDelta = AddNumRow(grpDev, "DRV delta [dB]", -40, 40, 0, 1);
            _nudDrvDelta.Increment = 0.5m;
            _nudDrvMax = AddNumRow(grpDev, "DRV max [dBm]", -80, 0, 0, 1);
            _nudDrvMax.Increment = 0.5m;
            UseExactWheelStep(_nudDrvDelta);
            UseExactWheelStep(_nudDrvMax);
            _nudDrvDelta.ValueChanged += (s, e) => OnDrvSettingsChanged();
            _nudDrvMax.ValueChanged += (s, e) => OnDrvSettingsChanged();
            Tip(_nudDrvDelta, "DEV_DrvDelta\nAdded to the DRV of every profile, for this device only. The profile files are not changed.");
            Tip(_nudDrvMax, "DEV_DrvMax\nA profile never sets more than this on this device (0 = no limit). You can still go higher by hand, up to 0 dB.");
            _netTip.SetToolTip(tbPower, "tx/gain of the device: 0 dB is its maximum");
        }

        private void Tip(NumericUpDown nud, string text)
        {
            _netTip.SetToolTip(nud, text);
            foreach (Control child in nud.Controls) _netTip.SetToolTip(child, text);
        }

        private void ShowDrvSettings(DeviceEntry d)
        {
            if (_nudDrvDelta == null) return;
            bool loading = _loadingDevice;
            _loadingDevice = true;
            SetNud(_nudDrvDelta, d.DrvDelta);
            SetNud(_nudDrvMax, d.DrvMax);
            _loadingDevice = loading;
        }

        private void OnDrvSettingsChanged()
        {
            var d = CurrentDevice();
            if (_loadingDevice || d == null) return;
            d.DrvDelta = _nudDrvDelta.Value;
            d.DrvMax = _nudDrvMax.Value;
            _localSettingsManager.SaveSettings(_localSettings);
            Log.Information("Geraet {Name}: DRV delta = {Delta}, max = {Max}", d.Name, d.DrvDelta, d.DrvMax);
            ApplyDeviceDrv();
        }

        /// <summary>Nach Geraetewechsel oder geaenderten Werten: DRV des gewaehlten Profils neu rechnen (geht live ans Geraet).</summary>
        private void ApplyDeviceDrv()
        {
            var stored = ActiveStoredProfile();
            if (stored != null)
            {
                SetNud(NudDrv, EffectiveDrv(stored.Drv));
                _profileBaseline[NudDrv] = FieldValue(NudDrv);
                UpdateFieldChanged(NudDrv);
            }
            ShowDrvLimit();
        }

        /// <summary>Von Hand ueber DRV max: Wert am Power-Regler rot.</summary>
        private void ShowDrvLimit()
        {
            if (lblPowerValue == null) return;
            bool above = DrvMax != 0 && tbPower.Value / 10m > DrvMax;
            lblPowerValue.ForeColor = above ? Color.FromArgb(255, 90, 90) : ThemeAccent;
        }

        private void BtnSetDrvDelta_Click(object sender, EventArgs e)
        {
            var d = CurrentDevice();
            var stored = ActiveStoredProfile();
            if (d == null || stored == null)
            {
                MessageBox.Show(this, "Pick a profile first, then set the power that suits your station.", "DRV delta", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            decimal now = NudDrv.Value;
            decimal delta = Math.Max(_nudDrvDelta.Minimum, Math.Min(_nudDrvDelta.Maximum, now - stored.Drv));
            string Db(decimal value) => value.ToString("0.0", CultureInfo.InvariantCulture);
            string text = "Profile DRV " + Db(stored.Drv) + " dBm, set now " + Db(now) + " dBm.\n\nUse " + Db(delta)
                + " dB as DRV delta for all profiles on \"" + d.Name + "\"?";
            if (d.DrvMax != 0 && now > d.DrvMax)
                text += "\n\nNote: this is above DRV max (" + Db(d.DrvMax) + " dBm), profiles stay limited to it.";
            if (MessageBox.Show(this, text, "DRV delta", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _nudDrvDelta.Value = delta;   // speichert und wendet an (OnDrvSettingsChanged)
        }
    }
}
