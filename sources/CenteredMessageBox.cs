using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DH1RK
{
    /// <summary>Meldungen mittig ueber der App. Windows stellt eine MessageBox auch mit Besitzer in die
    /// Bildschirmmitte. Der Name verdeckt innerhalb von DH1RK absichtlich System.Windows.Forms.MessageBox, damit
    /// jeder Aufruf hier landet. Eigene Dialoge (Form) nutzen FormStartPosition.CenterParent.</summary>
    internal static class MessageBox
    {
        public static DialogResult Show(string text) { return Show(null, text, "", MessageBoxButtons.OK, MessageBoxIcon.None); }

        public static DialogResult Show(string text, string caption) { return Show(null, text, caption, MessageBoxButtons.OK, MessageBoxIcon.None); }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon) { return Show(null, text, caption, buttons, icon); }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon,
            MessageBoxDefaultButton preset = MessageBoxDefaultButton.Button1)
        {
            var app = owner as Form ?? Form.ActiveForm ?? Application.OpenForms.Cast<Form>().FirstOrDefault();
            // Hauptfenster ausgeblendet (Kompaktansicht): die Meldung gehoert zum sichtbaren Fenster
            if (app != null && !app.Visible)
            {
                app = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Visible) ?? app;
                if (app.Visible) owner = app;
            }
            if (app == null || app.WindowState == FormWindowState.Minimized)
                return System.Windows.Forms.MessageBox.Show(owner, text, caption, buttons, icon, preset);

            var bounds = app.DesktopBounds;
            IntPtr hook = IntPtr.Zero;
            HookProc proc = (code, wParam, lParam) =>
            {
                // Beim Aktivieren steht die Groesse der Meldung fest, sie ist aber noch nicht zu sehen
                if (code == HcbtActivate && IsDialog(wParam) && GetWindowRect(wParam, out var r))
                {
                    int width = r.Right - r.Left, height = r.Bottom - r.Top;
                    var area = Screen.FromRectangle(bounds).WorkingArea;
                    var at = new Point(bounds.Left + (bounds.Width - width) / 2, bounds.Top + (bounds.Height - height) / 2);
                    at.X = Math.Max(area.Left, Math.Min(at.X, area.Right - width));
                    at.Y = Math.Max(area.Top, Math.Min(at.Y, area.Bottom - height));
                    SetWindowPos(wParam, IntPtr.Zero, at.X, at.Y, 0, 0, NoSizeNoZOrderNoActivate);
                    UnhookWindowsHookEx(hook);
                    hook = IntPtr.Zero;
                }
                return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
            };
            hook = SetWindowsHookEx(WhCbt, proc, IntPtr.Zero, GetCurrentThreadId());
            try { return System.Windows.Forms.MessageBox.Show(owner, text, caption, buttons, icon, preset); }
            finally
            {
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                GC.KeepAlive(proc);
            }
        }

        private static bool IsDialog(IntPtr window)
        {
            var name = new StringBuilder(16);
            GetClassName(window, name, name.Capacity);
            return name.ToString() == "#32770";
        }

        private const int WhCbt = 5, HcbtActivate = 5;
        private const uint NoSizeNoZOrderNoActivate = 0x0001 | 0x0004 | 0x0010;

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int max);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    }
}
