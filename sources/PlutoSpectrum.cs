using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using WebSocketSharp;
using Serilog;

namespace DH1RK
{
    /// <summary>
    /// The reception spectrum of the QO-100 wideband transponder: 922 values of 16 bit over 10490.5 - 10499.5 MHz per picture.
    /// It comes from the BATC / AMSAT-UK server. While that delivers nothing for 15 s, a fallback with the same protocol is used
    /// (OpenReceiver with a WB SDR on this PC, or a bridge), until BATC delivers again (#29). A value of 0 means: the fallback
    /// receiver does not see this part of the band.
    /// </summary>
    internal sealed class QoSpectrumSource
    {
        private const string BatcUrl = "wss://eshail.batc.org.uk/wb/fft";
        private const int SilentSeconds = 15;

        private sealed class Feed
        {
            public WebSocket Socket;
            public string Url;
            public DateTime Tried = DateTime.MinValue;
            public DateTime Data = DateTime.MinValue;

            public bool Delivers => (DateTime.UtcNow - Data).TotalSeconds < SilentSeconds;
        }

        private readonly Feed _batc = new Feed(), _fallback = new Feed();
        private readonly Func<string> _fallbackUrl;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        private DateTime _started;

        /// <summary>"Auto": BATC, the fallback while BATC is silent. "BATC" or "Fallback": only that one.</summary>
        public string Mode { get; private set; } = "Auto";

        /// <summary>A picture arrived; the second value tells whether it is one of the fallback. Raised on a worker thread.</summary>
        public Action<ushort[], bool> OnData;
        /// <summary>Once a second on the UI thread: does anything deliver, and is it the fallback?</summary>
        public Action<bool, bool> OnState;

        public QoSpectrumSource(Func<string> fallbackUrl)
        {
            _fallbackUrl = fallbackUrl;
            _timer.Tick += (s, e) => Check();
        }

        public void Start()
        {
            _started = DateTime.UtcNow;
            _timer.Start();
            Check();
        }

        public void SetMode(string mode)
        {
            Mode = mode == "BATC" || mode == "Fallback" ? mode : "Auto";
            Close(_batc);
            Close(_fallback);
            _batc.Tried = _fallback.Tried = DateTime.MinValue;
            _started = DateTime.UtcNow;
            if (_timer.Enabled) Check();
        }

        public void Stop()
        {
            _timer.Stop();
            Close(_batc);
            Close(_fallback);
        }

        private void Check()
        {
            if (Mode != "Fallback") Ensure(_batc, BatcUrl);
            string url = (_fallbackUrl() ?? "").Trim();
            bool batcSilent = !_batc.Delivers && (DateTime.UtcNow - _started).TotalSeconds >= SilentSeconds;
            if ((Mode == "Fallback" || Mode == "Auto" && batcSilent) && url.Length > 0) Ensure(_fallback, url);
            else Close(_fallback);
            OnState?.Invoke(_batc.Delivers || _fallback.Delivers, !_batc.Delivers && _fallback.Delivers);
        }

        /// <summary>Connects, and connects again when nothing has come for 15 s.</summary>
        private void Ensure(Feed feed, string url)
        {
            var now = DateTime.UtcNow;
            if (feed.Socket != null && feed.Url == url
                && (now - feed.Tried).TotalSeconds < SilentSeconds || feed.Socket != null && feed.Url == url && feed.Delivers) return;
            Close(feed);
            feed.Tried = now;
            feed.Url = url;
            WebSocket socket;
            try { socket = new WebSocket(url, "fft_m0dtslivetune"); }
            catch (ArgumentException ex) { Log.Debug("Spectrum: {Url}: {Error}", url, ex.Message); return; }
            socket.OnMessage += (s, e) => NewData(feed, socket, e.RawData);
            socket.OnError += (s, e) => Log.Debug("Spectrum: {Url}: {Error}", url, e.Message);
            feed.Socket = socket;
            System.Threading.Tasks.Task.Run(() => socket.Connect());
        }

        private static void Close(Feed feed)
        {
            var socket = feed.Socket;
            if (socket == null) return;
            feed.Socket = null;
            feed.Data = DateTime.MinValue;
            System.Threading.Tasks.Task.Run(() => { try { socket.Close(); } catch { /* already gone */ } });
        }

        private void NewData(Feed feed, WebSocket socket, byte[] data)
        {
            if (feed.Socket != socket || data == null || data.Length < 8) return;
            feed.Data = DateTime.UtcNow;
            bool fallback = feed == _fallback;
            if (fallback && _batc.Delivers) return;
            var fft = new ushort[data.Length / 2];
            for (int i = 0; i < fft.Length; i++)
                fft[i] = BitConverter.ToUInt16(data, i * 2);
            OnData?.Invoke(fft, fallback);
        }
    }

    /// <summary>Ein Eintrag aus der echten "Freq-Channel"-Dropdown des Pluto-Controllers
    /// (pluto.php, Formularfeld "channel") - z.B. "500KS9 (2407.25 / 10496.75)" = Uplink/Downlink.
    /// Exportiert nach sources/pluto_channels.txt (siehe info/pluto_channel_list.txt).</summary>
    internal class PlutoChannelEntry
    {
        public string Id;              // z.B. "500KS9"
        public int SymbolRateKs;
        public int Index;
        public double UplinkMHz;
        public double DownlinkMHz;
        public string ComboValue;      // z.B. "2405.25-2000KS2" - so wie im "channel"-Feld erwartet
    }

    internal static class PlutoChannelList
    {
        private static readonly Regex DisplayRegex = new Regex(@"^(\d+)KS(\d+)\s*\(([\d.]+)\s*/\s*([\d.]+)\)$");

        public static List<PlutoChannelEntry> Load(string path)
        {
            var list = new List<PlutoChannelEntry>();
            try
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    var parts = line.Split(new[] { '|' }, 2);
                    if (parts.Length != 2) continue;
                    var m = DisplayRegex.Match(parts[1].Trim());
                    if (!m.Success) continue; // ueberspringt "Custom"
                    list.Add(new PlutoChannelEntry
                    {
                        SymbolRateKs = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                        Index = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                        UplinkMHz = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
                        DownlinkMHz = double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture),
                        Id = $"{m.Groups[1].Value}KS - CH {m.Groups[2].Value}",
                        ComboValue = parts[0].Trim(),
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("PlutoChannelList.Load({0}) fehlgeschlagen: {1}", path, ex.Message);
            }
            return list;
        }
    }

