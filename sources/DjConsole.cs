using Serilog;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DH1RK
{
    /// <summary>MIDI-Seite der Numark DJ2GO2 Touch (#22), direkt ueber winmm, wie in OpenReceiver (#512). Meldungen kommen auf
    /// einem Thread von Windows und werden nur eingereiht; das Hauptfenster holt sie mit einem Timer ab. LEDs werden mit der
    /// Note ihres Buttons gesetzt, 127 = an.</summary>
    internal sealed class DjConsole : IDisposable
    {
        private const string DeviceName = "DJ2GO2 Touch";

        public readonly struct Message
        {
            public Message(int status, int data1, int data2) { Status = status; Data1 = data1; Data2 = data2; }
            public int Status { get; }
            public int Data1 { get; }
            public int Data2 { get; }
            public override string ToString() => Status.ToString("X2") + " " + Data1.ToString("X2") + " " + Data2.ToString("X2");
        }

        private delegate void MidiInProc(IntPtr handle, int message, IntPtr instance, IntPtr param1, IntPtr param2);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MidiInCaps
        {
            public ushort mid, pid;
            public uint version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
            public uint support;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MidiOutCaps
        {
            public ushort mid, pid;
            public uint version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
            public ushort technology, voices, notes, channelMask;
            public uint support;
        }

        [DllImport("winmm.dll")] private static extern int midiInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int midiInGetDevCapsW(IntPtr device, ref MidiInCaps caps, int size);
        [DllImport("winmm.dll")] private static extern int midiInOpen(out IntPtr handle, int device, MidiInProc proc, IntPtr instance, int flags);
        [DllImport("winmm.dll")] private static extern int midiInStart(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int midiInReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int midiInClose(IntPtr handle);
        [DllImport("winmm.dll")] private static extern int midiOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int midiOutGetDevCapsW(IntPtr device, ref MidiOutCaps caps, int size);
        [DllImport("winmm.dll")] private static extern int midiOutOpen(out IntPtr handle, int device, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] private static extern int midiOutShortMsg(IntPtr handle, int message);
        [DllImport("winmm.dll")] private static extern int midiOutClose(IntPtr handle);

        private const int CallbackFunction = 0x30000;
        private const int MimData = 0x3C3;

        public readonly ConcurrentQueue<Message> Received = new ConcurrentQueue<Message>();

        private readonly Dictionary<int, int> _leds = new Dictionary<int, int>();   // status << 8 | note, the value sent last
        private readonly MidiInProc _proc;      // kept alive for the callback of Windows
        private IntPtr _in;
        private IntPtr _out;

        private DjConsole()
        {
            _proc = Receive;
        }

        private void Receive(IntPtr handle, int message, IntPtr instance, IntPtr param1, IntPtr param2)
        {
            if (message != MimData)
                return;

            int value = unchecked((int)param1.ToInt64());
            Received.Enqueue(new Message(value & 0xFF, (value >> 8) & 0xFF, (value >> 16) & 0xFF));
        }

        // null if the console is not there or cannot be opened; the reason is in "problem"
        public static DjConsole Open(out string problem)
        {
            problem = null;
            int input = -1, output = -1;

            for (int i = 0; i < midiInGetNumDevs() && input < 0; i++)
            {
                var caps = new MidiInCaps();
                if (midiInGetDevCapsW((IntPtr)i, ref caps, Marshal.SizeOf<MidiInCaps>()) == 0 && caps.name.Contains(DeviceName))
                    input = i;
            }

            for (int i = 0; i < midiOutGetNumDevs() && output < 0; i++)
            {
                var caps = new MidiOutCaps();
                if (midiOutGetDevCapsW((IntPtr)i, ref caps, Marshal.SizeOf<MidiOutCaps>()) == 0 && caps.name.Contains(DeviceName))
                    output = i;
            }

            if (input < 0)
            {
                problem = "No " + DeviceName + " is connected.";
                return null;
            }

            var console = new DjConsole();
            int result = midiInOpen(out console._in, input, console._proc, IntPtr.Zero, CallbackFunction);
            if (result != 0)
            {
                console._in = IntPtr.Zero;
                problem = "The " + DeviceName + " cannot be opened (error " + result + "). Is another program using it?";
                return null;
            }

            midiInStart(console._in);

            // without the output the controls work, only the LEDs stay as they are
            if (output < 0 || midiOutOpen(out console._out, output, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                console._out = IntPtr.Zero;
                Log.Warning("DJ console: the LEDs cannot be set");
            }

            return console;
        }

        public void SetLed(int status, int note, bool lit)
        {
            if (_out == IntPtr.Zero)
                return;

            int key = (status << 8) | note;
            int value = lit ? 127 : 0;
            if (_leds.TryGetValue(key, out int last) && last == value)
                return;

            _leds[key] = value;
            midiOutShortMsg(_out, status | (note << 8) | (value << 16));
        }

        // after a button was pressed the console may have changed its LED: send the next state again
        public void ForgetLed(int status, int note) => _leds.Remove((status << 8) | note);

        public void Dispose()
        {
            if (_out != IntPtr.Zero)
            {
                foreach (int key in new List<int>(_leds.Keys))
                    SetLed(key >> 8, key & 0xFF, false);
                midiOutClose(_out);
                _out = IntPtr.Zero;
            }

            if (_in != IntPtr.Zero)
            {
                midiInReset(_in);
                midiInClose(_in);
                _in = IntPtr.Zero;
            }
        }
    }
}
