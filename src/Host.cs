using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Widgal
{
    // The tray icon and everything that runs while Widgal is open: the desktop cards, the taskbar widgets, the window,
    // and the readings behind them. The device is read every 5 seconds and the weather every 30 minutes, each only while
    // a template in use (or the open window) shows it; the external drives every 10 seconds while a drives template is in
    // use. The lock screen file and the iPhone feed follow.
    class Host : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly Dictionary<string, Card> cards = new Dictionary<string, Card>();
        readonly TaskbarWidgets bar;
        readonly Control ui = new Control();
        readonly Dictionary<string, Icon> icons = new Dictionary<string, Icon>();
        MainWindow window;
        System.Threading.Timer device, sources, phoneTimer;
        int ticks;
        volatile bool weatherFresh;

        public Host(bool background, bool real)
        {
            ui.CreateControl();
            var ignore = ui.Handle;
            bar = new TaskbarWidgets(a => { try { ui.BeginInvoke(a); } catch { } });
            Store.LoadLayout();
            Store.AddBuiltIn();
            if (real && Store.Layout.startWithWindows) Program.StartWithWindows(true);
            SetState("white", "Widgal");
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open Widgal", null, (a, b) => ShowWindow());
            menu.Items.Add("Read now", null, (a, b) => Collect(true));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit", null, (a, b) => Quit());
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (a, b) => { if (b.Button == MouseButtons.Left) ToggleWindow(Cursor.Position); };
            tray.Visible = true;

            timer.Interval = Math.Max(1, Store.Layout.refreshMinutes) * 60000;
            timer.Tick += (a, b) => Collect();
            timer.Start();
            device = new System.Threading.Timer(a => DeviceTick(), null, 1000, 5000);
            sources = new System.Threading.Timer(a => SourcesTick(), null, 1500, 5000);
            phoneTimer = new System.Threading.Timer(a => PhoneTick(), null, 20000, 60000);
            ThreadPool.QueueUserWorkItem(_ => Speedtest.LoadLast());
            SyncCards();
            bar.Draw();
            Collect();
            if (!background) ShowWindow();
            var wake = new Thread(() =>
            {
                using (var h = new EventWaitHandle(false, EventResetMode.AutoReset, Program.WakeName))
                    while (true) { h.WaitOne(); try { ui.BeginInvoke((Action)(() => ShowWindow())); } catch { } }
            }) { IsBackground = true };
            wake.Start();
        }

        bool WindowOpen()
        {
            bool open = false;
            try { ui.Invoke((Action)(() => open = window != null && !window.IsDisposed && window.Visible)); } catch { }
            return open;
        }

        public void RedrawTaskbar() { ThreadPool.QueueUserWorkItem(_ => DeviceTick()); }

        void DeviceTick()
        {
            bool open = WindowOpen();
            var shown = Store.InUse().Where(Store.UsesDevice).ToList();
            if (!open && shown.Count == 0) return;
            Device.Sample(open ? null : new HashSet<string>(shown.SelectMany(t => t.fields).Where(r => r.StartsWith(Device.App + "/")).Select(r => r.Substring(Device.App.Length + 1))));
            try
            {
                ui.BeginInvoke((Action)(() =>
                {
                    Store.AddBuiltIn();
                    foreach (var c in cards.Values) if (Store.UsesDevice(c.T)) c.Invalidate();
                    if (shown.Any(t => t.taskbar)) bar.Draw();
                    if (window != null && !window.IsDisposed) window.RefreshPreview();
                    if (++ticks % 12 == 0 && shown.Any(t => !string.IsNullOrEmpty(t.lockSlot))) Store.WriteLock();
                }));
            }
            catch { }
        }

        int sourceTicks;

        // The weather (its own 30-minute pace inside Tick) and the external drives.
        void SourcesTick()
        {
            bool open = WindowOpen();
            var used = Store.InUse();
            bool changed = false;
            bool fresh = weatherFresh; weatherFresh = false;
            if (open || fresh || used.Any(Store.UsesWeather)) changed |= Weather.Tick(fresh);
            if ((open || used.Any(Store.UsesDrives)) && sourceTicks++ % 2 == 0)
            {
                string before = string.Join("|", Drives.Now.Select(f => f.Value + f.Detail));
                Drives.Sample();
                changed |= before != string.Join("|", Drives.Now.Select(f => f.Value + f.Detail));
            }
            if (!changed) return;
            try { ui.BeginInvoke((Action)(() => { Store.AddBuiltIn(); Repaint(); Store.WriteLock(); PhoneSoon(); if (window != null && !window.IsDisposed) window.RefreshPreview(); })); } catch { }
        }

        // A right click on a weather widget, or a new city in Settings: asks the weather again now.
        public void FreshWeather() { Weather.Reset(); weatherFresh = true; ThreadPool.QueueUserWorkItem(_ => SourcesTick()); }

        // A right click on a drives widget: ejects every external drive and says what could not go.
        public void EjectAll()
        {
            if (Drives.List().Count == 0) { tray.ShowBalloonTip(3000, "Widgal", "No external drive is plugged in.", ToolTipIcon.Info); return; }
            if (MessageBox.Show("Eject every external drive now?", "Widgal", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string left = Drives.EjectAll();
                try
                {
                    ui.BeginInvoke((Action)(() =>
                    {
                        Store.AddBuiltIn(); Repaint();
                        if (left == "") tray.ShowBalloonTip(3000, "Widgal", "All external drives can be unplugged.", ToolTipIcon.Info);
                        else MessageBox.Show("Some drives were not ejected:\n\n" + left + "\n\nClose what uses them and try again.", "Widgal", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }));
                }
                catch { }
            });
        }

        // The iPhone feed: each minute it asks whether an upload is due (PhoneFeed.Due). The templates and fields are
        // copied on the main thread, which owns them; the snapshot and the upload run on a pool thread.
        public void PhoneSoon() { ThreadPool.QueueUserWorkItem(_ => PhoneTick()); }

        void PhoneTick()
        {
            try
            {
                if (!PhoneFeed.Ready || !Store.Layout.templates.ToList().Any(PhoneFeed.Shown)) return;
                List<Template> ts = null; Dictionary<string, Field> fs = null;
                ui.Invoke((Action)(() =>
                {
                    ts = Store.Layout.templates.Where(PhoneFeed.Shown).Select(t => new Template { id = t.id, name = t.name, iphoneSlot = t.iphoneSlot, iphoneStyle = t.iphoneStyle, iphoneTheme = t.iphoneTheme, iphoneAccent = t.iphoneAccent, fields = t.fields.ToList() }).ToList();
                    fs = new Dictionary<string, Field>(Store.Fields);
                }));
                PhoneFeed.Send(PhoneFeed.Snapshot(ts, fs, DateTime.UtcNow, PhoneFeed.TrendOf), PhoneFeed.TimeoutMs);
                ui.BeginInvoke((Action)(() => { if (window != null && !window.IsDisposed) window.ShowPhone(); }));
            }
            catch (Exception e) { Store.Log("iphone tick: " + e.Message); }
        }

        // White: all well. Blue: reading. Orange or red: something could not be read.
        void SetState(string state, string text)
        {
            Icon icon;
            if (!icons.TryGetValue(state, out icon))
            {
                icon = Program.Embedded(state == "white" ? "Widgal-tray.ico" : "Widgal-tray-" + state + ".ico", SystemInformation.SmallIconSize.Width) ?? Program.AppIcon;
                icons[state] = icon;
            }
            tray.Icon = icon;
            tray.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text;
        }

        public void ShowWindow(Point? at = null)
        {
            if (window == null || window.IsDisposed)
            {
                window = new MainWindow();
                window.VisibleChanged += (a, b) => { if (!window.Visible) windowHidden = DateTime.Now; };
            }
            if (!window.Visible) window.PlaceAboveClock(at);
            window.Show();
            ShowWindowNative(window.Handle, 9); // SW_RESTORE
            window.BringToFront();
            window.Activate();
            RedrawTaskbar();
        }

        // A left click on the tray icon opens the window, or hides it when it is open. The click itself first takes
        // focus and hides it by Deactivate, so a show right after a hide is that same click.
        DateTime windowHidden;
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "ShowWindow")] static extern bool ShowWindowNative(IntPtr h, int c);
        void ToggleWindow(Point at)
        {
            if (window != null && !window.IsDisposed && window.Visible)
            {
                if (IsWindowEnabled(window.Handle)) window.Hide(); else window.Activate(); // a dialog of its own is open
                return;
            }
            if ((DateTime.Now - windowHidden).TotalMilliseconds < 400) return;
            ShowWindow(at);
        }

        public void ShowWindowFor(Template t) { ShowWindow(); window.SelectTemplate(t); }

        // A new card goes in the top corner of the screen, below any card already there.
        public void Place(Template t)
        {
            if (t.x >= 0) return;
            var area = Screen.PrimaryScreen.WorkingArea;
            float s; using (var g = ui.CreateGraphics()) s = g.DpiX / 96f;
            int w = (int)(t.w * s), h = (int)(t.h * s), gap = (int)(10 * s);
            int x = area.Right - w - gap, y = area.Top + gap;
            foreach (var c in cards.Values) if (c.Bounds.IntersectsWith(new Rectangle(x, y, w, h))) y = c.Bottom + gap;
            t.x = x; t.y = y;
        }

        public void SyncCards()
        {
            foreach (var id in cards.Keys.ToList())
            {
                if (Store.Layout.templates.Any(t => t.id == id && t.desktop)) continue;
                cards[id].Close(); cards.Remove(id);
            }
            foreach (var t in Store.Layout.templates.Where(t => t.desktop))
            {
                if (cards.ContainsKey(t.id)) continue;
                Place(t);
                var c = new Card(t);
                cards[t.id] = c;
                c.Show();
            }
        }

        // A field that comes or goes changes the size of «Tiles» and «Strip».
        public void Repaint() { foreach (var c in cards.Values) { c.Refit(); c.Invalidate(); } bar.Draw(); }

        public void Refit(Template t) { Card c; if (cards.TryGetValue(t.id, out c)) c.Refit(); }

        public void MoveOnBar(Template t, int dir) { bar.Swap(t, dir); }

        public void SetRefresh(int minutes)
        {
            Store.Layout.refreshMinutes = minutes;
            Store.SaveLayout();
            timer.Interval = minutes * 60000;
        }

        // Each refresh period, and «Read now»: every source is read again (all: the weather too, past its 30 minutes),
        // then the lock screen file and the iPhone feed follow.
        public void Collect(bool all = false)
        {
            SetState("blue", "Widgal: reading");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (all) { Weather.Reset(); weatherFresh = true; }
                DeviceTick();
                SourcesTick();
                try
                {
                    ui.BeginInvoke((Action)(() =>
                    {
                        Store.AddBuiltIn();
                        Store.WriteLock();
                        Repaint();
                        PhoneSoon();
                        if (window != null && !window.IsDisposed) window.DataChanged();
                        bool weatherOff = Store.InUse().Any(Store.UsesWeather) && Weather.Now.Any(f => f.Level == "bad");
                        SetState(weatherOff ? "orange" : "white", weatherOff ? "Widgal: the weather could not be read" : "Widgal");
                    }));
                }
                catch { }
            });
        }

        public void Quit()
        {
            tray.Visible = false;
            Speedtest.Stop();
            foreach (var c in cards.Values) c.Close();
            bar.Close();
            if (window != null) window.Close();
            ExitThread();
        }
    }
}