    /// <summary>Ergebnis eines Klicks auf Spektrum oder Kanal-Leiste.</summary>
    internal class PlutoChannelSelection
    {
        public double UplinkMHz;
        public double DownlinkMHz;
        public double FineTuneKHz;
        public string ChannelLabel;

        /// <summary>Exakter Wert fuer das "channel"-Dropdown des echten Pluto-Modulator-Formulars
        /// (z.B. "2405.25-2000KS2") - null bei Freihand-Klicks (dort muss "Custom" gewaehlt werden,
        /// sonst ueberschreibt das Geraet die manuell gesetzte Freq wieder mit dem alten Kanal-Preset).</summary>
        public string ComboValue;
    }

    /// <summary>Ein Kanal-"Slot" in der Leiste: mehrere SR (z.B. 500/333/250 KS) teilen sich dieselbe
    /// Downlink-Position im Bandplan - deshalb eine Zelle pro Position, nicht pro SR.</summary>
    internal class SpectrumCell
    {
        public double DownlinkMHz;
        public double UplinkMHz;
        public int Row;
        public List<PlutoChannelEntry> Entries = new List<PlutoChannelEntry>();

        /// <summary>Von PlutoSpectrumWidget.RecomputeLayout() gesetzt - bandbreitenbasierte Breite,
        /// aber auf den Abstand zu den Nachbarzellen in derselben Zeile begrenzt (verhindert
        /// Ueberlappung z.B. bei den zwei dicht benachbarten 2000/1500/1000-KS-Zellen). Links/rechts
        /// getrennt, damit einzelne Zellen (siehe RecomputeLayout()) per Hand nachgezogen werden koennen,
        /// ohne symmetrisch um die Mittenfrequenz zu wachsen.</summary>
        public float LeftHalfWidthPx;
        public float RightHalfWidthPx;

        /// <summary>Wie LeftHalfWidthPx/RightHalfWidthPx, aber OHNE den 9px-Mindestwert fuer die
        /// Klickbarkeit/Sichtbarkeit kleiner Zellen (z.B. 125/66/33KS) - nur fuer IsOccupied() benutzt,
        /// damit die Belegungspruefung nicht breiter sucht, als der Kanal tatsaechlich Bandbreite hat
        /// (sonst falsche Treffer bei schmalen Nachbarzellen, siehe info/Spectrum3_problem.png).</summary>
        public float LeftOccupancyHalfWidthPx;
        public float RightOccupancyHalfWidthPx;
    }

    /// <summary>
    /// Live-Spektrum (oben) + Kanal-Leiste (unten) fuer den QO-100-WB-Transponder. Eigene, schlanke
    /// Nachbildung von open_tuner's BATCSpectrum.cs - ohne Callsign-Erkennung, dafuer mit einfacher
    /// Belegungs-Ampel je Kanal-Slot (Ueberwachung: ist hier schon eine Station aktiv?) und Klick zum
    /// direkten Setzen der Pluto-Sendefrequenz. Kanal-Daten kommen aus der echten "Freq-Channel"-Liste
    /// des Pluto-Controllers (pluto_channels.txt), gruppiert in 3 Zeilen nach SR-Groesse:
    /// grob (2000/1500/1000), mittel (500/333/250), fein (125/66/33).
    /// </summary>
    internal class PlutoSpectrumWidget
    {
        private const double StartFreqMHz = 10490.5;
        private const double SpanMHz = 9.0;

        /// <summary>Bandplan: oberhalb dieser Downlink-Frequenz kein 500 KS und mehr (gestrichelte Linie in beiden
        /// Spektren, PTT gesperrt, siehe PlutoForm.BandPlanLock).</summary>
        public const double No500KsAboveMHz = 10497.0;
        /// <summary>Strich und Luecke dieser Linie (in Linienbreiten): doppelt so viele Luecken wie DashStyle.Dash.</summary>
        public static readonly float[] LimitDash = { 1f, 1f };
        private const int RowHeight = 26;

        /// <summary>Jede Zeile-0/Zeile-1-Position liegt exakt auf dem 125KS-Raster (0.25MHz-Vielfache
        /// ab 10492.75) - z.B. Zeile-0-Box 3 (10496.25 MHz) ist dieselbe Frequenz wie 125KS-CH15. Die
        /// Belegungspruefung nutzt daher fuer JEDE Zelle - unabhaengig von ihrer eigenen SR - dieselbe
        /// feine, 125KS-grosse Fensterbreite statt einer von der (oft viel groesseren) eigenen SR
        /// abgeleiteten: die feinste Granularitaet ist die praezideste Antwort auf "ist GENAU hier ein
        /// Traeger", eine breitere Zeile-0/1-Zelle braucht dafuer keine eigene, breitere Suche (die
        /// sonst leicht auf einen ganz anderen, nur zufaellig nahen Traeger anschlaegt - siehe
        /// info/SpectrumUsageNok1.png: Zeile-0-Box 3 1 MHz vom echten Traeger entfernt trotzdem rot).</summary>
        private const int FinestTierSymbolRateKs = 125;

        private static readonly string[] RowNames = { "Wide", "Typical", "Narrow" };

        private static readonly int[][] RowTiers =
        {
            new[] { 2000, 1500, 1000 },
            new[] { 500, 333, 250 },
            new[] { 125, 66, 33 },
        };

        private readonly PictureBox _pic;
        private readonly Control _frame;
        private readonly List<SpectrumCell> _cells;
        private readonly QoSpectrumSource _source;
        private bool _fallback;        // the picture comes from the fallback, not from BATC
        private ushort[] _fft;
        private DateTime _fftAt;
        private const int NarrowRow = 1;           // the row 500/333/250 KS
        private const int StaleSeconds = 10;       // without new data for this long the occupancy is not known
        private Bitmap _bmp;

