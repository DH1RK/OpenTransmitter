using System;

namespace DH1RK
{
    /// <summary>
    /// Entscheidet, wann "PTT ein" an den Tezuka geschickt wird. Hintergrund: bei stummem Sender (tx/mute=1) fuellt der
    /// Tezuka seine BBframe-Queue (tx/dvbs2/queue) bis 99, verwirft sie und beginnt neu; beim Einschalten leert er sie
    /// NICHT (pluto-ori-ps tezukadvb d76565f, cmd_txmute setzt nur RunTx). Was dann wartet, verzoegert das Bild
    /// (26.11.2026, 333 KS: ~98 ms je Frame, bis ~9.7 s, Abbau ueber Minuten). Deshalb wird gewartet, bis die Queue
    /// gerade geleert wurde. Die Box meldet die Queue nur 1x je Sekunde - der Rest ist hoechstens ca. 1 s Zulauf.
    /// Gesendet wird nur auf eine beobachtete Meldung hin, nie auf eine Vorhersage (zu frueh = fast volle Queue).
    /// </summary>
    internal sealed class PttQueueGate
    {
        internal enum Result
        {
            Wait,           // weiter warten
            Empty,          // Queue (fast) leer
            Purged,         // Queue wurde gerade verworfen (Wert gesunken)
            Stalled,        // Wert aendert sich nicht: kein Zulauf, Warten bringt nichts
            NoTelemetry,    // keine aktuellen Queue-Meldungen: wie frueher sofort senden
            Timeout         // nach TimeoutSeconds keine Gelegenheit: NICHT senden
        }

        internal const double NearlyEmpty = 1;          // Frames (bei 25 KS zaehlt jeder Frame ~1 s)
        internal const double MaxSampleAgeSeconds = 3;
        internal const double StallSeconds = 5;         // 25 KS: ein Frame ~1.2 s, ein Zyklus bis ~2 min
        internal const double TimeoutSeconds = 180;
        private const double QueueSize = 100;           // MAX_QUEUE_ITEM in tsinputmux.cpp

        private readonly DateTime _startUtc;
        private double _last = double.NaN;
        private DateTime _lastAtUtc = DateTime.MinValue;
        private DateTime _changedAtUtc;

        /// <summary>Geschaetzte Sekunden bis zur naechsten Leerung (nur Anzeige), null = noch unbekannt.</summary>
        public double? EtaSeconds { get; private set; }

        public PttQueueGate(DateTime nowUtc)
        {
            _startUtc = _changedAtUtc = nowUtc;
        }

        /// <param name="queue">letzter gemeldeter Wert (NaN = nie gemeldet)</param>
        /// <param name="queueAtUtc">Zeitpunkt dieser Meldung; ein neuer Zeitpunkt = neue Meldung</param>
        public Result Check(double queue, DateTime queueAtUtc, DateTime nowUtc)
        {
            if ((nowUtc - _startUtc).TotalSeconds >= TimeoutSeconds) return Result.Timeout;

            if (double.IsNaN(queue) || (nowUtc - queueAtUtc).TotalSeconds > MaxSampleAgeSeconds)
                return (nowUtc - _startUtc).TotalSeconds >= MaxSampleAgeSeconds ? Result.NoTelemetry : Result.Wait;

            if (queueAtUtc != _lastAtUtc)
            {
                if (queue <= NearlyEmpty) return Result.Empty;
                // Stumm verbraucht die Box nichts - ein kleinerer Wert heisst: gerade verworfen.
                if (!double.IsNaN(_last) && queue < _last) return Result.Purged;
                if (queue != _last)
                {
                    double seconds = (queueAtUtc - _lastAtUtc).TotalSeconds;
                    if (!double.IsNaN(_last) && seconds > 0)
                        EtaSeconds = (QueueSize - queue) / ((queue - _last) / seconds);
                    _changedAtUtc = nowUtc;
                }
                _last = queue;
                _lastAtUtc = queueAtUtc;
            }

            return (nowUtc - _changedAtUtc).TotalSeconds >= StallSeconds ? Result.Stalled : Result.Wait;
        }
    }
}
