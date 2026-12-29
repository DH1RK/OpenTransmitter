using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Serilog;

namespace DH1RK
{
    /// <summary>
    /// UDP-Relais zwischen Encoder (ffmpeg / tsp) und Sender: setzt einen Programmfuehrer (EIT present/following,
    /// dazu die Uhrzeit TDT) in den Transportstrom ein. Die eingefuegten Pakete ersetzen Nullpakete, die Bitrate
    /// bleibt also gleich. Laesst der Encoder keine uebrig (AV1 fuellt den Kanal), gehen sie nach 2 s zusaetzlich
    /// in einem eigenen Datagramm mit (wenige kbit/s mehr). OpenTuner zeigt den Text als "TELE", OnAir in seinem Guide.
    /// Der Text kann im laufenden Betrieb geaendert werden (SetText).
    ///
    /// Kommandos an OpenReceiver (#23) stehen als privater Deskriptor im laufenden Eintrag, andere Empfaenger ueberlesen
    /// ihn: Tag 0xF0, Laenge 8, "OTCM", Version 1, Kommando (EitCommand), Nummer (2 Byte, hoeherwertiges zuerst).
    /// Ein Kommando wird CommandTime lang wiederholt; der Empfaenger fuehrt jede Nummer nur einmal aus.
    /// </summary>
    // die Zahlen sind Teil des Formats, OpenReceiver kennt dieselben
    internal enum EitCommand : byte { Clear = 1, RaiseHand = 2, Like = 3, Heart = 4, Applause = 5, Laugh = 6, Surprised = 7 }

    internal sealed class EitRelay : IDisposable
    {
        public readonly int ListenPort;
        public string ListenAddress { get { return "127.0.0.1:" + ListenPort; } }
        public EitRelay(int listenPort) { ListenPort = listenPort; }
        private const int Ts = 188;
        private const int Minutes = 15;                  // Dauer des Eintrags, danach beginnt ein neuer
        private const int MaxExtendedDescriptors = 15;   // damit die Sektion unter 4093 Byte bleibt
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);   // so lange auf Nullpakete warten
        private const int PacketsPerDatagram = 7;

        private const byte CommandTag = 0xF0;            // "user defined" nach EN 300 468
        private static readonly TimeSpan CommandTime = TimeSpan.FromSeconds(10);

        private sealed class Command { public EitCommand Code; public ushort Number; public DateTime Until; }

        // unveraenderlich: eine Aenderung setzt ein neues Objekt
        private sealed class Content { public string Title; public string Text; public Command[] Commands; }