        private static readonly Color SpectrumTop = Color.FromArgb(255, 4, 16, 28);
        private static readonly Color SpectrumBottom = Color.FromArgb(255, 14, 70, 105);
        private static readonly Color SpectrumFill = Color.FromArgb(120, 205, 215, 222);

        // Maus-Strich (graue Linie wie die RX-Trennlinie in OpenTuner, senkrecht): rastet auf den Kanal unter der Maus in der
        // Kanal-Leiste ein, im Spektrum und in Luecken auf den naechsten 125KS-Kanal. Die Schattierung hat die Breite des Kanalbalkens,
        // mindestens die eines 125KS-Kanals.
        private SpectrumCell _hoverCell;

        private SpectrumCell Resolve(int x, int y)
        {
            int specH = _pic.Height - StripHeight;
            if (y > specH)
            {
                int row = (y - specH) / RowHeight;
                foreach (var cell in _cells)
                {
                    if (cell.Row != row) continue;
                    float cx = FreqToX(cell.DownlinkMHz);
                    if (x >= cx - cell.LeftHalfWidthPx && x <= cx + cell.RightHalfWidthPx) return cell;
                }
            }
            SpectrumCell best = null;
            float bestDist = float.MaxValue;
            foreach (var cell in _cells)
            {
                if (cell.Entries[0].SymbolRateKs != FinestTierSymbolRateKs) continue;
                float d = Math.Abs(FreqToX(cell.DownlinkMHz) - x);
                if (d < bestDist) { bestDist = d; best = cell; }
            }
            return best != null && bestDist <= 0.25 / SpanMHz * _pic.Width ? best : null;
        }

        /// <summary>Breite eines 125KS-Kanalbalkens in Pixeln (Mindestbreite von Strich-Schattierung und Marker).</summary>
        private float MinShadePx()
        {
            var c = _cells.FirstOrDefault(x => x.Entries[0].SymbolRateKs == FinestTierSymbolRateKs);
            return c == null ? 9 : c.LeftHalfWidthPx + c.RightHalfWidthPx;
        }

        private void DrawMouseLine(Graphics g, int specH)
        {
            var cell = _hoverCell;
            if (cell == null) return;
            float x = FreqToX(cell.DownlinkMHz);
            float w = Math.Max(cell.LeftHalfWidthPx + cell.RightHalfWidthPx, MinShadePx());
            using (var shade = new SolidBrush(Color.FromArgb(45, 200, 200, 200)))
                g.FillRectangle(shade, x - w / 2, 0, w, specH);
            using (var pen = new Pen(Color.FromArgb(200, 123, 123, 123)))
                g.DrawLine(pen, x, 0, x, _pic.Height);
            string text = cell.DownlinkMHz.ToString("0.000", CultureInfo.InvariantCulture);
            using (var font = new Font("Segoe UI Semibold", 9))
            {
                var size = g.MeasureString(text, font);
                float lx = x + w / 2 + 4 + size.Width > _pic.Width ? x - w / 2 - 4 - size.Width : x + w / 2 + 4;
                g.DrawString(text, font, Brushes.White, lx, specH - size.Height - 2);
            }
        }
        private double? _markerMHz;
        private string _markerLabel;

        /// <summary>Senkrechter Marker fuer den gewaehlten Sendekanal (Downlink-Frequenz, belegte Bandbreite); null = keiner.</summary>
        public void SetTxMarker(double? downlinkMHz, string channelLabel)
        {
            _markerMHz = downlinkMHz;
            _markerLabel = channelLabel;
            Render();
        }

