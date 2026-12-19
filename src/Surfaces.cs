using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Widgal
{
    // Desktop cards: Windows has no desktop widgets, so each card is Widgal's own borderless window beneath every other
    // window. Taskbar widgets: one child window of the taskbar per template, drawn with per-pixel alpha.
    class Card : Form
    {
        public readonly Template T;
        readonly float s;
        Point drag; bool dragging;
        const int WM_WINDOWPOSCHANGING = 0x46, WM_NCHITTEST = 0x84, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;
        const uint SWP_NOZORDER = 0x4;
        static readonly IntPtr HWND_BOTTOM = (IntPtr)1;

        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

        public Card(Template t)
        {
            T = t;
            using (var g = CreateGraphics()) s = g.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true; BackColor = Color.FromArgb(1, 2, 3); TransparencyKey = BackColor;
            MinimumSize = new Size((int)(60 * s), (int)(40 * s));
            Fit();
            Bounds = new Rectangle(t.x, t.y, (int)(t.w * s), (int)(t.h * s));
            if (t.x >= 0) Bounds = Inside(Bounds);
            var menu = new ContextMenuStrip();
            menu.Items.Add("Edit template", null, (a, b) => Program.Host.ShowWindowFor(T));
            menu.Items.Add("Hide from desktop", null, (a, b) => { T.desktop = false; Store.SaveLayout(); Program.Host.SyncCards(); });
            ContextMenuStrip = menu;
        }

        // «Tiles» and «Strip» take their size from their fields; the other shapes keep the user's.
        void Fit() { var f = Painter.Fixed(T); if (!f.IsEmpty) { T.w = f.Width; T.h = f.Height; } }
        public void Refit() { Fit(); Size = new Size((int)(T.w * s), (int)(T.h * s)); }

        protected override CreateParams CreateParams
        {
            // A calculator takes the keyboard, so only it may become the active window.
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /*TOOLWINDOW*/; if (T == null || !T.fields.Contains(Calc.Ref)) cp.ExStyle |= 0x08000000 /*NOACTIVATE*/; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        RectangleF padArea;
        protected override void OnPaint(PaintEventArgs e) { padArea = Painter.Paint(e.Graphics, ClientRectangle, T, s); }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (padArea.IsEmpty) return;
            Calc.For(T.id).Typed(e.KeyChar);
            Invalidate();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (!padArea.IsEmpty && Calc.For(T.id).Click(padArea, e.Location, s)) { Invalidate(); return; }
            dragging = true; drag = e.Location;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) Location = new Point(Left + e.X - drag.X, Top + e.Y - drag.Y);
        }
        protected override void OnMouseUp(MouseEventArgs e) { if (dragging) { dragging = false; Bounds = Inside(Bounds); Remember(); } }
        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); Bounds = Inside(Bounds); Remember(); }

        // A card dropped past the screen's edge comes back within it: the working
        // area of the screen it mostly sits on, so never under the taskbar either.
        static Rectangle Inside(Rectangle b)
        {
            var wa = Screen.FromRectangle(b).WorkingArea;
            int w = Math.Min(b.Width, wa.Width), h = Math.Min(b.Height, wa.Height);
            int x = Math.Max(wa.Left, Math.Min(b.X, wa.Right - w)), y = Math.Max(wa.Top, Math.Min(b.Y, wa.Bottom - h));
            return new Rectangle(x, y, w, h);
        }

        void Remember()
        {
            T.x = Left; T.y = Top; T.w = (int)(Width / s); T.h = (int)(Height / s);
            Store.SaveLayout();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_WINDOWPOSCHANGING)
            {
                var wp = (WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(WINDOWPOS));
                wp.hwndInsertAfter = HWND_BOTTOM;
                wp.flags &= ~SWP_NOZORDER;
                Marshal.StructureToPtr(wp, m.LParam, false);
            }
            base.WndProc(ref m);
            if (m.Msg == WM_NCHITTEST && (int)m.Result == 1 && !Painter.IsFixed(T))
            {
                var p = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
                int c = (int)(18 * s), e = (int)(7 * s), w = ClientSize.Width, h = ClientSize.Height;
                bool l = p.X < e, r = p.X >= w - e, t = p.Y < e, b = p.Y >= h - e, nearL = p.X < c, nearR = p.X >= w - c, nearT = p.Y < c, nearB = p.Y >= h - c;
                if ((t && nearL) || (l && nearT)) m.Result = (IntPtr)HTTOPLEFT;
                else if ((t && nearR) || (r && nearT)) m.Result = (IntPtr)HTTOPRIGHT;
                else if (nearB && nearR) m.Result = (IntPtr)HTBOTTOMRIGHT;
                else if (nearB && nearL) m.Result = (IntPtr)HTBOTTOMLEFT;
                else if (l) m.Result = (IntPtr)HTLEFT;
                else if (r) m.Result = (IntPtr)HTRIGHT;
                else if (t) m.Result = (IntPtr)HTTOP;
                else if (b) m.Result = (IntPtr)HTBOTTOM;
            }
        }
    }

    // Widgets inside the taskbar itself, shaped like its weather but with no
    // icon: the value and its name under it, with no frame and the taskbar's own colour behind them. Windows has no API
    // for this, so it is TrafficMonitor's way: child windows of the taskbar, drawn with per-pixel alpha, one per
    // template so each moves on its own. A new one starts beside the weather when the weather
    // shows, else just before the tray icons; the user drags it left or right, never over another or the tray,
    // and it stays there. A left click does nothing; on the disks template a right click copies its log
    // A timer puts them back when Explorer restarts.
    // The taskbar widgets are child windows of Explorer's Shell_TrayWnd, so Explorer waits on the thread that owns them:
    // when that thread stops reading its messages the whole taskbar hangs. So they live on their own thread («Widgal taskbar») that only reads messages,
    // draws and moves them: never UI Automation, a file, a lock held by another thread, a process or a wait. UI
    // Automation runs on a thread of its own with no window («Widgal taskbar look», MTA); the data comes ready from the
    // main thread (Frame), and saving or acting goes back to it with Main, never waited for. --test-taskbar checks it.
    class TaskbarWidgets
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern IntPtr FindWindow(string c, string n);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);

        // What the main thread hands over: the taskbar templates, their rows and the disks' look, read there.
        public class Frame
        {
            public List<Template> list = new List<Template>();
            public Dictionary<string, List<Field>> rows = new Dictionary<string, List<Field>>();
            public HashSet<string> drives = new HashSet<string>(), weather = new HashSet<string>(), net = new HashSet<string>();
            public List<Field> Rows(Template t) { List<Field> r; return rows.TryGetValue(t.id, out r) ? r : new List<Field>(); }
        }

        System.Windows.Forms.Timer watch;
        readonly Dictionary<string, TaskbarWidget> shown = new Dictionary<string, TaskbarWidget>();
        public readonly float s;
        public IntPtr Tray;
        public volatile int TrayLeft = -1, WeatherRight = -1;
        volatile bool seen; // the look thread has read the taskbar once: only then are new widgets placed and old ones docked
        bool docked;
        static System.Windows.Automation.Condition marks;
        volatile Frame frame = new Frame();
        Control post;
        public readonly Action<Action> Main;
        readonly Func<IntPtr> findTray;
        public int ThreadId, LookThreadId;
        public ApartmentState LookApartment;

        public TaskbarWidgets(Action<Action> main, Func<IntPtr> findTray = null)
        {
            Main = main;
            this.findTray = findTray ?? (() => FindWindow("Shell_TrayWnd", null));
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;
            var ready = new ManualResetEvent(false);
            var ui = new Thread(() =>
            {
                ThreadId = Program.GetCurrentThreadId();
                post = new Control(); post.CreateControl(); var ignore = post.Handle;
                watch = new System.Windows.Forms.Timer { Interval = 3000 };
                watch.Tick += (a, b) => DrawNow(false);
                watch.Start();
                ready.Set();
                Application.Run();
            }) { IsBackground = true, Name = "Widgal taskbar" };
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ready.WaitOne();
            var look = new Thread(Looker) { IsBackground = true, Name = "Widgal taskbar look" };
            look.SetApartmentState(ApartmentState.MTA);
            look.Start();
        }

        // Runs on the widgets' thread, never waited for.
        public void Post(Action a)
        {
            try { post.BeginInvoke((Action)(() => { try { a(); } catch (Exception e) { Store.Log("taskbar: " + e.Message); } })); } catch { }
        }

        // From the widgets' thread: saved by the main thread.
        public void Save() { Main(Store.SaveLayout); }

        public void Close()
        {
            Post(() => { watch.Stop(); foreach (var w in shown.Values) w.Gone(); shown.Clear(); Application.ExitThread(); });
        }

        // Called on the main thread: reads the data there, then the widgets are drawn on their own thread.
        // render false (the 3-second watch): only puts back what Explorer lost and follows the icons; the widgets are
        // drawn again only when their values change (redrawing unchanged ones was most of the cost).
        public void Draw()
        {
            var f = new Frame();
            f.list = Store.Layout.templates.Where(t => t.taskbar).ToList();
            foreach (var t in f.list)
            {
                var r = Store.Rows(t);
                f.rows[t.id] = r;
                string first = r.Where(x => x.Ref != Calc.Ref).Select(x => x.App).FirstOrDefault();
                if (first == Drives.App) f.drives.Add(t.id);          // a right click ejects every external drive
                if (first == Weather.App) f.weather.Add(t.id);        // a right click asks the weather again
                if (t.fields.Count > 0 && t.fields[0] == Device.App + "/net") f.net.Add(t.id);     // the widget shows Net
            }
            frame = f;
            Post(() => DrawNow(true));
        }

        public Frame Now { get { return frame; } }

        bool lastLight;

        void DrawNow(bool render)
        {
            try
            {
                var f = frame;
                var list = f.list;
                foreach (var id in shown.Keys.ToList())
                    if (!list.Any(t => t.id == id)) { shown[id].Gone(); shown.Remove(id); }
                if (list.Count == 0) return;
                var now = findTray();
                if (now == IntPtr.Zero) return;
                if (now != Tray) { Tray = now; seen = false; Kick(); }
                RECT c; GetClientRect(Tray, out c);
                bool light = Light();
                if (light != lastLight) { lastLight = light; render = true; }
                foreach (var t in list)
                {
                    TaskbarWidget w;
                    if (!shown.TryGetValue(t.id, out w)) shown[t.id] = w = new TaskbarWidget(this, t);
                    if (render || w.Lost) w.Paint(c.B, light);
                }
                if (!seen) { foreach (var t in list) if (t.barX >= 0) shown[t.id].Place(); return; }
                // New ones line up beside the weather, or leftward from the tray, after those already placed.
                int gap = (int)(4 * s), trayLeft = TrayLeft, weatherRight = WeatherRight;
                foreach (var t in list.Where(t => t.barX < 0))
                {
                    var w = shown[t.id];
                    if (weatherRight > 0) t.barX = shown.Values.Where(o => o != w && o.T.barX >= weatherRight).Select(o => o.T.barX + o.Width + gap).DefaultIfEmpty(weatherRight + gap).Max();
                    else t.barX = shown.Values.Where(o => o != w && o.T.barX >= 0).Select(o => o.T.barX - gap).DefaultIfEmpty((trayLeft > 0 ? trayLeft : c.R) - (int)(8 * s)).Min() - w.Width;
                    t.barX = Math.Max(0, Math.Min(Max(w), t.barX));
                    Redock();
                    Save();
                }
                // Widgets placed before docking existed are docked once by where they stand.
                if (!docked && trayLeft > 0) { docked = true; if (!shown.Values.Any(o => o.T.barTray >= 0)) { Redock(true); Save(); } }
                Follow();
                foreach (var t in list) shown[t.id].Place();
            }
            catch (Exception e) { Store.Log("taskbar: " + e.Message); }
        }

        // Widgets placed against the tray icons, or against one that is, follow the icons: an icon
        // that comes pushes them left, one that goes lets them back right. Decided when the user drops or swaps one.
        // first: widgets placed before docking existed, whose icons may have changed since; the rightmost one counts
        // as against the icons when it stands in the right half of the taskbar.
        public void Redock(bool first = false)
        {
            int trayLeft = TrayLeft;
            if (trayLeft <= 0) return;
            int edge = trayLeft, near = (int)(16 * s);
            bool chain = true;
            foreach (var w in shown.Values.Where(o => o.T.barX >= 0).OrderByDescending(o => o.T.barX))
            {
                int gap = edge - (w.T.barX + w.Width);
                if (first && edge == trayLeft && w.T.barX > trayLeft / 2) gap = (int)(8 * s);
                if (chain && gap <= near && gap >= -near) { w.T.barTray = Gap; edge = w.T.barX; }
                else { chain = false; w.T.barTray = -1; }
            }
        }

        // An icon that comes or goes beside the clock changes the taskbar's tree, and UI Automation says so at once
        // (waiting for the next round took seconds). The edge is read 0.3 s later and again at
        // 0.9 s, after the icon's slide; many changes in a row make one move. All of it on the look thread, which owns
        // no window, so Explorer answering UI Automation never waits on a thread that waits on it.
        readonly AutoResetEvent kick = new AutoResetEvent(false);
        readonly object gate = new object();
        DateTime due = DateTime.MinValue; // the next read; MinValue: now
        bool again;
        void Kick() { lock (gate) { due = DateTime.MinValue; again = false; } kick.Set(); }

        void Looker()
        {
            LookThreadId = Program.GetCurrentThreadId();
            LookApartment = Thread.CurrentThread.GetApartmentState();
            IntPtr listening = IntPtr.Zero;
            System.Windows.Automation.AutomationElement listened = null;
            System.Windows.Automation.StructureChangedEventHandler onChange = (a, b) =>
            {
                lock (gate) { if (due > DateTime.Now.AddMilliseconds(300)) due = DateTime.Now.AddMilliseconds(300); again = true; }
                kick.Set();
            };
            while (true)
            {
                TimeSpan wait;
                lock (gate) wait = due - DateTime.Now;
                if (wait > TimeSpan.Zero) { kick.WaitOne(wait > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : wait); continue; }
                try
                {
                    var tray = findTray();
                    if (tray == IntPtr.Zero || frame.list.Count == 0) { lock (gate) due = DateTime.Now.AddSeconds(10); continue; } // nothing on the taskbar: no UI Automation
                    if (tray != listening)
                    {
                        try
                        {
                            if (listened != null) System.Windows.Automation.Automation.RemoveStructureChangedEventHandler(listened, onChange);
                            listened = System.Windows.Automation.AutomationElement.FromHandle(tray);
                            System.Windows.Automation.Automation.AddStructureChangedEventHandler(listened, System.Windows.Automation.TreeScope.Subtree, onChange);
                            listening = tray;
                        }
                        catch (Exception e) { Store.Log("taskbar listen: " + e.Message); listened = null; }
                    }
                    int left, weather;
                    Look(tray, out left, out weather);
                    TrayLeft = left; WeatherRight = weather; seen = true;
                    Post(() => DrawNow(false));
                }
                catch (Exception e) { Store.Log("taskbar look: " + e.Message); }
                lock (gate)
                {
                    // Read again at 0.9 s after a change, then every 10 seconds as the fallback (about 20 ms each).
                    if (again) { again = false; due = DateTime.Now.AddMilliseconds(600); }
                    else if (due <= DateTime.Now) due = DateTime.Now.AddSeconds(10);
                }
            }
        }

        // One gap between docked widgets and before the icons, however far apart they were dropped.
        int Gap { get { return (int)(4 * s); } }
        // Between the last widget and the icons' buttons (70% of the distance it was). The button's own
        // margin around its icon makes up the rest, so the text-to-icon space matches the text-to-text space.
        int BeforeIcons { get { return (int)(0.7f * s); } }

        // Lays the docked widgets out from the icons' edge leftward, one Gap apart; saved only when one moved.
        void Follow()
        {
            int trayLeft = TrayLeft;
            if (trayLeft <= 0) return;
            int edge = trayLeft, floor = Math.Max(0, WeatherRight);
            var chain = shown.Values.Where(o => o.T.barTray >= 0 && o.T.barX >= 0).OrderByDescending(o => o.T.barX).ToList();
            if (chain.Any(w => w.Dragging)) return;
            var xs = new List<int>();
            bool first = true;
            foreach (var w in chain) { edge -= (first ? BeforeIcons : Gap) + w.Width; xs.Add(edge); first = false; }
            // A chain that would not fit is a wrong reading of the icons, never a reason to stack the widgets.
            if (xs.Count == 0 || xs.Last() < floor) return;
            bool moved = false;
            for (int i = 0; i < chain.Count; i++) if (chain[i].T.barX != xs[i]) { chain[i].T.barX = xs[i]; moved = true; }
            if (moved) Save();
        }

        // The furthest right a widget may go: up to the tray icons.
        public int Max(TaskbarWidget w)
        {
            RECT c; GetClientRect(Tray, out c);
            int trayLeft = TrayLeft;
            return (trayLeft > 0 ? trayLeft : c.R) - w.Width - BeforeIcons;
        }

        // The window's «Left» and «Right» swap a widget with its neighbour on that side:
        // dragging stops at neighbours, so the order changes here, not with the mouse in the taskbar.
        public void Swap(Template t, int dir) { Post(() => SwapNow(t, dir)); }

        void SwapNow(Template t, int dir)
        {
            TaskbarWidget me;
            if (!shown.TryGetValue(t.id, out me) || t.barX < 0) return;
            var other = shown.Values.Where(o => o != me && o.T.barX >= 0 && (dir < 0 ? o.T.barX < t.barX : o.T.barX > t.barX))
                .OrderBy(o => Math.Abs(o.T.barX - t.barX)).FirstOrDefault();
            if (other == null) return;
            var a = dir < 0 ? other : me; var b = dir < 0 ? me : other;
            int start = a.T.barX, between = b.T.barX - (a.T.barX + a.Width);
            b.T.barX = start;
            a.T.barX = start + b.Width + Math.Max(0, between);
            Redock();
            Save();
            a.Place(); b.Place();
        }

        // While one is dragged it stops at its neighbours, so two never sit on each other.
        public int Limit(TaskbarWidget w, int x)
        {
            int gap = (int)(2 * s), lo = 0, hi = Max(w), mid = w.T.barX + w.Width / 2;
            foreach (var o in shown.Values)
            {
                if (o == w || o.T.barX < 0) continue;
                if (o.T.barX + o.Width / 2 <= mid) lo = Math.Max(lo, o.T.barX + o.Width + gap);
                else hi = Math.Min(hi, o.T.barX - w.Width - gap);
            }
            return Math.Max(lo, Math.Min(hi, x));
        }

        // Where the tray icons begin and the weather ends, in the taskbar's own pixels, read through UI Automation.
        // Only on the look thread.
        static void Look(IntPtr tray, out int trayLeft, out int weatherRight)
        {
            trayLeft = -1; weatherRight = -1;
            RECT w; GetWindowRect(tray, out w);
            var root = System.Windows.Automation.AutomationElement.FromHandle(tray);
            if (marks == null)
                marks = new System.Windows.Automation.OrCondition(new[] { "WidgetsButton", "SystemTrayIcon", "NotifyItemIcon" }
                    .Select(n => (System.Windows.Automation.Condition)new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty, n)).ToArray());
            var icons = new List<KeyValuePair<int, int>>(); // left, right, in the taskbar's pixels
            foreach (System.Windows.Automation.AutomationElement e in root.FindAll(System.Windows.Automation.TreeScope.Descendants, marks))
            {
                string id = e.Current.AutomationId;
                var b = e.Current.BoundingRectangle;
                if (b.IsEmpty || b.Width <= 0) continue;
                if (id == "WidgetsButton") weatherRight = (int)b.Right - w.L;
                else icons.Add(new KeyValuePair<int, int>((int)b.Left - w.L, (int)b.Right - w.L));
            }
            trayLeft = TrayEdge(icons, w.R - w.L, w.B - w.T);
        }

        // The icons' left edge: from the rightmost icon leftward, each icon that touches the one to its right (a gap
        // under a third of the taskbar's height: 12-24 px at 300%). An icon still sliding in stands
        // apart and is left out until it arrives. TrayNotifyWnd's rectangle is not used: after
        // sign-in it keeps its first, narrow size until an icon is added, so the leftmost icons would be dropped and the
        // widgets would sit on them.
        public static int TrayEdge(List<KeyValuePair<int, int>> icons, int width, int tall)
        {
            var line = icons.Where(i => i.Value > i.Key && i.Key >= 0 && i.Value <= width + 2).OrderByDescending(i => i.Value).ToList();
            if (line.Count == 0) return -1;
            int edge = line[0].Key, near = Math.Max(4, tall / 3);
            foreach (var i in line.Skip(1))
            {
                if (i.Value < edge - near) break;
                edge = Math.Min(edge, i.Key);
            }
            return edge;
        }

        static bool Light()
        {
            try { return (int)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) == 1; }
            catch { return false; }
        }

        public List<IntPtr> Handles() { var r = new List<IntPtr>(); foreach (var w in shown.Values) if (w.Handle != IntPtr.Zero) r.Add(w.Handle); return r; }
    }

    // One template in the taskbar: data only, its first field's value and the field's name under it; no icon.
    class TaskbarWidget : NativeWindow
    {
        const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
        const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_SETCURSOR = 0x20, WM_MOUSEACTIVATE = 0x21, WM_RBUTTONUP = 0x205, WM_CONTEXTMENU = 0x7B;
        const uint SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        readonly TaskbarWidgets bar;
        public readonly Template T;
        public int Width;
        int grabX, grabLeft;
        bool dragging;

        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SZ { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr h);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr i, int id);
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, IntPtr ptDst, ref SZ size, IntPtr src, ref PT ptSrc, int key, ref BLEND b, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

        public TaskbarWidget(TaskbarWidgets bar, Template t) { this.bar = bar; T = t; }

        // Explorer restarted, or the widget was never made: it has to be drawn again.
        public bool Lost { get { return Handle == IntPtr.Zero || !IsWindow(Handle) || GetParent(Handle) != bar.Tray; } }

        public void Gone()
        {
            if (tip != IntPtr.Zero) { try { DestroyWindow(tip); } catch { } tip = IntPtr.Zero; tipShown = null; }
            if (Handle != IntPtr.Zero) try { DestroyHandle(); } catch { }
        }

        public void Paint(int tall, bool light)
        {
            if (Handle == IntPtr.Zero || !IsWindow(Handle) || GetParent(Handle) != bar.Tray)
            {
                Gone();
                CreateHandle(new CreateParams { Caption = "Widgal", Parent = bar.Tray, Style = WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS, ExStyle = WS_EX_LAYERED | WS_EX_NOACTIVATE, Width = 1, Height = 1 });
            }
            lastTall = tall; lastLight = light;
            using (var bmp = Render(tall, light)) { Width = bmp.Width; Push(bmp); }
            Tip();
        }

        // The hover text, only on the GPU memory widget: used of the ceiling and the free RAM, nothing
        // else. Windows' own tooltip control, subclassing this window: messages only, nothing that waits, so it
        // keeps the taskbar thread's rule. It has no owner, so it never ties itself to Explorer's windows.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TOOLINFO { public int cbSize; public uint uFlags; public IntPtr hwnd, uId; public RECT rect; public IntPtr hinst; public string lpszText; public IntPtr lParam, reserved; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref TOOLINFO l);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        const int TTM_ADDTOOLW = 0x432, TTM_UPDATETIPTEXTW = 0x439, TTM_SETMAXTIPWIDTH = 0x418, TTM_SETDELAYTIME = 0x403;
        const uint TTF_IDISHWND = 0x1, TTF_RTLREADING = 0x4, TTF_SUBCLASS = 0x10;
        IntPtr tip, tipFor;
        string tipText, tipShown;

        void Tip()
        {
            try
            {
                if (tip != IntPtr.Zero && (tipFor != Handle || string.IsNullOrEmpty(tipText))) { DestroyWindow(tip); tip = IntPtr.Zero; tipShown = null; }
                if (string.IsNullOrEmpty(tipText) || tipText == tipShown) return;
                var ti = new TOOLINFO { uFlags = TTF_IDISHWND | TTF_SUBCLASS | TTF_RTLREADING, hwnd = Handle, uId = Handle, lpszText = tipText };
                ti.cbSize = Marshal.SizeOf(typeof(TOOLINFO));
                if (tip == IntPtr.Zero)
                {
                    tip = CreateWindowEx(0x8 /*WS_EX_TOPMOST*/, "tooltips_class32", null, unchecked((int)0x80000000) /*WS_POPUP*/ | 0x1 /*TTS_ALWAYSTIP*/ | 0x2 /*TTS_NOPREFIX*/,
                        0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    if (tip == IntPtr.Zero) return;
                    tipFor = Handle;
                    SendMessage(tip, TTM_SETMAXTIPWIDTH, IntPtr.Zero, (IntPtr)(int)(400 * bar.s));
                    SendMessage(tip, TTM_SETDELAYTIME, (IntPtr)2 /*TTDT_AUTOPOP*/, (IntPtr)30000);
                    SendMessage(tip, TTM_ADDTOOLW, IntPtr.Zero, ref ti);
                }
                else SendMessage(tip, TTM_UPDATETIPTEXTW, IntPtr.Zero, ref ti);
                tipShown = tipText;
            }
            catch { }
        }

        int lastTall; bool lastLight;
        // The room on each side of a widget's text.
        public const float Pad = 4;
        public bool Dragging { get { return dragging; } }

        // A widget never narrows while Widgal runs: a value going from 42% to 8% would pull
        // every docked neighbour along, so the widgets seemed to slide by themselves. Its text is centred instead.
        float widest;
        string shape;
        float Grow(float inner, float pad) { widest = Math.Max(widest, inner); return widest; }

        public void Place()
        {
            if (dragging || Handle == IntPtr.Zero) return;
            T.barX = Math.Max(0, Math.Min(bar.Max(this), T.barX));
            SetWindowPos(Handle, IntPtr.Zero /*HWND_TOP*/, T.barX, 0, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        const string WindArrows = "⬆⬈➡⬊⬇⬋⬅⬉";

        Bitmap Render(int tall, bool light)
        {
            float s = bar.s, pad = Pad * s, line = 16 * s;
            Color fore = light ? Color.FromArgb(26, 26, 26) : Color.White, sub = light ? Color.FromArgb(96, 96, 96) : Color.FromArgb(200, 200, 200);
            var f = bar.Now.Rows(T).FirstOrDefault(r => r.Ref != Calc.Ref);
            string value = f == null ? "—" : f.Value.Split('\n')[0], label = f == null ? T.name : f.Label;
            tipText = f != null && f.App == Device.App && f.Id == "gpu" ? f.Detail : null;
            int dir = -1;
            float arrow = 0, gap = 0;
            using (var fText = new Font("Segoe UI", 12 * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var rtl = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
            {
                float text;
                using (var probe = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(probe))
                {
                    // Measured as if every number had at least two digits, so 8% already has the room 42% needs.
                    string room = System.Text.RegularExpressions.Regex.Replace(value, @"\d+", m => new string('0', Math.Max(2, m.Length)));
                    text = Math.Min(160 * s, Math.Max(g.MeasureString(room, fText, 1000, rtl).Width + arrow + gap, g.MeasureString(label, fText, 1000, rtl).Width)) + 2 * s;
                }
                // Before its data comes (the template's name, or «…») the width is not kept: a Bluetooth field arrives
                // seconds after start, and the long name it showed meanwhile left the widget too wide.
                // The width is kept only while the value keeps its shape (its digits aside), so every widget ends where
                // its text does.
                if (f != null && value != "…")
                {
                    string now = label + "|" + System.Text.RegularExpressions.Regex.Replace(value, @"\d+", "0");
                    if (now != shape) { shape = now; widest = 0; }
                    // No longer kept at its widest (the gaps between widgets must be equal): the room
                    // for two digits already keeps 8% as wide as 42%, so only a third digit (100%) widens it for a while.
                }
                var bmp = new Bitmap(Math.Max(1, (int)Math.Ceiling(text + 2 * pad)), Math.Max(1, tall), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    // Alpha 1: invisible, yet it still takes the mouse, so the whole widget can be dragged.
                    g.Clear(Color.FromArgb(1, 0, 0, 0));
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    float top = (tall - 2 * line) / 2;
                    Color vc = f != null && (f.Level == "warn" || f.Level == "bad") ? Theme.Of(f.Level) : fore;
                    if (dir < 0) using (var b = new SolidBrush(vc)) g.DrawString(value, fText, b, new RectangleF(pad, top, text, line + 4 * s), rtl);
                    Color lc = sub;
                    using (var b = new SolidBrush(lc)) g.DrawString(label, fText, b, new RectangleF(pad, top + line, text, line + 4 * s), rtl);
                }
                return bmp;
            }
        }

        void Push(Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
            try
            {
                var size = new SZ { W = bmp.Width, H = bmp.Height }; var src = new PT();
                var blend = new BLEND { Op = 0, Flags = 0, Alpha = 255, Format = 1 /*AC_SRC_ALPHA*/ };
                UpdateLayeredWindow(Handle, screen, IntPtr.Zero, ref size, mem, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
            }
            finally { SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_MOUSEACTIVATE: m.Result = (IntPtr)3; return; // MA_NOACTIVATE: the taskbar keeps the focus
                case WM_SETCURSOR: SetCursor(LoadCursor(IntPtr.Zero, 32644 /*IDC_SIZEWE*/)); m.Result = (IntPtr)1; return;
                case WM_LBUTTONDOWN: SetCapture(Handle); dragging = true; grabX = Cursor.Position.X; grabLeft = T.barX; return;
                case WM_MOUSEMOVE:
                    if (dragging && Math.Abs(Cursor.Position.X - grabX) > 3 * bar.s)
                    {
                        T.barX = bar.Limit(this, grabLeft + Cursor.Position.X - grabX); SetWindowPos(Handle, IntPtr.Zero, T.barX, 0, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
                    }
                    return;
                case WM_LBUTTONUP:
                    if (dragging)
                    {
                        dragging = false; ReleaseCapture();
                        // A press that did not move leaves the widget where it was: the left button only drags.
                        if (Math.Abs(Cursor.Position.X - grabX) <= 3 * bar.s) { T.barX = grabLeft; if (bar.Now.weather.Contains(T.id)) bar.Main(Weather.OpenApp); }
                        else { bar.Redock(); bar.Save(); }
                    }
                    return;
                // The right button acts per template, and the taskbar's own menu does not open over it. Never done on this
                // thread: it must keep reading Explorer's messages, so the work goes to the main thread.
                case WM_RBUTTONUP:
                    {
                        RECT r; GetWindowRect(Handle, out r); var at = new Rectangle(r.L, r.T, r.R - r.L, r.B - r.T);
                        if (bar.Now.drives.Contains(T.id)) { bar.Main(() => Program.Host.EjectAll()); return; }
                        if (bar.Now.weather.Contains(T.id)) { bar.Main(() => Program.Host.FreshWeather()); return; }
                        if (bar.Now.net.Contains(T.id)) { bar.Main(() => NetFlyout.Toggle(at)); return; }
                        break;
                    }
                case WM_CONTEXTMENU: if (bar.Now.drives.Contains(T.id) || bar.Now.weather.Contains(T.id) || bar.Now.net.Contains(T.id)) return; break;
            }
            base.WndProc(ref m);
        }
    }
}
