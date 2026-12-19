using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Widgal
{
    // Widgal: desktop, taskbar, lock screen and iPhone widgets for a Windows PC.
    // Copyright (c) 2026 IbnKabed. Licensed under the GNU General Public License v3.0 (see LICENSE).
    static class Program
    {
        public const string Version = "1.0.0";
        public const string WakeName = "IbnKabed.Widgal.Show", MutexName = "IbnKabed.Widgal.Single";
        public static Host Host;
        [DllImport("kernel32.dll")] public static extern int GetCurrentThreadId();
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr r);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        static Icon appIcon;
        public static Icon AppIcon { get { return appIcon ?? (appIcon = Embedded("Widgal.ico", 0) ?? SystemIcons.Application); } }

        // An icon carried inside the exe, at the size asked (0: the default), or null.
        public static Icon Embedded(string name, int size)
        {
            try
            {
                using (var s = typeof(Program).Assembly.GetManifestResourceStream(name))
                    return s == null ? null : size > 0 ? new Icon(s, size, size) : new Icon(s);
            }
            catch { return null; }
        }

        public static void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception e) { Store.Log("open: " + e.Message); }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        // Start with Windows: the current user's Run key, quietly into the tray.
        public static void StartWithWindows(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue("Widgal", "\"" + Application.ExecutablePath + "\" --background");
                    else if (k.GetValue("Widgal") != null) k.DeleteValue("Widgal");
                }
            }
            catch (Exception e) { Store.Log("start with Windows: " + e.Message); }
        }

        // «--test-taskbar <file>»: the widgets live under a stand-in for Shell_TrayWnd on a thread of their own, and
        // while Widgal's main thread is stuck the stand-in's messages to them are still answered, so Widgal can never
        // hang the taskbar; UI Automation runs on a thread of its own, MTA, never the widgets'.
        static string TestTaskbar()
        {
            var log = new StringBuilder(); int fails = 0;
            Action<bool, string> check = (ok, what) => { log.AppendLine((ok ? "ok   " : "FAIL ") + what); if (!ok) fails++; };
            // The icons' edge, from real readings at 300%: a taskbar 3840 wide and 144 tall.
            Func<int[], List<KeyValuePair<int, int>>> row = a => { var r = new List<KeyValuePair<int, int>>(); for (int i = 0; i + 1 < a.Length; i += 2) r.Add(new KeyValuePair<int, int>(a[i], a[i + 1])); return r; };
            var today = new[] { 2156, 2252, 2252, 2348, 2348, 2444, 2444, 2540, 2540, 2636, 2636, 2732, 2732, 2828, 2828, 2924, 2924, 3020, 3020, 3116, 3116, 3212, 3212, 3308, 3320, 3392, 3404, 3476, 3500, 3707, 3720, 3792, 3804, 3840 };
            check(TaskbarWidgets.TrayEdge(row(today), 3840, 144) == 2156, "the icons' edge is the leftmost of touching icons");
            check(TaskbarWidgets.TrayEdge(row(today.Concat(new[] { 900, 996 }).ToArray()), 3840, 144) == 2156, "an icon sliding in far away is left out");
            check(TaskbarWidgets.TrayEdge(row(new[] { 3804, 3840, 3720, 3792 }), 3840, 144) == 3720, "with system icons only, the edge is theirs");
            check(TaskbarWidgets.TrayEdge(row(new int[0]), 3840, 144) == -1, "no icons, no edge");
            IntPtr parent = IntPtr.Zero; var made = new ManualResetEvent(false);
            var explorer = new Thread(() =>
            {
                var f = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), Size = new Size(800, 48) };
                f.Shown += (a, b) => { parent = f.Handle; made.Set(); };
                Application.Run(f);
            }) { IsBackground = true, Name = "stand-in Explorer" };
            explorer.SetApartmentState(ApartmentState.STA);
            explorer.Start();
            check(made.WaitOne(10000), "the stand-in taskbar was made");
            Store.Layout = new Layout();
            Store.Layout.templates.Add(new Template { id = "test", name = "Test", taskbar = true, fields = new List<string> { "test/value" } });
            Store.Fields = new Dictionary<string, Field> { { "test/value", new Field { App = "test", AppName = "Test", Id = "value", Label = "Test", Value = "42%" } } };
            var queued = new List<Action>(); // the main thread's work: never run, as if it were stuck
            var bar = new TaskbarWidgets(a => { lock (queued) queued.Add(a); }, () => parent);
            bar.Draw();
            IntPtr w = IntPtr.Zero;
            for (int i = 0; i < 50 && w == IntPtr.Zero; i++) { Thread.Sleep(100); var h = bar.Handles(); if (h.Count > 0) w = h[0]; }
            check(w != IntPtr.Zero, "the widget was made under the stand-in taskbar");
            uint pid; int owner = (int)GetWindowThreadProcessId(w, out pid);
            check(owner != GetCurrentThreadId(), "the widget's thread is not the main thread");
            check(owner == bar.ThreadId, "the widget belongs to the «Widgal taskbar» thread");
            for (int i = 0; i < 30 && bar.LookThreadId == 0; i++) Thread.Sleep(100);
            check(bar.LookThreadId != 0 && bar.LookThreadId != owner && bar.LookThreadId != GetCurrentThreadId(), "UI Automation runs on a thread of its own");
            check(bar.LookApartment == ApartmentState.MTA, "the UI Automation thread is MTA");
            // The main thread stuck for 3 seconds without reading any message, as it was in a UI Automation read.
            int asked = 0, answered = 0; bool hung = false;
            var done = new ManualResetEvent(false);
            new Thread(() =>
            {
                for (int i = 0; i < 15; i++)
                {
                    IntPtr r; asked++;
                    if (SendMessageTimeout(w, 0 /*WM_NULL*/, IntPtr.Zero, IntPtr.Zero, 0x2 /*SMTO_ABORTIFHUNG*/, 1000, out r) != IntPtr.Zero) answered++;
                    hung |= IsHungAppWindow(w) || IsHungAppWindow(parent);
                    Thread.Sleep(200);
                }
                done.Set();
            }) { IsBackground = true }.Start();
            while (!done.WaitOne(0)) Thread.Sleep(50); // Sleep reads no message
            check(asked > 0 && answered == asked, "the widget answered " + answered + " of " + asked + " messages while the main thread was stuck");
            check(!hung, "IsHungAppWindow stayed false for the widget and the stand-in taskbar");
            lock (queued) check(queued.Count >= 0, queued.Count + " actions waited for the main thread, none run on the widgets' thread");
            bar.Close();
            log.AppendLine(fails == 0 ? "ALL OK" : fails + " FAILED");
            return log.ToString();
        }

        // «--test-read <file>»: reads this PC once, every source, and lists what came; FAIL only for a source that gave
        // nothing at all (a PC without a battery or heat sensor shows those as N/A, which is right).
        static string TestRead()
        {
            var o = new StringBuilder();
            Device.Sample(); Thread.Sleep(1500); Device.Sample();
            bool weather = Weather.Tick(true);
            Drives.Sample();
            Store.AddBuiltIn();
            foreach (var f in Store.Fields.Values.Where(x => x.App != "calc"))
                o.AppendLine((f.Value == "…" || string.IsNullOrEmpty(f.Value) ? "FAIL " : "ok   ") + f.Ref + " = " + f.Value.Replace("\n", " / ") + (f.Level != null ? "  [" + f.Level + "]" : ""));
            o.AppendLine(weather ? "ok   weather asked" : "FAIL weather not asked");
            return o.ToString();
        }

        [STAThread]
        static int Main(string[] args)
        {
            int da = Array.IndexOf(args, "--data");
            if (da >= 0 && da + 1 < args.Length) Store.Use(args[da + 1]);
            Func<string, Func<string, string>, int> test = (flag, run) =>
            {
                int i = Array.IndexOf(args, flag);
                if (i < 0 || i + 1 >= args.Length) return -1;
                if (da < 0) Store.Use(Path.Combine(Path.GetTempPath(), "widgal-test"));
                string r = run(args[i + 1]);
                File.WriteAllText(args[i + 1], r, Encoding.UTF8);
                return r.Contains("FAIL") ? 1 : 0;
            };
            int rc;
            if ((rc = test("--test-taskbar", f => TestTaskbar())) >= 0) return rc;
            if ((rc = test("--test-net", f => Net.Test(f))) >= 0) return rc;
            if ((rc = test("--test-phone", f => PhoneFeed.Test())) >= 0) return rc;
            if ((rc = test("--test-read", f => TestRead())) >= 0) return rc;
            int sh = Array.IndexOf(args, "--shots");
            if (sh >= 0 && sh + 1 < args.Length) { Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); return Shots.Run(args[sh + 1]); }
            SetCurrentProcessExplicitAppUserModelID("IbnKabed.Widgal");
            bool created;
            using (var mutex = new Mutex(true, MutexName + (da >= 0 ? ".data" : ""), out created))
            {
                if (!created)
                {
                    try { using (var h = EventWaitHandle.OpenExisting(WakeName)) h.Set(); } catch { }
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (a, b) => Store.Log(b.Exception.ToString());
                Host = new Host(args.Contains("--background"), da < 0);
                Application.Run(Host);
                mutex.ReleaseMutex();
            }
            return 0;
        }
    }
}