        private void DrawTxMarker(Graphics g, int specH)
        {
            if (_markerMHz == null) return;
            float x = FreqToX(_markerMHz.Value);
            // Breite des gewaehlten Kanalbalkens (Label z.B. "125KS - CH 11"), mindestens ein 125KS-Balken
            var cell = _cells.FirstOrDefault(c => Math.Abs(c.DownlinkMHz - _markerMHz.Value) < 0.01 && c.Entries[0].Id == _markerLabel);
            float w = Math.Max(cell == null ? 0 : cell.LeftHalfWidthPx + cell.RightHalfWidthPx, MinShadePx());
            using (var band = new SolidBrush(Color.FromArgb(55, 255, 140, 0)))
                    g.FillRectangle(band, x - w / 2, 0, w, specH);
            using (var pen = new Pen(Color.Orange, 1.5f))
                g.DrawLine(pen, x, 0, x, specH);

            string text = _markerMHz.Value.ToString("0.000", CultureInfo.InvariantCulture);
            double? dbb = _transmitSr > 0 ? Dbb(_markerMHz.Value, _transmitSr) : null;
            if (dbb.HasValue) text += "   " + dbb.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " dBb";
            using (var font = new Font("Segoe UI Semibold", 9))
            {
                var size = g.MeasureString(text, font);
                float lx = Math.Max(2, Math.Min(_pic.Width - size.Width - 2, x - size.Width / 2));
                var box = new RectangleF(lx, 14, size.Width, size.Height);
                using (var b = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
                    g.FillRectangle(b, box);
                g.DrawString(text, font, dbb.HasValue && _transmitSr >= 500 && dbb.Value > OverPowerDbb ? Brushes.Red : Brushes.Orange, box.X, box.Y);
            }
        }

        private int StripHeight => RowHeight * RowTiers.Length + 4;

        public event Action<PlutoChannelSelection> ChannelSelected;

        public PlutoSpectrumWidget(PictureBox pic, Control frame, string channelListPath, Func<string> fallbackUrl)
        {
            _source = new QoSpectrumSource(fallbackUrl);
            _pic = pic;
            _frame = frame;
            _cells = BuildCells(PlutoChannelList.Load(channelListPath));

            _pic.MouseClick += Pic_MouseClick;
            _pic.MouseMove += (s, e) => { RecomputeLayout(); var c = Resolve(e.X, e.Y); if (c != _hoverCell) { _hoverCell = c; Render(); } };
            _pic.MouseLeave += (s, e) => { _hoverCell = null; Render(); };
            _pic.SizeChanged += (s, e) => Render();

            // CheckForIllegalCrossThreadCalls ist app-weit deaktiviert (PlutoForm-Konstruktor) - direkte
            // Zuweisung aus dem WebSocket-Hintergrundthread ist hier bewusst wie im Rest der App gehalten.
            _source.OnData = (data, fallback) => { _fft = data; _fallback = fallback; _fftAt = DateTime.UtcNow; Render(); };
            // the 1px frame around the spectrum shows the connection: green BATC, orange fallback, red nothing
            _source.OnState = (delivers, fallback) => _frame.BackColor = !delivers ? Color.Red : fallback ? Color.Orange : Color.LimeGreen;
            _source.Start();
        }

        public void Stop() => _source.Stop();

        // ---- fuer die Kompaktansicht (PlutoCompact.cs) ----
        public ushort[] Fft => _fft;
        public bool Fallback => _fallback;

        /// <summary>"Auto", "BATC" or "Fallback". The old picture goes at once: it says nothing about the new source.</summary>
        public void SetSource(string mode)
        {
            _source.SetMode(mode);
            _fft = null;
            _fallback = false;
            Render();
        }
        public double StartMHz => StartFreqMHz;
        public double SpanMHzTotal => SpanMHz;

        private static int RowOf(double symbolRateKs) => symbolRateKs >= 1000 ? 0 : symbolRateKs >= 250 ? 1 : 2;

        /// <summary>Die Kanaele im Raster dieser Symbolrate, benannt wie "333KS9".</summary>
        public List<SpectrumChannel> Channels(double symbolRateKs)
        {
            int row = RowOf(symbolRateKs);
            return _cells.Where(c => c.Row == row).OrderBy(c => c.DownlinkMHz).Select(c =>
            {
                var entry = c.Entries.FirstOrDefault(e => e.SymbolRateKs == (int)symbolRateKs) ?? c.Entries.Last();
                return new SpectrumChannel { DownlinkMHz = c.DownlinkMHz, UplinkMHz = c.UplinkMHz, Name = entry.SymbolRateKs + "KS" + entry.Index };
            }).ToList();
        }

        /// <summary>Der Kanal, wie ihn ein Klick merken wuerde, ohne ihn zu waehlen.</summary>
        public LastChannelInfo ChannelInfo(double symbolRateKs, double downlinkMHz)
        {
            int row = RowOf(symbolRateKs);
            var cell = _cells.FirstOrDefault(c => c.Row == row && Math.Abs(c.DownlinkMHz - downlinkMHz) < 0.01);
            return cell == null ? null : new LastChannelInfo
            {
                ComboValue = cell.Entries[0].ComboValue,
                UplinkMHz = cell.UplinkMHz,
                DownlinkMHz = cell.DownlinkMHz,
                ChannelLabel = cell.Entries[0].Id,
            };
        }

        /// <summary>Wie ein Klick auf den Kanal in der Leiste des Hauptfensters.</summary>
        public void SelectChannel(double symbolRateKs, double downlinkMHz)
        {
            int row = RowOf(symbolRateKs);
            var cell = _cells.FirstOrDefault(c => c.Row == row && Math.Abs(c.DownlinkMHz - downlinkMHz) < 0.01);
            if (cell != null) Select(cell);
        }

        // ---- Pegel gegen die Bake (dBb), gerechnet wie in OpenReceiver (signal.CalcDbb) ----
        private const double UnitsPerDb = 65536.0 * 0.052778;
        private const int SignalThresholdUnits = 16000;              // darunter ist da kein Signal
        private const double BeaconFromMHz = 10491.0, BeaconToMHz = 10492.0;   // das flache Dach der Bake
        /// <summary>Ab diesem Pegel ist ein Signal ab 500 KS zu stark ("over power", wie OpenReceiver).</summary>
        public const double OverPowerDbb = -0.71;

        private double _transmitSr;   // > 0: es wird gesendet, der Pegel steht am Marker

        public void SetTransmit(bool onAir, double symbolRateKs) => _transmitSr = onAir ? symbolRateKs : 0;

        private double MeanUnits(double fromMHz, double toMHz)
        {
            int n = _fft.Length;
            int first = Math.Max(0, (int)Math.Round((fromMHz - StartFreqMHz) / SpanMHz * (n - 1)));
            int last = Math.Min(n - 1, (int)Math.Round((toMHz - StartFreqMHz) / SpanMHz * (n - 1)));
            double sum = 0;
            for (int i = first; i <= last; i++)
            {
                if (_fft[i] == 0) return 0;     // not received: no level
                sum += _fft[i];
            }
            return last >= first ? sum / (last - first + 1) : 0;
        }

        /// <summary>Pegel des Signals auf dieser Frequenz gegen die Bake in dB; null ohne Bake, ohne Signal oder ohne Daten.
        /// Gemittelt wird ueber die Mitte der Bandbreite, die Flanken zaehlen nicht.</summary>
        public double? Dbb(double downlinkMHz, double symbolRateKs)
        {
            if (!HasOccupancy) return null;
            double half = symbolRateKs / 1000.0 * 0.3;
            double beacon = MeanUnits(BeaconFromMHz, BeaconToMHz), signal = MeanUnits(downlinkMHz - half, downlinkMHz + half);
            return beacon > SignalThresholdUnits && signal > SignalThresholdUnits ? (signal - beacon) / UnitsPerDb : (double?)null;
        }

        /// <summary>True while the spectrum delivers data: only then the red fields say anything.</summary>
        public bool HasOccupancy => _fft != null && _pic.Width > 0 && (DateTime.UtcNow - _fftAt).TotalSeconds < StaleSeconds;

        /// <summary>The red field which a transmission on this frequency and symbol rate would overlap (PTT lock, #7), or null.
        /// Red fields of the finest and of the 500/333/250 KS row count. The wide row does not: it turns red from a narrow
        /// signal at its centre and would lock 2 MHz; a signal inside a wide channel is found by the finest row.</summary>
        public string OccupiedBy(double downlinkMHz, double symbolRateKs)
        {
            if (!HasOccupancy) return null;
            RecomputeLayout();
            double half = symbolRateKs / 2000.0;
            foreach (var cell in _cells.Where(c => c.Row >= NarrowRow).OrderBy(c => c.Row))
            {
                double cellHalf = cell.Entries[0].SymbolRateKs / 2000.0;
                if (Math.Abs(cell.DownlinkMHz - downlinkMHz) >= half + cellHalf - 0.001) continue;   // neighbours only touch
                if (IsOccupied(cell)) return cell.Entries[0].Id + " (" + cell.DownlinkMHz.ToString("0.000", CultureInfo.InvariantCulture) + ")";
            }
            return null;
        }

        /// <summary>Gruppiert die Kanal-Liste in 3 Zeilen; Eintraege mit (fast) identischer
        /// Downlink-Position innerhalb derselben Zeile teilen sich eine Zelle (z.B. 500KS9/333KS9/250KS9).</summary>
        private static List<SpectrumCell> BuildCells(List<PlutoChannelEntry> entries)
        {
            var cells = new List<SpectrumCell>();
            for (int row = 0; row < RowTiers.Length; row++)
            {
                var tierEntries = entries.Where(e => RowTiers[row].Contains(e.SymbolRateKs));
                var groups = tierEntries.GroupBy(e => Math.Round(e.DownlinkMHz, 2));
                var rowCells = groups.Select(g => new SpectrumCell
                {
                    DownlinkMHz = g.Key,
                    UplinkMHz = g.First().UplinkMHz,
                    Row = row,
                    Entries = g.OrderByDescending(e => e.SymbolRateKs).ToList(),
                }).OrderBy(c => c.DownlinkMHz).ToList();

                cells.AddRange(rowCells);
            }
            return cells;
        }

        private float FreqToX(double downlinkMHz) => (float)((downlinkMHz - StartFreqMHz) / SpanMHz * _pic.Width);
        private double XToDownlinkFreq(float x) => StartFreqMHz + x / Math.Max(1, _pic.Width) * SpanMHz;

        /// <summary>Berechnet je Zeile die bandbreitenbasierte Zellbreite und begrenzt sie zusaetzlich
        /// auf den halben Abstand zu den Nachbarzellen, damit sich eng benachbarte Zellen (z.B. die
        /// beiden 2000/1500/1000-KS-Zellen in Zeile 0) nicht ueberlappen.</summary>
        private void RecomputeLayout()
        {
            for (int row = 0; row < RowTiers.Length; row++)
            {
                var rowCells = _cells.Where(c => c.Row == row).OrderBy(c => c.DownlinkMHz).ToList();
                for (int i = 0; i < rowCells.Count; i++)
                {
                    var cell = rowCells[i];
                    // wie BATCSpectrum.cs: SR-Bandbreite (breitester Mitbewohner der Zelle) mit 1.35
                    // Rolloff-Faktor auf Pixel umgerechnet - NUR fuer die sichtbare Box (etwas Luft
                    // macht die Kaestchen besser lesbar/klickbar).
                    int widestSr = cell.Entries[0].SymbolRateKs;
                    double widthMHz = widestSr * 1000.0 * 1.35 / 1e6;
                    float hw = (float)Math.Max(9, widthMHz / SpanMHz * _pic.Width / 2.0);

                    // Fuer die Belegungspruefung IMMER die feine 125KS-Breite nutzen, nicht die eigene
                    // (oft viel groessere) SR der Zelle - siehe FinestTierSymbolRateKs oben.
                    double occupancyWidthMHz = FinestTierSymbolRateKs * 1000.0 / 1e6;
                    float hwRaw = (float)(occupancyWidthMHz / SpanMHz * _pic.Width / 2.0);

                    if (i > 0)
                    {
                        float gapPx = (FreqToX(cell.DownlinkMHz) - FreqToX(rowCells[i - 1].DownlinkMHz)) / 2f;
                        float clamp = Math.Max(4, gapPx - 1);
                        hw = Math.Min(hw, clamp);
                        hwRaw = Math.Min(hwRaw, clamp);
                    }
                    if (i < rowCells.Count - 1)
                    {
                        float gapPx = (FreqToX(rowCells[i + 1].DownlinkMHz) - FreqToX(cell.DownlinkMHz)) / 2f;
                        float clamp = Math.Max(4, gapPx - 1);
                        hw = Math.Min(hw, clamp);
                        hwRaw = Math.Min(hwRaw, clamp);
                    }
                    cell.LeftHalfWidthPx = hw;
                    cell.RightHalfWidthPx = hw;
                    cell.LeftOccupancyHalfWidthPx = Math.Max(1, hwRaw);
                    cell.RightOccupancyHalfWidthPx = Math.Max(1, hwRaw);

                    // Manuell per Augenmass nachgezogen (Screenshot info/Spectrum1.png): die 1. (linke)
                    // Box der 2000/1500/1000KS-Zeile sitzt sonst nicht buendig auf den Zellgrenzen der
                    // Zeile darunter - links 5px frueher beginnen, rechts 6px spaeter enden lassen.
                    if (row == 0 && i == 0)
                    {
                        cell.LeftHalfWidthPx += 6;
                        cell.RightHalfWidthPx += 6;
                    }
                    // Letzte (rechteste) Box der 500/333/250KS-Zeile - rechts 2px kleiner (Augenmass).
                    if (row == 1 && i == rowCells.Count - 1)
                    {
                        cell.RightHalfWidthPx -= 2;
                    }
                }
            }
        }

        private void Render()
        {
            // OnData kommt vom WebSocket-Thread: Bitmap-Tausch und Layout muessen auf dem UI-Thread
            // laufen, sonst wird die alte Bitmap waehrend OnPaint entsorgt ("Objekt wird bereits verwendet").
            if (_pic.IsDisposed) return;
            if (_pic.InvokeRequired)
            {
                try { _pic.BeginInvoke((Action)Render); } catch (InvalidOperationException) { }
                return;
            }
            if (_pic.Width <= 0 || _pic.Height <= 0) return;

            RecomputeLayout();
            var bmp = new Bitmap(_pic.Width, _pic.Height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                int specH = _pic.Height - StripHeight;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                // wie OpenTuner (SmartSDR-Panadapter): Verlauf dunkelblau -> hellblau, feines Raster, MHz-Beschriftung oben
                using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, _pic.Width, Math.Max(1, specH)), SpectrumTop, SpectrumBottom, 90f))
                    g.FillRectangle(bg, 0, 0, _pic.Width, specH);
                using (var gridPen = new Pen(Color.FromArgb(45, 190, 220, 240)))
                using (var labelFont = new Font("Segoe UI Semibold", 8))
                using (var labelFmt = new StringFormat { Alignment = StringAlignment.Center })
                {
                    for (int mhz = (int)Math.Ceiling(StartFreqMHz); mhz < StartFreqMHz + SpanMHz; mhz++)
                    {
                        float x = FreqToX(mhz);
                        g.DrawLine(gridPen, x, 0, x, specH);
                        g.DrawString(mhz.ToString(CultureInfo.InvariantCulture), labelFont, Brushes.LightGray, x, 1, labelFmt);
                    }
                    for (int row = 1; row < 8; row++)
                        g.DrawLine(gridPen, 0, specH * row / 8f, _pic.Width, specH * row / 8f);
                }