        private volatile Content _content;   // null = nichts einsetzen, Strom unveraendert weiterreichen
        private readonly object _change = new object();
        // beginnt mit der Uhrzeit, damit ein Neustart nicht die Nummern von vorher wiederholt
        private ushort _commandNumber = (ushort)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond);
        private volatile IPEndPoint _target;
        private Socket _receiver;
        private Socket _sender;
        private Thread _thread;

        // Zustand des Relais-Threads
        private Content _current;
        private int _version, _serviceId = -1, _tsid = 1, _onid = 0xFF01, _cc, _tdtCc;
        private readonly Queue<byte[]> _pending = new Queue<byte[]>();
        private DateTime _next = DateTime.MinValue;
        private DateTime _queued;                        // seit wann die Pakete in _pending warten
        private DateTime _start = WholeSeconds(DateTime.UtcNow);
        private long _lastReceivedTicks, _lastGuideTicks;

        // Messung am Eingang (also das, was zum Sender geht): je Sekunde alle Bytes und die ohne Nullpakete
        private long _windowStartTicks, _windowBytes, _windowData, _inputBps, _dataBps;

        /// <summary>Bitrate des Transportstroms in bit/s: gesamt und ohne Nullpakete. false = seit 3 s kein Strom.</summary>
        public bool TryGetRates(out double total, out double data)
        {
            total = Interlocked.Read(ref _inputBps);
            data = Interlocked.Read(ref _dataBps);
            return total > 0 && (DateTime.UtcNow - LastReceivedUtc).TotalSeconds < 3;
        }

        private void Measure(byte[] data, int length)
        {
            long now = DateTime.UtcNow.Ticks;
            double seconds = (now - _windowStartTicks) / (double)TimeSpan.TicksPerSecond;
            if (seconds >= 1)
            {
                if (seconds < 3)   // nach einer Pause nur neu beginnen
                {
                    Interlocked.Exchange(ref _inputBps, (long)(_windowBytes * 8 / seconds));
                    Interlocked.Exchange(ref _dataBps, (long)(_windowData * 8 / seconds));
                }
                _windowStartTicks = now;
                _windowBytes = _windowData = 0;
            }
            _windowBytes += length;
            for (int i = 0; i + Ts <= length; i += Ts)
                if (data[i] != 0x47 || Pid(data, i) != 0x1FFF)
                    _windowData += Ts;
        }

        public DateTime LastReceivedUtc { get { return new DateTime(Interlocked.Read(ref _lastReceivedTicks), DateTimeKind.Utc); } }
        public DateTime LastGuideUtc { get { return new DateTime(Interlocked.Read(ref _lastGuideTicks), DateTimeKind.Utc); } }

        /// <summary>Titel und Text; beides leer = kein Programmfuehrer.</summary>
        public void SetText(string title, string text)
        {
            lock (_change)
                _content = NewContent(title, text, _content?.Commands);
        }

        /// <summary>Kommando an die Empfaenger, auch ohne Text.</summary>
        public void Send(EitCommand code)
        {
            lock (_change)
            {
                var command = new Command { Code = code, Number = ++_commandNumber, Until = DateTime.UtcNow + CommandTime };
                var others = (_content?.Commands ?? new Command[0]).Where(c => c.Code != code);
                _content = NewContent(_content?.Title, _content?.Text, others.Concat(new[] { command }).ToArray());
            }
        }

        /// <summary>true, solange ein Kommando mitgesendet wird.</summary>
        public bool SendingCommand { get { return _content?.Commands.Any(c => c.Until > DateTime.UtcNow) ?? false; } }

        private static Content NewContent(string title, string text, Command[] commands)
        {
            commands = commands ?? new Command[0];
            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(text) && commands.Length == 0) return null;
            return new Content { Title = title ?? "", Text = text ?? "", Commands = commands };
        }

        // der Inhalt ohne abgelaufene Kommandos
        private Content Current()
        {
            lock (_change)
            {
                var content = _content;
                if (content != null && content.Commands.Any(c => c.Until <= DateTime.UtcNow))
                    _content = content = NewContent(content.Title, content.Text, content.Commands.Where(c => c.Until > DateTime.UtcNow).ToArray());
                return content;
            }
        }

        /// <summary>Ziel "host:port" setzen und (beim ersten Mal) lauschen. false = Relais nicht nutzbar, direkt senden.</summary>
        public bool Start(string target)
        {
            try
            {
                int colon = target.LastIndexOf(':');
                string host = target.Substring(0, colon);
                int port = int.Parse(target.Substring(colon + 1));
                IPAddress address;
                if (!IPAddress.TryParse(host, out address))
                    address = Dns.GetHostAddresses(host).First(a => a.AddressFamily == AddressFamily.InterNetwork);
                _target = new IPEndPoint(address, port);

                if (_receiver == null)
                {
                    var receiver = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    receiver.ReceiveBufferSize = 1 << 20;
                    receiver.Bind(new IPEndPoint(IPAddress.Loopback, ListenPort));
                    _sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    _receiver = receiver;
                    _thread = new Thread(Run) { IsBackground = true, Name = "EitRelay" };
                    _thread.Start();
                }
                Log.Information("EIT-Relais: {Listen} -> {Target}", ListenAddress, _target);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "EIT-Relais nicht gestartet (Ziel {Target})", target);
                return false;
            }
        }

        public void Dispose()
        {
            var receiver = _receiver;
            _receiver = null;
            receiver?.Close();
            _thread?.Join(500);
            _sender?.Close();
        }

        private void Run()
        {
            var socket = _receiver;
            var buffer = new byte[65536];
            while (_receiver != null)
            {
                try
                {
                    int length = socket.Receive(buffer);
                    Interlocked.Exchange(ref _lastReceivedTicks, DateTime.UtcNow.Ticks);
                    Measure(buffer, length);   // vor Process: die eingesetzten EIT-Pakete zaehlen nicht mit
                    Process(buffer, length);
                    _sender.SendTo(buffer, length, SocketFlags.None, _target);
                    SendOverdue();
                }
                catch (ObjectDisposedException) { return; }
                catch (SocketException ex)
                {
                    if (_receiver == null) return;
                    Log.Warning("EIT-Relais: {Message}", ex.Message);
                }
            }
        }

        // Kein Nullpaket seit Patience: die wartenden Pakete zusaetzlich senden, sonst kommt der Text nicht oder viel zu spaet an
        private void SendOverdue()
        {
            if (Current() == null)
                _pending.Clear();
            if (_pending.Count == 0 || DateTime.UtcNow - _queued < Patience)
                return;

            while (_pending.Count > 0)
            {
                var datagram = new byte[Math.Min(PacketsPerDatagram, _pending.Count) * Ts];
                for (int i = 0; i < datagram.Length; i += Ts)
                    Buffer.BlockCopy(_pending.Dequeue(), 0, datagram, i, Ts);
                _sender.SendTo(datagram, datagram.Length, SocketFlags.None, _target);
            }
            Interlocked.Exchange(ref _lastGuideTicks, DateTime.UtcNow.Ticks);
        }

        // Aendert die TS-Pakete eines Datagramms an Ort und Stelle
        private void Process(byte[] data, int length)
        {
            var content = Current();
            if (content == null || length % Ts != 0)
                return;
            for (int i = 0; i < length; i += Ts)
                if (data[i] != 0x47)
                    return;

            if (!ReferenceEquals(content, _current))
            {
                _current = content;
                _version = (_version + 1) & 0x1F;   // Empfaenger lesen den Eintrag neu
                _next = DateTime.MinValue;
            }

            for (int i = 0; i < length; i += Ts)
            {
                if (Pid(data, i) == 0x12)           // ein vorhandener Programmfuehrer wird ersetzt
                    MakeNull(data, i);

                Inspect(data, i);

                if (_serviceId >= 0 && _pending.Count == 0 && DateTime.UtcNow >= _next)
                {
                    MakePackets(content);
                    _queued = DateTime.UtcNow;
                    _next = DateTime.UtcNow + Interval;
                }

                if (_pending.Count > 0 && Pid(data, i) == 0x1FFF)
                {
                    Buffer.BlockCopy(_pending.Dequeue(), 0, data, i, Ts);
                    Interlocked.Exchange(ref _lastGuideTicks, DateTime.UtcNow.Ticks);
                }
            }
        }

        private static int Pid(byte[] data, int i) { return ((data[i + 1] & 0x1F) << 8) | data[i + 2]; }

        private static void MakeNull(byte[] data, int i)
        {
            data[i + 1] = 0x1F; data[i + 2] = 0xFF; data[i + 3] = 0x10;
            for (int k = 4; k < Ts; k++) data[i + k] = 0xFF;
        }

        // Kennungen aus PAT und SDT lesen; in der SDT das "present/following"-Bit setzen
        private void Inspect(byte[] data, int i)
        {
            int pid = Pid(data, i);
            if (pid != 0x00 && pid != 0x11) return;
            if ((data[i + 1] & 0x40) == 0 || (data[i + 3] & 0x10) == 0) return;

            int pos = 4;
            if ((data[i + 3] & 0x20) != 0) pos += 1 + data[i + 4];
            if (pos >= Ts) return;
            pos += 1 + data[i + pos];           // pointer field
            if (pos + 3 > Ts) return;
            int start = i + pos;
            int end = start + 3 + (((data[start + 1] & 0x0F) << 8) | data[start + 2]);
            if (end > i + Ts || end - start < 12 || Crc32(data, start, end - start) != 0) return;

            if (pid == 0x00 && data[start] == 0x00)
            {
                _tsid = (data[start + 3] << 8) | data[start + 4];
                for (int p = start + 8; p + 4 <= end - 4; p += 4)
                {
                    int number = (data[p] << 8) | data[p + 1];
                    if (number == 0) continue;
                    _serviceId = number;
                    break;
                }
            }
            else if (pid == 0x11 && data[start] == 0x42)
            {
                _onid = (data[start + 8] << 8) | data[start + 9];
                for (int p = start + 11; p + 5 <= end - 4; p += 5 + (((data[p + 3] & 0x0F) << 8) | data[p + 4]))
                    data[p + 2] |= 0x01;
                uint crc = Crc32(data, start, end - 4 - start);
                data[end - 4] = (byte)(crc >> 24); data[end - 3] = (byte)(crc >> 16);
                data[end - 2] = (byte)(crc >> 8); data[end - 1] = (byte)crc;
            }
        }

        private void MakePackets(Content content)
        {
            DateTime now = WholeSeconds(DateTime.UtcNow);
            while (now >= _start.AddMinutes(Minutes))
            {
                _start = _start.AddMinutes(Minutes);
                _version = (_version + 1) & 0x1F;
            }

            // Sektion 0 = laufende Sendung, Sektion 1 = folgende (bleibt leer, sonst zwei Eintraege im Guide)
            for (int number = 0; number < 2; number++)
            {
                byte[] section = Section(number, number == 0 ? Event(content) : new byte[0]);
                var payload = new byte[section.Length + 1];   // pointer field = 0
                Buffer.BlockCopy(section, 0, payload, 1, section.Length);
                for (int pos = 0; pos < payload.Length; pos += Ts - 4)
                {
                    var packet = NewPacket(0x12, pos == 0, ref _cc);
                    Buffer.BlockCopy(payload, pos, packet, 4, Math.Min(Ts - 4, payload.Length - pos));
                    _pending.Enqueue(packet);
                }
            }

            // Time and Date Table (PID 0x14, ohne Pruefsumme): daraus nehmen Guides die aktuelle Zeit
            var tdt = new List<byte> { 0x00, 0x70, 0x70, 0x05 };
            tdt.AddRange(DvbTime(now));
            var timePacket = NewPacket(0x14, true, ref _tdtCc);
            tdt.CopyTo(timePacket, 4);
            _pending.Enqueue(timePacket);
        }

        private static byte[] NewPacket(int pid, bool start, ref int cc)
        {
            var packet = Enumerable.Repeat((byte)0xFF, Ts).ToArray();
            packet[0] = 0x47;
            packet[1] = (byte)((start ? 0x40 : 0) | (pid >> 8));
            packet[2] = (byte)pid;
            packet[3] = (byte)(0x10 | cc);
            cc = (cc + 1) & 0x0F;
            return packet;
        }

        private byte[] Event(Content content)
        {
            int used;
            byte[] name = DvbText(content.Title, 80, out used);
            byte[] shortText = DvbText(content.Text, 250 - name.Length - 5, out used);
            bool complete = used == content.Text.Length;
            if (!complete)
                shortText = new byte[0];   // der ganze Text steht in den Extended-Deskriptoren, so erscheint er nur einmal

            var body = new List<byte>(Encoding.ASCII.GetBytes("deu"));
            body.Add((byte)name.Length); body.AddRange(name);
            body.Add((byte)shortText.Length); body.AddRange(shortText);
            var descriptors = new List<byte> { 0x4D, (byte)body.Count };
            descriptors.AddRange(body);

            if (!complete)
            {
                var parts = new List<byte[]>();
                string rest = content.Text;
                while (rest.Length > 0 && parts.Count < MaxExtendedDescriptors)
                {
                    parts.Add(DvbText(rest, 249, out used));
                    rest = rest.Substring(used);
                }
                for (int number = 0; number < parts.Count; number++)
                {
                    var extended = new List<byte> { (byte)((number << 4) | (parts.Count - 1)) };
                    extended.AddRange(Encoding.ASCII.GetBytes("deu"));
                    extended.Add(0); extended.Add((byte)parts[number].Length); extended.AddRange(parts[number]);
                    descriptors.Add(0x4E); descriptors.Add((byte)extended.Count);
                    descriptors.AddRange(extended);
                }
            }

            foreach (var command in content.Commands)
            {
                descriptors.Add(CommandTag); descriptors.Add(8);
                descriptors.AddRange(Encoding.ASCII.GetBytes("OTCM"));
                descriptors.Add(1); descriptors.Add((byte)command.Code);
                descriptors.Add((byte)(command.Number >> 8)); descriptors.Add((byte)command.Number);
            }

            var entry = new List<byte> { 0x00, 0x01 };   // event_id
            entry.AddRange(DvbTime(_start));
            entry.Add(0); entry.Add(Bcd(Minutes)); entry.Add(0);
            int status = (4 << 13) | descriptors.Count;   // running_status "laeuft"
            entry.Add((byte)(status >> 8)); entry.Add((byte)status);
            entry.AddRange(descriptors);
            return entry.ToArray();
        }

        private byte[] Section(int number, byte[] entry)
        {
            var body = new List<byte>
            {
                (byte)(_serviceId >> 8), (byte)_serviceId, (byte)(0xC1 | (_version << 1)), (byte)number, 1,
                (byte)(_tsid >> 8), (byte)_tsid, (byte)(_onid >> 8), (byte)_onid, 1, 0x4E
            };
            body.AddRange(entry);

            int length = body.Count + 4;
            var section = new List<byte> { 0x4E, (byte)(0xF0 | (length >> 8)), (byte)length };
            section.AddRange(body);
            var bytes = section.ToArray();
            uint crc = Crc32(bytes, 0, bytes.Length);
            section.Add((byte)(crc >> 24)); section.Add((byte)(crc >> 16)); section.Add((byte)(crc >> 8)); section.Add((byte)crc);
            return section.ToArray();
        }

        // DVB-Zeichenkette (nur ASCII ohne Kennung, sonst UTF-8 mit 0x15), hoechstens limit Byte, ganze Zeichen.
        // Zeilenumbruch bleibt ein LF: OnAir zeigt den DVB-Steuercode U+E08A als Fragezeichen.
        private static byte[] DvbText(string text, int limit, out int used)
        {
            bool ascii = text.All(c => c >= 32 && c < 127);
            int prefix = ascii ? 0 : 1;
            used = Math.Min(text.Length, limit);
            while (used > 0 && (char.IsHighSurrogate(text[used - 1]) || Encoding.UTF8.GetByteCount(text.Substring(0, used)) + prefix > limit))
                used--;
            var result = new List<byte>();
            if (!ascii) result.Add(0x15);
            result.AddRange(Encoding.UTF8.GetBytes(text.Substring(0, used)));
            return result.ToArray();
        }

        private static DateTime WholeSeconds(DateTime t) { return new DateTime(t.Ticks - t.Ticks % TimeSpan.TicksPerSecond, t.Kind); }

        private static byte Bcd(int value) { return (byte)(((value / 10) << 4) | (value % 10)); }

        private static byte[] DvbTime(DateTime utc)
        {
            int mjd = (utc.Date - new DateTime(1858, 11, 17)).Days;
            return new[] { (byte)(mjd >> 8), (byte)mjd, Bcd(utc.Hour), Bcd(utc.Minute), Bcd(utc.Second) };
        }

        private static uint Crc32(byte[] data, int offset, int length)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = offset; i < offset + length; i++)
            {
                crc ^= (uint)data[i] << 24;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }
            return crc;
        }
    }
}
