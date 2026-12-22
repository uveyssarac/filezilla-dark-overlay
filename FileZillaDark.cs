// Dark overlay for FileZilla on Windows. Leaves FileZilla itself untouched: places a
// click-through, color-inverting layer over its windows (Windows Magnification API).
// Ctrl+Shift+F12 toggles it. Exits when FileZilla exits.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    // Background and text brightness (0-1). White -> Background, black -> TextLevel.
    const float Background = 0.12f, TextLevel = 0.90f;
    // Color saturation. Negative values invert ClearType fringes correctly (sharp text) but
    // flip hues; positive values keep hues but blur text.
    const float TextSaturation = -0.5f, IconSaturation = 1f, LogSaturation = 0.35f;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MENUBARINFO { public int cb; public RECT rc; public IntPtr hMenu, hwndMenu; public int flags; }
    [StructLayout(LayoutKind.Sequential)] struct MAGCOLOREFFECT { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)] public float[] m; }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr p, EnumProc e, IntPtr l);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32")] static extern bool GetMenuBarInfo(IntPtr h, int obj, int item, ref MENUBARINFO i);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint f);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte a, uint f);
    [DllImport("user32")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint st, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr l);
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("gdi32")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int cb);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int cb);
    [DllImport("Magnification")] static extern bool MagInitialize();
    [DllImport("Magnification")] static extern bool MagUninitialize();
    [DllImport("Magnification")] static extern bool MagSetWindowSource(IntPtr h, RECT r);
    [DllImport("Magnification")] static extern bool MagSetColorEffect(IntPtr h, ref MAGCOLOREFFECT e);
    [DllImport("Magnification")] static extern bool MagSetWindowFilterList(IntPtr h, uint mode, int n, IntPtr[] list);

    const uint NOACTIVATE = 0x10, NOSIZE = 1, NOMOVE = 2;

    class Host : Form
    {
        public IntPtr Mag, Target; public RECT Last; public bool Round;
        // Regions that keep their hues: toolbar and message log (child window -> magnifier).
        public readonly Dictionary<IntPtr, IntPtr> Parts = new Dictionary<IntPtr, IntPtr>();
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.Style = unchecked((int)0x80000000);           // WS_POPUP
                p.ExStyle = 0x80000 | 0x20 | 0x80 | 0x8000000;  // LAYERED, TRANSPARENT, TOOLWINDOW, NOACTIVATE
                return p;
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        public Host(IntPtr target)
        {
            Target = target; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.Manual;
            SetLayeredWindowAttributes(Handle, 0, 255, 2);
            Mag = NewMag(TextSaturation, true);
        }

        IntPtr NewMag(float s, bool visible)
        {
            IntPtr m = CreateWindowEx(0, "Magnifier", "", visible ? 0x54000000u : 0x44000000u, 0, 0, 1, 1, Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (m == IntPtr.Zero) throw new InvalidOperationException("Could not create the Magnifier window.");
            // out = TextLevel + k * (-mean + s * (color - mean))
            float k = TextLevel - Background, b = -k * (1 + s) / 3, a = b + k * s, t = TextLevel;
            MAGCOLOREFFECT e = new MAGCOLOREFFECT { m = new float[] {
                a,b,b,0,0,  b,a,b,0,0,  b,b,a,0,0,  0,0,0,1,0,  t,t,t,0,1 } };
            MagSetColorEffect(m, ref e);
            return m;
        }

        // Refreshes the region list; returns true if it changed.
        public bool FindParts()
        {
            Dictionary<IntPtr, float> found = new Dictionary<IntPtr, float>();
            EnumChildWindows(Target, delegate(IntPtr h, IntPtr l)
            {
                StringBuilder c = new StringBuilder(64); GetClassName(h, c, 64); string n = c.ToString();
                if (n == "ToolbarWindow32") found[h] = IconSaturation;
                else if (n.StartsWith("RICHEDIT", StringComparison.OrdinalIgnoreCase)) found[h] = LogSaturation;
                return true;
            }, IntPtr.Zero);
            bool changed = false;
            foreach (IntPtr h in new List<IntPtr>(Parts.Keys))
                if (!found.ContainsKey(h)) { DestroyWindow(Parts[h]); Parts.Remove(h); changed = true; }
            foreach (IntPtr h in found.Keys)
                if (!Parts.ContainsKey(h)) { Parts[h] = NewMag(found[h], false); changed = true; }
            return changed;
        }

        public void DrawParts(RECT area)
        {
            foreach (KeyValuePair<IntPtr, IntPtr> p in Parts)
            {
                RECT r; GetWindowRect(p.Key, out r);
                r.L = Math.Max(r.L, area.L); r.T = Math.Max(r.T, area.T); r.R = Math.Min(r.R, area.R); r.B = Math.Min(r.B, area.B);
                if (!IsWindowVisible(p.Key) || r.R <= r.L || r.B <= r.T) { ShowWindow(p.Value, 0); continue; }
                SetWindowPos(p.Value, IntPtr.Zero, r.L - area.L, r.T - area.T, r.R - r.L, r.B - r.T, NOACTIVATE | 0x40);
                MagSetWindowSource(p.Value, r);
            }
        }
    }

    static DateTime nextParts = DateTime.MinValue;

    static readonly Dictionary<IntPtr, Host> hosts = new Dictionary<IntPtr, Host>();
    static readonly HashSet<IntPtr> darkTitles = new HashSet<IntPtr>();
    static HashSet<uint> pids = new HashSet<uint>();
    static bool on = true;

    static void Title(IntPtr h, bool dark)
    {
        int v = dark ? 1 : 0;
        DwmSetWindowAttribute(h, 20, ref v, 4);
        if (dark) darkTitles.Add(h);
    }

    static bool Topmost(IntPtr h) { return ((long)GetWindowLongPtr(h, -20) & 8) != 0; }

    // Area to cover, excluding the title bar.
    static bool Area(IntPtr h, out RECT r)
    {
        GetWindowRect(h, out r);
        long style = (long)GetWindowLongPtr(h, -16);
        if ((style & 0xC00000) == 0xC00000)
        {
            RECT c; POINT p = new POINT();
            GetClientRect(h, out c); ClientToScreen(h, ref p);
            r.L = p.X; r.T = p.Y; r.R = p.X + c.R; r.B = p.Y + c.B;
            MENUBARINFO m = new MENUBARINFO(); m.cb = Marshal.SizeOf(m);
            if (GetMenuBarInfo(h, -3, 0, ref m) && m.rc.B > m.rc.T && m.rc.T < r.T) r.T = m.rc.T;
        }
        return r.R - r.L > 2 && r.B - r.T > 2;
    }

    static bool Same(RECT a, RECT b) { return a.L == b.L && a.T == b.T && a.R == b.R && a.B == b.B; }

    static void Tick()
    {
        List<IntPtr> targets = new List<IntPtr>();
        if (on) EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h) || IsIconic(h)) return true;
            int cloaked; DwmGetWindowAttribute(h, 14, out cloaked, 4);
            if (cloaked != 0) return true;
            StringBuilder s = new StringBuilder(64); GetClassName(h, s, 64);
            if (s.ToString() == "SysShadow") return true;
            targets.Add(h); return true;
        }, IntPtr.Zero);

        bool changed = false;
        foreach (IntPtr h in new List<IntPtr>(hosts.Keys))
            if (!targets.Contains(h)) { hosts[h].Dispose(); hosts.Remove(h); changed = true; }
        foreach (IntPtr h in targets)
            if (!hosts.ContainsKey(h)) { hosts[h] = new Host(h); Title(h, true); changed = true; }
        if (changed || DateTime.UtcNow > nextParts)
        {
            nextParts = DateTime.UtcNow.AddMilliseconds(300);
            foreach (Host x in hosts.Values) changed |= x.FindParts();
        }
        if (changed)
        {
            List<IntPtr> all = new List<IntPtr>();
            foreach (Host x in hosts.Values) all.Add(x.Handle);
            foreach (Host x in hosts.Values)
            {
                MagSetWindowFilterList(x.Mag, 0, all.Count, all.ToArray());
                foreach (IntPtr m in x.Parts.Values) MagSetWindowFilterList(m, 0, all.Count, all.ToArray());
            }
        }

        foreach (IntPtr h in targets)
        {
            Host o = hosts[h]; RECT r;
            if (!Area(h, out r)) { if (o.Visible) o.Hide(); continue; }
            int w = r.R - r.L, ht = r.B - r.T;
            bool round = ((long)GetWindowLongPtr(h, -16) & 0xC00000) == 0xC00000 && !IsZoomed(h);
            if (!Same(r, o.Last) || round != o.Round)
            {
                SetWindowPos(o.Handle, IntPtr.Zero, r.L, r.T, w, ht, NOACTIVATE | 4);
                SetWindowPos(o.Mag, IntPtr.Zero, 0, 0, w, ht, NOACTIVATE | 4);
                int d = (int)(16 * GetDpiForWindow(h) / 96);
                SetWindowRgn(o.Handle, round ? CreateRoundRectRgn(0, -d, w + 1, ht + 1, d, d) : IntPtr.Zero, false);
                o.Last = r; o.Round = round;
            }
            MagSetWindowSource(o.Mag, r);
            o.DrawParts(r);
            if (!o.Visible) o.Show();

            // Keep the overlay directly above its target; other apps stay above both.
            IntPtr prev = GetWindow(h, 3);
            while (prev != IntPtr.Zero && prev != o.Handle && !IsWindowVisible(prev)) prev = GetWindow(prev, 3);
            if (prev != o.Handle)
            {
                bool top = Topmost(h);
                const uint F = NOACTIVATE | NOSIZE | NOMOVE;
                if (prev != IntPtr.Zero && Topmost(prev) == top) SetWindowPos(o.Handle, prev, 0, 0, 0, 0, F);
                else
                {
                    // HWND_TOP fails while the target is in the foreground (Windows puts us behind it);
                    // going topmost and back places the overlay above the foreground window.
                    SetWindowPos(o.Handle, new IntPtr(-1), 0, 0, 0, 0, F);
                    if (!top) SetWindowPos(o.Handle, new IntPtr(-2), 0, 0, 0, 0, F);
                }
            }
        }
    }

    class Hotkey : NativeWindow
    {
        public Hotkey() { CreateHandle(new CreateParams()); RegisterHotKey(Handle, 1, 2 | 4 | 0x4000, 0x7B); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x312) { on = !on; if (!on) Restore(); }
            base.WndProc(ref m);
        }
    }

    static void Restore() { foreach (IntPtr h in darkTitles) Title2(h); darkTitles.Clear(); }
    static void Title2(IntPtr h) { int v = 0; DwmSetWindowAttribute(h, 20, ref v, 4); }

    static void FindPids()
    {
        HashSet<uint> s = new HashSet<uint>();
        foreach (Process p in Process.GetProcessesByName("filezilla")) { s.Add((uint)p.Id); p.Dispose(); }
        pids = s;
    }

    [STAThread]
    static void Main()
    {
        bool first;
        using (new Mutex(true, "FileZillaDarkOverlay", out first))
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            FindPids();
            if (pids.Count == 0)
            {
                string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"FileZilla FTP Client\filezilla.exe");
                if (!File.Exists(exe)) { MessageBox.Show("FileZilla not found:\n" + exe); return; }
                Process.Start(exe);
            }
            if (!first) return;
            if (!MagInitialize()) { MessageBox.Show("Could not initialize the Windows Magnification API."); return; }
            Hotkey hk = new Hotkey();
            DateTime start = DateTime.UtcNow, next = DateTime.MinValue;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 15 };
            t.Tick += delegate
            {
                if (DateTime.UtcNow > next)
                {
                    FindPids(); next = DateTime.UtcNow.AddSeconds(1);
                    if (pids.Count == 0 && DateTime.UtcNow > start.AddSeconds(15)) { t.Stop(); Application.ExitThread(); return; }
                }
                Tick();
            };
            t.Start();
            Application.Run();
            MagUninitialize();
            GC.KeepAlive(hk);
        }
    }
}