                if (_fft != null && _fft.Length > 2)
                {
                    int n = _fft.Length;
                    ushort max = Math.Max((ushort)1, _fft.Max());
                    var pts = new PointF[n - 2];
                    for (int i = 1; i < n - 1; i++)
                    {
                        float x = (float)i / (n - 1) * _pic.Width;
                        float amp = _fft[i] / (float)max;
                        float y = specH - amp * specH + specH / 8f;   // eine horizontale Rasterzeile (1/8) nach unten verschoben
                        pts[i - 1] = new PointF(x, y);
                    }
                    // Flaeche unter der Kurve transluzent grau, die Kurve selbst als helle Linie
                    var area = new PointF[pts.Length + 2];
                    float baseY = specH + specH / 8f;
                    area[0] = new PointF(pts[0].X, baseY);
                    Array.Copy(pts, 0, area, 1, pts.Length);
                    area[area.Length - 1] = new PointF(pts[pts.Length - 1].X, baseY);
                    using (var fill = new SolidBrush(SpectrumFill))
                        g.FillPolygon(fill, area);
                    using (var pen = new Pen(Color.FromArgb(240, 245, 248, 250), 1.2f))
                        g.DrawLines(pen, pts);
                }

                DrawUnseen(g, specH);
                DrawSourceName(g);

