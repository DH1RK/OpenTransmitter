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
    /// <summary>Fremde Fenster: Programme schliessen, Edge-/Tezuka-Fenster, Win32-Aufrufe.</summary>
    public partial class PlutoForm
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowRectangle { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out WindowRectangle rect);

        private static bool OnScreen(Rectangle r) => Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(r));

        /// <summary>Lage des offenen Tezuka-Fensters merken (minimiert liegt es ausserhalb und zaehlt nicht).</summary>
        private void SaveTezukaPlacement()
        {
            IntPtr h = FindEdgeAppWindow("Tezuka");
            if (h == IntPtr.Zero || !GetWindowRect(h, out var r)) return;
            var area = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            if (area.Width < 200 || area.Height < 200 || !OnScreen(area)) return;
            _localSettings.TezukaWindow = new[] { area.X, area.Y, area.Width, area.Height };
            _localSettingsManager.SaveSettings(_localSettings);
        }

        /// <summary>Wartet bis zu 10 s auf das Edge-Fenster der Tezuka-Seite und setzt es auf die gemerkte Lage.</summary>
        private async void PlaceTezukaWindowAsync()
        {
            var w = _localSettings.TezukaWindow;
            if (w == null || w.Length != 4 || !OnScreen(new Rectangle(w[0], w[1], w[2], w[3]))) return;
            for (int i = 0; i < 40; i++)
            {
                await Task.Delay(250);
                IntPtr h = FindEdgeAppWindow("Tezuka");
                if (h == IntPtr.Zero) continue;
                SetWindowPos(h, IntPtr.Zero, w[0], w[1], w[2], w[3], 0x0004 /* SWP_NOZORDER */);
                return;
            }
        }

        /// <summary>Oeffnet die DATV-Seite der Tezuka-Weboberflaeche als eigenes Edge-App-Fenster (ohne Tabs, damit der Button es
        /// beim zweiten Klick wieder schliessen kann); ohne Edge im Standardbrowser.</summary>
        private static void OpenTezukaPage()
        {
            string url = "http://" + TezukaMqtt.Host + "/#datv";
            try
            {
                string edge = ProgramFinder.Find("msedge.exe", @"%ProgramFiles(x86)%\Microsoft\Edge\Application", @"%ProgramW6432%\Microsoft\Edge\Application");
                if (edge != null)
                    Process.Start(new ProcessStartInfo(edge, "--app=" + url) { UseShellExecute = false });
                else
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Console.WriteLine("OpenTezukaPage fehlgeschlagen: {0}", ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // Tab "Programs" (Index 0): App-Launcher-Buttons. PCNTL/PANALY/PSETUP sind hier nur
        // Tab-Umschalter (das Fenster ist ja schon offen).
        // ------------------------------------------------------------------

        /// <summary>Beendet die Instanzen genau dieser Programmdatei normal. Zwei Buttons koennen dieselbe exe mit und ohne
        /// "--instance 2" starten: beendet wird nur die passende.</summary>
        private void CloseGently(string exePath, string arg)
        {
            try
            {
                bool wantInst2 = arg.Contains("--instance 2");
                var cmdLines = new Dictionary<int, string>();
                using (var s = new System.Management.ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='" + Path.GetFileName(exePath).Replace("'", "") + "'"))
                    foreach (System.Management.ManagementBaseObject o in s.Get())
                        cmdLines[Convert.ToInt32(o["ProcessId"])] = (o["CommandLine"] as string) ?? "";

                foreach (Process proc in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exePath)))
                {
                    try
                    {
                        if (!string.Equals(proc.MainModule.FileName, exePath, StringComparison.OrdinalIgnoreCase))
                            continue;
                        string cl;
                        cmdLines.TryGetValue(proc.Id, out cl);
                        bool isInst2 = (cl ?? "").Replace("=", " ").Contains("--instance 2");
                        if (isInst2 == wantInst2)
                            CloseOpenTunerGracefully(proc);
                    }
                    catch (Exception) { /* Zugriff verweigert / schon beendet */ }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        /// <summary>Wartezeit, bis ein OpenTuner nach CloseMainWindow beendet sein muss, sonst wird er beendet.</summary>
        private const int OpenTunerCloseWaitMs = 15000;

        /// <summary>Beendet OpenTuner normal (CloseMainWindow), damit z.B. die Longmynd-WebSocket-Sitzung sauber
        /// geschlossen wird; ein harter Kill laesst sie auf dem Pi haengen (TS-Lock, aber kein Video). Nur wenn der
        /// Prozess kein Fenster hat oder nach OpenTunerCloseWaitMs noch laeuft, wird er beendet. Das Warten laeuft
        /// im Hintergrund, die Oberflaeche bleibt bedienbar.</summary>
        private static void CloseOpenTunerGracefully(Process proc)
        {
            Task.Run(() =>
            {
                try
                {
                    if (!proc.CloseMainWindow() || !proc.WaitForExit(OpenTunerCloseWaitMs))
                    {
                        if (!proc.HasExited)
                            proc.Kill();
                    }
                }
                catch (Exception) { /* schon beendet / Zugriff verweigert */ }
            });
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        // ---- Edge-App-Fenster finden/schliessen (fuer WBCHAT im Tab "Programs") ----

        public const int WM_SYSCOMMAND = 0x0112;
        public const int SC_CLOSE = 0xF060;

        [DllImport("user32.dll")]
        public static extern int SendMessage(int hWnd, uint Msg, int wParam, int lParam);

        public static IntPtr FindEdgeAppWindow(string titlePart)
        {
            foreach (Process p in Process.GetProcessesByName("msedge"))
            {
                foreach (IntPtr h in EnumerateProcessWindowHandles(p.Id))
                {
                    int len = GetWindowTextLength(h);
                    if (len == 0) continue;

                    StringBuilder sb = new StringBuilder(len + 1);
                    GetWindowText(h, sb, sb.Capacity);

                    string wTitle = sb.ToString();

                    // Fuer Edge-Apps muss man Teile vergleichen!
                    if (wTitle.IndexOf(titlePart, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return h;
                    }
                }
            }
            return IntPtr.Zero;
        }

        private static IEnumerable<IntPtr> EnumerateProcessWindowHandles(int processId)
        {
            var handles = new List<IntPtr>();
            // Edge beendet laufend kurzlebige Prozesse: ein inzwischen beendeter hat keine Fenster (sonst Absturz beim Tezuka-Button)
            try
            {
                using (var process = Process.GetProcessById(processId))
                    foreach (ProcessThread thread in process.Threads)
                        EnumThreadWindows(thread.Id, (hWnd, lParam) => { handles.Add(hWnd); return true; }, IntPtr.Zero);
            }
            catch (InvalidOperationException) { }   // beendet, waehrend die Threads gelesen wurden
            catch (ArgumentException) { }           // schon vor GetProcessById beendet
            return handles;
        }

        private delegate bool EnumThreadDelegate(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(int dwThreadId, EnumThreadDelegate lpfn, IntPtr lParam);

        [DllImport("User32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr hWnd, [Out] StringBuilder lpString, int nMaxCount);

        [DllImport("User32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);
    }
}