                using (var limit = new Pen(Color.FromArgb(200, 255, 255, 255)) { DashPattern = LimitDash })
                    g.DrawLine(limit, FreqToX(No500KsAboveMHz), 0, FreqToX(No500KsAboveMHz), specH);

                DrawTxMarker(g, specH);
                using (var stripBg = new SolidBrush(Color.FromArgb(40, 40, 40)))
                    g.FillRectangle(stripBg, 0, specH, _pic.Width, StripHeight);
                for (int r = 1; r < RowTiers.Length; r++)
                    using (var p = new Pen(Color.FromArgb(90, 90, 90)))
                        g.DrawLine(p, 0, specH + r * RowHeight, _pic.Width, specH + r * RowHeight);

                // Jede Zelle zeigt ihren CH-Index (z.B. "1") statt der vollen SR-Liste - die volle Liste
                // wechselt nach Zeilenbreite/-anzahl, der CH-Index (PlutoChannelEntry.Index) ist dagegen
                // je Zeile pro Position eindeutig und bei allen Mitbewohnern einer Zelle identisch
                // (500KS-CH1/333KS-CH1/250KS-CH1 teilen sich dieselbe Position -> Index 1).
                using (var cellFont = new Font("Segoe UI Semibold", 7, FontStyle.Bold))
                using (var cellFmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    foreach (var cell in _cells)
                    {
                        float cx = FreqToX(cell.DownlinkMHz);
                        float rowTop = specH + cell.Row * RowHeight;
                        var rect = new RectangleF(cx - cell.LeftHalfWidthPx, rowTop + 2, cell.LeftHalfWidthPx + cell.RightHalfWidthPx, RowHeight - 4);
                        bool occupied = IsOccupied(cell);
                        using (var b = new SolidBrush(occupied ? Color.FromArgb(200, Color.Red) : !Seen(cell) ? Color.FromArgb(70, 70, 70) : Color.FromArgb(104, 138, 160)))   // frei: SpectrumFill auf SpectrumBottom gemischt (wie die Flaeche im Spektrum erscheint, = InstrumentLook.BackgroundBottom)
                            g.FillRectangle(b, rect);
                        using (var p = new Pen(Color.White))
                            g.DrawRectangle(p, rect.X, rect.Y, rect.Width, rect.Height);
                        if (rect.Width >= 12)
                            g.DrawString(cell.Entries[0].Index.ToString(CultureInfo.InvariantCulture), cellFont, Brushes.White, rect, cellFmt);
                    }
                }

                // Zeilen-Kopf: SR-Liste der Zeile (z.B. "2000/1500/1000KS") einmal links in der Luecke
                // vor der ersten Zelle (bei Zeile 0 = wo die Bake sitzt, fuer die es keinen waehlbaren
                // Kanal gibt) - gilt fuer die komplette Zeile statt in jeder Zelle zu wiederholen.
                using (var rowFont = new Font("Segoe UI Semibold", 8, FontStyle.Bold))
                using (var rowFmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    float numX = RowNames.Max(n => g.MeasureString(n + ":", rowFont, int.MaxValue, StringFormat.GenericTypographic).Width) + 6;
                    for (int row = 0; row < RowTiers.Length; row++)
                    {
                        var rowCells = _cells.Where(c => c.Row == row).OrderBy(c => c.DownlinkMHz).ToList();
                        float gapRight = rowCells.Count > 0 ? FreqToX(rowCells[0].DownlinkMHz) - rowCells[0].LeftHalfWidthPx : _pic.Width;
                        var headerRect = new RectangleF(4, specH + row * RowHeight + 2, Math.Max(0, gapRight - 8), RowHeight - 4);
                        if (headerRect.Width > 20)
                        {
                            // Name links, die Zahlen beginnen in allen Zeilen an derselben Stelle (Spalte nach dem breitesten Namen)
                            g.DrawString(RowNames[row] + ":", rowFont, Brushes.Orange, headerRect, rowFmt);
                            var numRect = new RectangleF(headerRect.X + numX, headerRect.Y, Math.Max(0, headerRect.Width - numX), headerRect.Height);
                            g.DrawString(string.Join("/", RowTiers[row]) + "KS", rowFont, Brushes.Orange, numRect, rowFmt);
                        }
                    }
                }
            }

            using (var g2 = Graphics.FromImage(bmp))
                DrawMouseLine(g2, _pic.Height - StripHeight);

            var old = _bmp;
            _bmp = bmp;
            _pic.Image = _bmp;
            old?.Dispose();
        }

        /// <summary>Belegt = PeakDetected() an der EIGENEN, exakten Frequenz der Zelle, immer mit dem
        /// feinen 125KS-Fenster (siehe FinestTierSymbolRateKs/RecomputeLayout()) - keine breitere Suche
        /// fuer Zeile-0/1-Zellen und keine Vererbung zwischen Zeilen noetig, da jede Zeile-0/1-Position
        /// ohnehin exakt auf dem 125KS-Raster liegt (siehe FinestTierSymbolRateKs-Doku). Fruehere
        /// Versuche mit SR-abhaengiger Fensterbreite + Vererbung "grob->fein" waren fehleranfaellig:
        /// zu breite Fenster rissen entfernte, unbeteiligte Nachbarn mit rein (info/Spectrum3_problem.png,
        /// info/Spectrum7_nok.png, info/SpectrumUsageNok1.png) - der direkte, feine Test pro exakter
        /// Frequenz ist einfacher und praeziser.</summary>
        /// <summary>Von unten nach oben statt je Zelle eigenstaendig zu testen: die feinste Zeile
        /// (125/66/33KS) macht den einzigen echten FFT-Test (PeakDetected()); Zeile 0/1 uebernehmen den
        /// Status GENAU der frequenzgleichen feinsten Zelle (siehe FinestTierSymbolRateKs-Doku: jede
        /// Zeile-0/1-Position liegt exakt auf dem 125KS-Raster) - KEINE Nachbarzellen mehr einbeziehen.
        /// Ein Versuch mit Nachbarn im Bereich bis zur halben Zeilen-eigenen Kanalbreite zog faelschlich
        /// eine benachbarte, selbst nur knapp/grenzwertig belegte Zelle mit rein (z.B. 500KS-CH9 wurde
        /// ueber die benachbarte 125KS-CH18 rot, obwohl CH9s eigene Frequenz [=125KS-CH17] keinen Peak
        /// hatte - siehe info/Kanalbelegung_nok3.png/_nok4.png).</summary>
        private bool IsOccupied(SpectrumCell cell)
        {
            int finestRow = RowTiers.Length - 1;
            if (cell.Row == finestRow) return PeakDetected(cell);

            return _cells.Any(c => c.Row == finestRow
                && Math.Abs(c.DownlinkMHz - cell.DownlinkMHz) < 0.01
                && PeakDetected(c));
        }

        /// <summary>Anteil des staerksten Signals im gesamten Band, ab dem eine feinste (125/66/33KS-)
        /// Zelle als belegt gilt. Ersetzt den frueheren lokalen Hintergrund-Durchschnitt (siehe Git-
        /// Historie/Kanalbelegung_nok*.png) - der war bei eng benachbarten, gleichzeitig belegten Kanaelen
        /// unzuverlaessig (jeder Nachbar blies den Hintergrund des anderen auf) und flackerte zusaetzlich
        /// (Hintergrund schwankt frame-zu-frame). Ein fester Anteil des globalen Spitzenwerts ist
        /// stabiler und braucht keinerlei Nachbarschafts-Information mehr. 0.45 statt anfangs 0.35: bei
        /// 0.35 schlug 500KS-13/14 trotz eindeutig leerem Band an (siehe info/Kanalbelegung_nok2.png) -
        /// alles unterhalb des rechten, echten Peaks ist Rauschen, 0.45 liegt knapp darueber.</summary>
        private const double PeakThresholdFraction = 0.45;

        /// <summary>Direkter Peak-Test im engen 125KS-Suchfenster der Zelle, gegen PeakThresholdFraction
        /// des staerksten Signals im gesamten Band - NUR fuer die feinste Zeile aufgerufen (siehe
        /// IsOccupied()), groebere Zeilen aggregieren stattdessen von unten nach oben.</summary>
        private bool PeakDetected(SpectrumCell cell)
        {
            if (_fft == null || _fft.Length < 4) return false;
            int n = _fft.Length;
            double binHz = SpanMHz * 1e6 / n;
            int ToBin(double freqMHz) => (int)((freqMHz - StartFreqMHz) * 1e6 / binHz);

            float cx = FreqToX(cell.DownlinkMHz);
            double loMHz = XToDownlinkFreq(cx - cell.LeftOccupancyHalfWidthPx);
            double hiMHz = XToDownlinkFreq(cx + cell.RightOccupancyHalfWidthPx);
            int lo = Math.Max(1, ToBin(loMHz));
            int hi = Math.Min(n - 2, ToBin(hiMHz));
            if (lo >= hi) return false;

            double peak = 0;
            for (int i = lo; i <= hi; i++) peak = Math.Max(peak, _fft[i]);
            if (peak <= _fft.Max() * PeakThresholdFraction) return false;
            if (_fallback && peak <= SignalThresholdUnits) return false;     // without the beacon in view the maximum may be noise

            // Echtes lokales Maximum verlangen, nicht nur "ueber der Schwelle": live gemessen (siehe
            // Session-Log) sitzen 125KS-Zellen auf der ansteigenden Flanke eines staerkeren NACHBAR-
            // Traegers (z.B. CH18 direkt vor CH19, CH20 vor CH21, CH22 vor CH23) trotzdem deutlich ueber
            // der Schwelle - ihr eigener Peak liegt dabei immer am RAND des Fensters (naechster Bin zum
            // Nachbarn ist noch hoeher), waehrend ein echter Traeger ein Plateau bildet (Rand fast so
            // hoch wie die Mitte). Deshalb zusaetzlich pruefen: bin ich hoeher als der unmittelbare
            // Nachbarbereich links UND rechts? Eine reine Flanke verliert dort gegen ihren Nachbarn.
            int windowWidth = hi - lo + 1;
            int leftHi = lo - 1;
            int leftLo = Math.Max(1, leftHi - windowWidth + 1);
            int rightLo = hi + 1;
            int rightHi = Math.Min(n - 2, rightLo + windowWidth - 1);

            double leftPeak = 0;
            for (int i = leftLo; i <= leftHi; i++) leftPeak = Math.Max(leftPeak, _fft[i]);
            double rightPeak = 0;
            for (int i = rightLo; i <= rightHi; i++) rightPeak = Math.Max(rightPeak, _fft[i]);

            // Toleranz statt strikter Ungleichheit: live gemessen liegt der letzte Bin eines echten
            // Plateaus (z.B. CH23 direkt neben CH22s Rampen-Ende) oft hauchdünn (<1%) unter dem direkten
            // Nachbarbin - reine Rausch-/Rundungsdifferenz, kein Indiz fuer "das ist der Nachbar". Eine
            // reine Flanke (z.B. CH18 vor CH19) liegt dagegen um ein Vielfaches (~1.8x) unter ihrem
            // Nachbarn - LocalMaxToleranceFactor liegt sicher dazwischen.
            return peak * LocalMaxToleranceFactor >= leftPeak && peak * LocalMaxToleranceFactor >= rightPeak;
        }

        /// <summary>Siehe PeakDetected()-Kommentar zur Toleranz - 1.10 trennt live gemessen zuverlaessig
        /// "echtes Plateau neben einem anderen Plateau" (Differenz &lt;1%) von "reine Flanke vor einem
        /// viel staerkeren Nachbarn" (Differenz bis zu Faktor ~1.8).</summary>
        private const double LocalMaxToleranceFactor = 1.10;

        /// <summary>False if the fallback receiver does not see the whole window of this cell: nothing is known then.</summary>
        private bool Seen(SpectrumCell cell)
        {
            if (_fft == null || !_fallback) return true;
            var finest = _cells.FirstOrDefault(c => c.Row == RowTiers.Length - 1 && Math.Abs(c.DownlinkMHz - cell.DownlinkMHz) < 0.01) ?? cell;
            double half = FinestTierSymbolRateKs / 2000.0;
            int n = _fft.Length;
            int lo = Math.Max(0, (int)((finest.DownlinkMHz - half - StartFreqMHz) / SpanMHz * n));
            int hi = Math.Min(n - 1, (int)((finest.DownlinkMHz + half - StartFreqMHz) / SpanMHz * n));
            for (int i = lo; i <= hi; i++)
                if (_fft[i] == 0) return false;
            return true;
        }

        /// <summary>True if a transmission on this frequency would reach into a part which is not received.</summary>
        public bool NotReceived(double downlinkMHz, double symbolRateKs)
        {
            if (_fft == null || !_fallback) return false;
            double half = symbolRateKs / 2000.0;
            int n = _fft.Length;
            int lo = Math.Max(0, (int)((downlinkMHz - half - StartFreqMHz) / SpanMHz * n));
            int hi = Math.Min(n - 1, (int)((downlinkMHz + half - StartFreqMHz) / SpanMHz * n));
            for (int i = lo; i <= hi; i++)
                if (_fft[i] == 0) return true;
            return false;
        }

        private void DrawUnseen(Graphics g, int specH)
        {
            if (_fft == null || !_fallback) return;
            int n = _fft.Length;
            using (var shade = new SolidBrush(Color.FromArgb(150, 40, 40, 40)))
            using (var font = new Font("Segoe UI Semibold", 8))
                for (int i = 0; i < n; i++)
                {
                    if (_fft[i] != 0) continue;
                    int from = i;
                    while (i + 1 < n && _fft[i + 1] == 0) i++;
                    float x = (float)from / n * _pic.Width, w = (float)(i + 1 - from) / n * _pic.Width;
                    g.FillRectangle(shade, x, 0, w, specH);
                    const string text = "not received";
                    var size = g.MeasureString(text, font);
                    if (w > size.Width) g.DrawString(text, font, Brushes.Gray, x + (w - size.Width) / 2, specH / 2f);
                }
        }

        private void DrawSourceName(Graphics g)
        {
            if (_fft == null) return;
            string text = _fallback ? "Fallback receiver" : "BATC / AMSAT-UK";
            using (var font = new Font("Segoe UI Semibold", 8))
            {
                var size = g.MeasureString(text, font);
                g.DrawString(text, font, _fallback ? Brushes.Orange : Brushes.LightGray, _pic.Width - size.Width - 4, 14);
            }
        }

        private void Select(PlutoChannelSelection selection)
        {
            ChannelSelected?.Invoke(selection);
        }

        private void Pic_MouseClick(object sender, MouseEventArgs e)
        {
            var cell = Resolve(e.X, e.Y);
            if (cell != null) Select(cell);
        }

        private void Select(SpectrumCell cell)
        {
            // Zelle kann mehrere SR teilen (z.B. 500/333/250KS an derselben Position) - nur der groesste SR
            // (Entries[0], siehe BuildCells()) definiert die Anzeige.
            Select(new PlutoChannelSelection
            {
                UplinkMHz = cell.UplinkMHz,
                DownlinkMHz = cell.DownlinkMHz,
                FineTuneKHz = 0,
                ChannelLabel = cell.Entries[0].Id,
                ComboValue = cell.Entries[0].ComboValue,
            });
        }
    }
    internal static class PlutoSpectrumConstants
    {
        // Downlink minus Uplink ist bei allen Eintraegen der echten Kanal-Liste identisch (8089.5 MHz) -
        // wird fuer Freihand-Klicks ausserhalb der definierten Kanal-Slots gebraucht.
        public const double UplinkOffsetMHz = 8089.5;
    }
}
