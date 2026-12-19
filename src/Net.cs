using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Widgal
{
    // «Net»: the internet speed with no traffic of its own. The live speed is the network adapter's own byte counters
    // (64-bit In/Out octets, read through .NET's GetIPStatistics), their growth over time, so it moves with every real
    // download and upload and costs nothing else. The adapter is the one Windows routes the internet through
    // (GetBestInterface toward 8.8.8.8: a lookup in the local routing table, nothing is sent). Megabits per second.
    static class Net
    {
        [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint dest, out uint index);
        static readonly object gate = new object();
        static System.Net.NetworkInformation.NetworkInterface nic;
        static DateTime pickedAt = DateTime.MinValue;
        public static volatile string Adapter = "";

        public class Mark { public string Id; public long In, Out, At; }

        static void Pick()
        {
            nic = null; Adapter = "";
            uint index;
            var all = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
            if (GetBestInterface(BitConverter.ToUInt32(new byte[] { 8, 8, 8, 8 }, 0), out index) == 0)
                foreach (var n in all)
                    try { var p4 = n.GetIPProperties().GetIPv4Properties(); if (p4 != null && p4.Index == index) nic = n; } catch { }
            // No route (offline): the busiest adapter that is up and is neither loopback nor a tunnel, so it still shows 0.
            if (nic == null)
                nic = all.Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                        && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                        && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)
                    .OrderByDescending(n => { try { return n.GetIPStatistics().BytesReceived; } catch { return 0; } }).FirstOrDefault();
            if (nic != null) Adapter = nic.Name;
            pickedAt = DateTime.Now;
        }

        // The counters now; null when no adapter can be read. Called from pool threads (the device round and the flyout).
        public static Mark Read()
        {
            lock (gate)
                for (int i = 0; i < 2; i++)
                    try
                    {
                        if (nic == null || DateTime.Now - pickedAt > TimeSpan.FromMinutes(1)) Pick();
                        if (nic == null) return null;
                        var st = nic.GetIPStatistics();
                        return new Mark { Id = nic.Id, In = st.BytesReceived, Out = st.BytesSent, At = Stopwatch.GetTimestamp() };
                    }
                    catch { nic = null; }
            return null;
        }

        // Download and upload in Mbps between two marks of the same adapter; false when they cannot be compared.
        public static bool Rates(Mark a, Mark b, out double down, out double up)
        {
            down = up = 0;
            if (a == null || b == null || a.Id != b.Id) return false;
            double sec = (b.At - a.At) / (double)Stopwatch.Frequency;
            if (sec < 0.2 || b.In < a.In || b.Out < a.Out) return false;
            down = (b.In - a.In) * 8 / 1e6 / sec;
            up = (b.Out - a.Out) * 8 / 1e6 / sec;
            return true;
        }

        public static string Format(double mbps) { return mbps < 0 ? "-" : mbps < 10 ? mbps.ToString("0.0") : mbps.ToString("0"); }

        // Widgal shows the most the line reached, not what the last 5 seconds happened to use: the
        // taskbar shows today's highest download (each round's reading and each Test result), back to 0 after midnight,
        // kept in %APPDATA%\IbnKabed\Widgal\net-peak.json across restarts and written only when it rises; the flyout shows the
        // highest download and upload of the last 10 minutes, from the same 5-second rounds, kept in memory only.
        public class Day { public string date = ""; public double down; public string at = ""; }
        public static readonly string PeakFile = Path.Combine(Store.Dir, "net-peak.json");
        static readonly object peakGate = new object();
        static Day day;
        static readonly Queue<double[]> recent = new Queue<double[]>();   // {ticks, down, up}
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

        // Pure, for --test-net: a new day starts at 0; a higher reading raises it. True when it changed.
        public static bool Raise(Day d, DateTime now, double down)
        {
            bool changed = false;
            string today = now.ToString("yyyy-MM-dd");
            if (d.date != today) { d.date = today; d.down = 0; d.at = ""; changed = true; }
            if (down > d.down) { d.down = down; d.at = now.ToString("HH:mm"); changed = true; }
            return changed;
        }

        static void Load()
        {
            if (day != null) return;
            try { day = File.Exists(PeakFile) ? new JavaScriptSerializer().Deserialize<Day>(File.ReadAllText(PeakFile)) : null; } catch (Exception e) { Store.Log("net peak: " + e.Message); }
            if (day == null) day = new Day();
        }

        static void SavePeak()
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                string tmp = PeakFile + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(day));
                if (File.Exists(PeakFile)) File.Replace(tmp, PeakFile, null); else File.Move(tmp, PeakFile);
            }
            catch (Exception e) { Store.Log("net peak: " + e.Message); }
        }

        // Today's highest download (a copy). down: a reading or a Test result to count, or 0.
        public static Day Today(double down = 0)
        {
            lock (peakGate)
            {
                Load();
                if (Raise(day, DateTime.Now, down)) SavePeak();
                return new Day { date = day.date, down = day.down, at = day.at };
            }
        }

        // One round's reading: into the last 10 minutes, and into today's highest.
        public static Day Note(double down, double up)
        {
            lock (peakGate)
            {
                long now = DateTime.Now.Ticks;
                recent.Enqueue(new[] { now, down, up });
                while (recent.Count > 0 && now - (long)recent.Peek()[0] > Window.Ticks) recent.Dequeue();
            }
            return Today(down);
        }

        // The highest download and upload of the last 10 minutes; false with none.
        public static bool Recent(out double down, out double up)
        {
            down = up = -1;
            lock (peakGate)
            {
                long now = DateTime.Now.Ticks;
                foreach (var r in recent)
                    if (now - (long)r[0] <= Window.Ticks) { down = Math.Max(down, r[1]); up = Math.Max(up, r[2]); }
            }
            return down >= 0;
        }

        // «Widgal.exe --test-net <file>»: the rule, the counters, and reading a Speedtest result.
        public static string Test(string file)
        {
            var sb = new StringBuilder();
            int fails = 0;
            Action<string, bool> check = (what, ok) => { sb.AppendLine((ok ? "ok   " : "FAIL ") + what); if (!ok) fails++; };
            double d, u;
            long f = Stopwatch.Frequency;
            check("rates: 1.25 MB in 1 s is 10 Mbps", Rates(new Mark { Id = "a", In = 0, Out = 0, At = 0 }, new Mark { Id = "a", In = 1250000, Out = 125000, At = f }, out d, out u) && Math.Abs(d - 10) < 1e-9 && Math.Abs(u - 1) < 1e-9);
            check("rates: another adapter is not compared", !Rates(new Mark { Id = "a", At = 0 }, new Mark { Id = "b", At = f }, out d, out u));
            check("rates: a counter that went back is not compared", !Rates(new Mark { Id = "a", In = 5, At = 0 }, new Mark { Id = "a", In = 1, At = f }, out d, out u));
            check("format: 3.46 shows 3.5, 46.6 shows 47", Format(3.46) == "3.5" && Format(46.6) == "47");
            var dd = new Day();
            var t0 = new DateTime(2026, 12, 4, 9, 0, 0);
            check("day peak: the first reading of a day sets it", Raise(dd, t0, 37) && dd.down == 37 && dd.at == "09:00");
            check("day peak: a higher reading raises it", Raise(dd, t0.AddHours(1), 127) && dd.down == 127 && dd.at == "10:00");
            check("day peak: a lower reading leaves it", !Raise(dd, t0.AddHours(2), 26) && dd.down == 127 && dd.at == "10:00");
            check("day peak: a new day starts again", Raise(dd, t0.AddDays(1), 5) && dd.down == 5 && dd.date == "2026-12-05");
            var m1 = Read(); Thread.Sleep(1000); var m2 = Read();
            check("counters: the adapter «" + Adapter + "» reads", m1 != null && m2 != null && m2.In >= m1.In);
            if (Rates(m1, m2, out d, out u)) sb.AppendLine("     now: down " + Format(d) + " Mbps, up " + Format(u) + " Mbps");
            var r = Speedtest.Parse("{\"type\":\"result\",\"timestamp\":\"2026-12-04T10:00:00Z\",\"ping\":{\"jitter\":1.5,\"latency\":12.25},\"download\":{\"bandwidth\":12500000},\"upload\":{\"bandwidth\":2500000},\"packetLoss\":0,\"isp\":\"Mobily\",\"server\":{\"id\":1234,\"name\":\"Mobily\",\"location\":\"Riyadh\"},\"result\":{\"url\":\"https://www.speedtest.net/result/c/x\"}}");
            check("speedtest: a result line reads as 100 / 20 Mbps, 12.25 ms", r != null && r.Down == 100 && r.Up == 20 && r.Ping == 12.25 && r.ServerId == 1234 && r.Server == "Mobily · Riyadh" && r.Loss == 0);
            var d0 = new DateTime(2026, 12, 7); var s0 = d0.AddDays(-2); var M = DateTime.MinValue;
            check("daily: 2 quiet minutes after midnight starts it", Speedtest.ShouldAuto(d0.AddMinutes(2), s0, d0, false, 0, M, false));
            check("daily: quiet since before midnight starts it at 00:00", Speedtest.ShouldAuto(d0.AddSeconds(5), s0, d0.AddMinutes(-20), false, 0, M, false));
            check("daily: 1 quiet minute waits", !Speedtest.ShouldAuto(d0.AddMinutes(1), s0, d0, false, 0, M, false));
            check("daily: a busy line runs anyway after 30 minutes", !Speedtest.ShouldAuto(d0.AddMinutes(29), s0, M, false, 0, M, false) && Speedtest.ShouldAuto(d0.AddMinutes(30), s0, M, false, 0, M, false));
            var g = d0.AddHours(9);
            check("sign-in: waits 3 minutes after Widgal starts", !Speedtest.ShouldAuto(g.AddMinutes(2), g, g, false, 0, M, false) && Speedtest.ShouldAuto(g.AddMinutes(3), g, g, false, 0, M, false));
            check("sign-in: a busy line runs 33 minutes after start", !Speedtest.ShouldAuto(g.AddMinutes(32), g, M, false, 0, M, false) && Speedtest.ShouldAuto(g.AddMinutes(33), g, M, false, 0, M, false));
            check("daily: a day with a result needs none", !Speedtest.ShouldAuto(d0.AddHours(1), s0, d0, true, 0, M, false));
            check("daily: a failure waits 30 minutes", !Speedtest.ShouldAuto(d0.AddHours(1), s0, d0, false, 1, d0.AddMinutes(40), false) && Speedtest.ShouldAuto(d0.AddHours(1), s0, d0, false, 1, d0.AddMinutes(30), false));
            check("daily: at most 3 tries", !Speedtest.ShouldAuto(d0.AddHours(1), s0, d0, false, 3, M, false));
            check("daily: never while a test runs", !Speedtest.ShouldAuto(d0.AddHours(1), s0, d0, false, 0, M, true));
            check("speedtest: a progress line is not a result", Speedtest.Parse("{\"type\":\"download\",\"download\":{\"bandwidth\":1000,\"progress\":0.5}}") == null);
            try { NetFlyout.Snapshot(Path.ChangeExtension(file, ".png")); check("flyout: drawn to " + Path.ChangeExtension(file, ".png"), true); } catch (Exception e) { check("flyout: " + e.Message, false); }
            check("speedtest: the CLI is at " + Speedtest.Exe + (Speedtest.Ready ? "" : " (missing until the user accepts the download)"), true);
            sb.AppendLine(fails == 0 ? "all passed" : fails + " FAILED");
            return sb.ToString();
        }
    }

    // A Speedtest by Ookla test: when the user presses «Test» in the «Net» flyout, and once a day by itself. Ookla's official
    // CLI runs hidden, one at a time, on a thread of its own; its progress lines feed the flyout, and each result is
    // appended as one JSON line to speedtest.jsonl (a record to show the internet provider). Widgal never ships the CLI:
    // it downloads it from Ookla only after the user reads and accepts Ookla's licence and privacy policy (GetCli).
    static class Speedtest
    {
        public static string Exe { get { return Path.Combine(Store.Local, @"speedtest\speedtest.exe"); } }
        public const string CliZip = "https://install.speedtest.net/app/cli/ookla-speedtest-1.2.0-win64.zip";
        public const string Eula = "https://www.speedtest.net/about/eula", Privacy = "https://www.speedtest.net/about/privacy";
        public static bool Ready { get { return File.Exists(Exe); } }
        public static string OoklaDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ookla", "Speedtest CLI"); } }
        public static bool OoklaMade { get { return File.Exists(Path.Combine(Path.GetDirectoryName(Exe), "ookla-made-by-widgal")); } }
        public static readonly string LogFile = Path.Combine(Store.Dir, "speedtest.jsonl");

        public class Result { public string Time = "", Server = "", Isp = "", Url = ""; public long ServerId; public double Down, Up, Ping, Jitter, Loss = -1; }
        public class Live { public string Phase = ""; public double Down = -1, Up = -1, Ping = -1, Progress; }

        public static volatile Live Now = new Live();
        public static volatile Result Last;
        public static volatile string Error;
        static int running;
        static volatile Process proc;
        static bool loaded;
        public static bool Running { get { return running == 1; } }

        static volatile string trigger = "button";

        public static void Start(string by = "button")
        {
            if (Interlocked.CompareExchange(ref running, 1, 0) != 0) return;
            trigger = by;
            Error = null; Now = new Live { Phase = "starting" };
            new Thread(Run) { IsBackground = true, Name = "Widgal speedtest" }.Start();
        }

        // The daily test: one Speedtest a day, so the
        // taskbar's «today's highest» starts from the line's real top speed. Quiet means under 1 Mbps down and up on
        // every 5-second round; the start and the waits are below. A day that already has a result (a Test, or an earlier one)
        // needs none. A failure tries again after 30 minutes, at most 3 tries a day. It runs only while the Net
        // template is in use, from the device round's own reading: nothing else is asked.
        // At the start of each day: from midnight, or, when the machine was off or
        // Widgal closed then, a few minutes after Widgal starts at sign-in (AfterStart). It waits for 2 quiet minutes so a
        // download does not lower the result, but never more than WaitAtMost: then it runs anyway.
        public const double QuietMbps = 1;
        public static readonly TimeSpan QuietFor = TimeSpan.FromMinutes(2), RetryAfter = TimeSpan.FromMinutes(30),
            AfterStart = TimeSpan.FromMinutes(3), WaitAtMost = TimeSpan.FromMinutes(30);
        public const int MaxTries = 3;
        static DateTime quietSince = DateTime.MinValue, lastTry = DateTime.MinValue;
        static readonly DateTime started = Process.GetCurrentProcess().StartTime;
        static string triesDay = "";
        static int tries;

        // Pure, for --test-net. started: when Widgal started.
        public static bool ShouldAuto(DateTime now, DateTime started, DateTime quiet, bool doneToday, int triesToday, DateTime lastTried, bool busy)
        {
            if (busy || doneToday || triesToday >= MaxTries || now - lastTried < RetryAfter) return false;
            var from = started + AfterStart > now.Date ? started + AfterStart : now.Date;
            if (now < from) return false;
            return now - from >= WaitAtMost || (quiet != DateTime.MinValue && now - quiet >= QuietFor);
        }

        // Each device round with a reading (a pool thread).
        public static void Auto(double down, double up)
        {
            var now = DateTime.Now;
            if (down < QuietMbps && up < QuietMbps) { if (quietSince == DateTime.MinValue) quietSince = now; }
            else quietSince = DateTime.MinValue;
            string today = now.ToString("yyyy-MM-dd");
            if (triesDay != today) { triesDay = today; tries = 0; }
            LoadLast();
            var last = Last;
            DateTime t;
            bool done = last != null && DateTime.TryParse(last.Time, out t) && t.Date == now.Date;
            if (!Ready || !Store.Layout.dailySpeedtest || !ShouldAuto(now, started, quietSince, done, tries, lastTry, Running)) return;
            tries++; lastTry = now;
            Store.Log("speedtest: daily test, " + (quietSince != DateTime.MinValue ? "the line quiet since " + quietSince.ToString("HH:mm") : "the line busy, waited long enough"));
            Start("auto");
        }

        // Asks the user to accept Ookla's licence, then downloads the official CLI from Ookla and records the acceptance
        // with the CLI itself (--accept-license --accept-gdpr), all on a pool thread. Nothing is downloaded without the yes.
        public static void GetCli(IWin32Window owner)
        {
            var ask = "Speedtest uses Ookla's official Speedtest CLI, a free tool by Ookla (about 1 MB).\n\n"
                + "Widgal will download it from install.speedtest.net. By pressing Yes you accept Ookla's licence and privacy policy:\n"
                + Eula + "\n" + Privacy + "\n\nEach test sends a little data to a Speedtest server near you, like the Speedtest website.";
            if (MessageBox.Show(owner, ask, "Widgal: get Speedtest", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Error = null; Now = new Live { Phase = "downloading" };
                    string dir = Path.GetDirectoryName(Exe), zip = Path.Combine(Store.Local, "speedtest.zip");
                    Directory.CreateDirectory(dir);
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    using (var w = new System.Net.WebClient()) w.DownloadFile(CliZip, zip);
                    using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
                        foreach (var e in z.Entries)
                            if (e.Name.Length > 0 && !e.FullName.Contains("..")) System.IO.Compression.ZipFileExtensions.ExtractToFile(e, Path.Combine(dir, e.Name), true);
                    File.Delete(zip);
                    // Ookla's CLI keeps its accepted license in %APPDATA%\Ookla: noted when Widgal is the one making it, so
                    // «--uninstall» takes that folder away only then, never another program's.
                    if (!Directory.Exists(OoklaDir)) File.WriteAllText(Path.Combine(dir, "ookla-made-by-widgal"), "");
                    var psi = new ProcessStartInfo(Exe, "--accept-license --accept-gdpr --version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(20000); }
                    Store.Log("speedtest: the CLI was downloaded and Ookla's licence accepted by the user");
                    Now = new Live();
                    Start();
                }
                catch (Exception e) { Now = new Live(); Error = "Download failed"; Store.Log("speedtest download: " + e.Message); }
            });
        }

        // Widgal quitting ends a test that runs.
        public static void Stop() { try { var p = proc; if (p != null && !p.HasExited) p.Kill(); } catch { } }

        // The last result, from the log, once. Pool threads only.
        public static void LoadLast()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (!File.Exists(LogFile)) return;
                var line = File.ReadAllLines(LogFile, Encoding.UTF8).LastOrDefault(l => l.Trim().StartsWith("{"));
                if (line == null) return;
                var o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(line);
                Func<string, double> num = k => { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToDouble(v) : -1; };
                Func<string, string> str = k => { object v; return o.TryGetValue(k, out v) && v != null ? v.ToString() : ""; };
                if (Last == null)
                    Last = new Result { Time = str("time"), Server = str("server"), Isp = str("isp"), Url = str("url"), ServerId = (long)num("server_id"),
                        Down = num("download_mbps"), Up = num("upload_mbps"), Ping = num("ping_ms"), Jitter = num("jitter_ms"), Loss = num("packet_loss") };
            }
            catch (Exception e) { Store.Log("speedtest log: " + e.Message); }
        }

        static double Mbps(object section)
        {
            var d = section as Dictionary<string, object>;
            object b;
            return d != null && d.TryGetValue("bandwidth", out b) && b != null ? Convert.ToDouble(b) * 8 / 1e6 : -1;
        }

        static double Num(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToDouble(v) : -1;
        }

        // One line of the CLI's jsonl: a result, or null (progress lines feed Now).
        public static Result Parse(string line)
        {
            Dictionary<string, object> o;
            try { o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(line); } catch { return null; }
            if (o == null) return null;
            object type; o.TryGetValue("type", out type);
            object x;
            string t = type as string ?? "";
            if (t == "ping" || t == "download" || t == "upload")
            {
                var n = new Live { Phase = t, Down = Now.Down, Up = Now.Up, Ping = Now.Ping };
                o.TryGetValue(t, out x);
                var d = x as Dictionary<string, object>;
                if (t == "ping") n.Ping = Num(d, "latency");
                else if (t == "download") n.Down = Mbps(d);
                else n.Up = Mbps(d);
                n.Progress = Math.Max(0, Num(d, "progress"));
                Now = n;
                return null;
            }
            if (t == "log" || t == "error")
            {
                object msg; if (o.TryGetValue("message", out msg) || o.TryGetValue("error", out msg)) Error = Convert.ToString(msg);
                return null;
            }
            if (t != "result") return null;
            var r = new Result { Time = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz") };
            o.TryGetValue("download", out x); r.Down = Mbps(x);
            o.TryGetValue("upload", out x); r.Up = Mbps(x);
            o.TryGetValue("ping", out x); var ping = x as Dictionary<string, object>;
            r.Ping = Num(ping, "latency"); r.Jitter = Num(ping, "jitter");
            r.Loss = Num(o, "packetLoss");
            if (o.TryGetValue("isp", out x)) r.Isp = Convert.ToString(x);
            o.TryGetValue("server", out x); var sv = x as Dictionary<string, object>;
            if (sv != null)
            {
                r.ServerId = (long)Num(sv, "id");
                object a, b; sv.TryGetValue("name", out a); sv.TryGetValue("location", out b);
                r.Server = string.Join(" · ", new[] { Convert.ToString(a), Convert.ToString(b) }.Where(s => !string.IsNullOrEmpty(s)));
            }
            o.TryGetValue("result", out x); var res = x as Dictionary<string, object>;
            object url; if (res != null && res.TryGetValue("url", out url)) r.Url = Convert.ToString(url);
            return r;
        }

        static void Run()
        {
            var err = new StringBuilder();
            Result got = null;
            try
            {
                if (!File.Exists(Exe)) { Error = "Speedtest CLI missing"; return; }
                var psi = new ProcessStartInfo(Exe, "--format=jsonl --progress=yes")
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                    WorkingDirectory = Path.GetDirectoryName(Exe),
                };
                using (var p = Process.Start(psi))
                {
                    proc = p;
                    p.StandardInput.Close();   // never waits on a prompt: the licence was accepted in GetCli
                    p.ErrorDataReceived += (a, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                    p.BeginErrorReadLine();
                    using (new System.Threading.Timer(_ => { try { if (!p.HasExited) { Error = "timed out"; p.Kill(); } } catch { } }, null, 180000, Timeout.Infinite))
                    {
                        string line;
                        while ((line = p.StandardOutput.ReadLine()) != null)
                        {
                            var r = Parse(line);
                            if (r != null) got = r;
                        }
                        p.WaitForExit();
                    }
                }
                if (got == null)
                {
                    string e;
                    lock (err) e = err.ToString();
                    if (e.IndexOf("license", StringComparison.OrdinalIgnoreCase) >= 0 || e.IndexOf("gdpr", StringComparison.OrdinalIgnoreCase) >= 0) Error = "License not accepted";
                    else if (Error == null) Error = e.Trim().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l != "") ?? "no result";
                    Store.Log("speedtest: " + Error + (e.Trim() != "" ? " | " + e.Trim().Replace("\r\n", " / ") : ""));
                    return;
                }
                Error = null;
                Last = got;
                Net.Today(got.Down);   // a Test counts toward today's highest
                if (Program.Host != null) Program.Host.RedrawTaskbar();
                var row = new Dictionary<string, object> {
                    { "time", got.Time }, { "server_id", got.ServerId }, { "server", got.Server }, { "isp", got.Isp },
                    { "download_mbps", Math.Round(got.Down, 2) }, { "upload_mbps", Math.Round(got.Up, 2) },
                    { "ping_ms", Math.Round(got.Ping, 2) }, { "jitter_ms", Math.Round(got.Jitter, 2) }, { "packet_loss", got.Loss < 0 ? null : (object)Math.Round(got.Loss, 2) },
                    { "adapter", Net.Adapter }, { "trigger", trigger }, { "url", got.Url },
                };
                Directory.CreateDirectory(Store.Dir);
                File.AppendAllText(LogFile, new JavaScriptSerializer().Serialize(row) + "\n", new UTF8Encoding(false));
            }
            catch (Exception e) { Error = e.Message; Store.Log("speedtest: " + e.Message); }
            finally { proc = null; Now = new Live(); Interlocked.Exchange(ref running, 0); }
        }
    }

    // The «Net» flyout, on a right click of a taskbar template whose first field is Net (dark like Windows 11's flyouts,
    // numbers drawn like the templates): Download and Upload, the highest of the last 10 minutes of the adapter's counters,
    // «Test» between them, and under them the last Speedtest by Ookla result (or the one running). The counters and files are read on pool threads; closing it never stops a test.
    class NetFlyout : Form
    {
        static NetFlyout open;
        static DateTime closedAt = DateTime.MinValue;
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);

        readonly float s;
        readonly System.Windows.Forms.Timer tick, paint;
        readonly System.Threading.Timer reader;
        volatile string down = "…", up = "…";
        bool hot;
        static readonly Color Back = Color.FromArgb(44, 44, 44), Edge = Color.FromArgb(61, 61, 61), Accent = Color.FromArgb(76, 194, 255),
            Dim = Color.FromArgb(189, 189, 189), Btn = Color.FromArgb(56, 56, 56), BtnEdge = Color.FromArgb(74, 74, 74), Bad = Color.FromArgb(255, 153, 164);

        public static void Toggle(Rectangle at)
        {
            if (open != null && !open.IsDisposed) { open.Close(); return; }
            if (DateTime.Now - closedAt < TimeSpan.FromMilliseconds(400)) return;   // the click that closed it by leaving
            open = new NetFlyout(at);
            open.Show();
            open.Activate();
        }

        NetFlyout(Rectangle at)
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            BackColor = Back; DoubleBuffered = true; KeyPreview = true; Text = "Net";
            Size = new Size(P(300), P(196));
            var wa = Screen.FromRectangle(at).WorkingArea;
            int x = Math.Max(wa.Left + P(8), Math.Min(wa.Right - Width - P(8), at.Left + at.Width / 2 - Width / 2));
            int y = Math.Max(wa.Top, (at.Top < wa.Bottom ? at.Top : wa.Bottom) - Height - P(10));
            Location = new Point(x, y);
            HandleCreated += (a, b) => { int round = 2, dark = 1; try { DwmSetWindowAttribute(Handle, 33, ref round, 4); DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { } };
            Deactivate += (a, b) => Close();
            FormClosed += (a, b) => { closedAt = DateTime.Now; tick.Stop(); paint.Stop(); reader.Dispose(); if (open == this) open = null; };
            KeyDown += (a, e) => { if (e.KeyCode == Keys.Escape) Close(); else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Press(); };
            MouseMove += (a, e) => { bool h = Button.Contains(e.Location); if (h != hot) { hot = h; Invalidate(); } };
            MouseLeave += (a, e) => { if (hot) { hot = false; Invalidate(); } };
            MouseUp += (a, e) => { if (e.Button == MouseButtons.Left && Button.Contains(e.Location)) Press(); };
            reader = new System.Threading.Timer(Read, null, 0, 1000);
            tick = new System.Windows.Forms.Timer { Interval = 100 };
            // If Windows kept it from the foreground, Deactivate never comes: a click anywhere else closes it too.
            tick.Tick += (a, b) => { if (ActiveForm != this && MouseButtons != MouseButtons.None && !Bounds.Contains(Cursor.Position)) Close(); };
            tick.Start();
            paint = new System.Windows.Forms.Timer { Interval = 250 };
            paint.Tick += (a, b) => Invalidate();
            paint.Start();
        }

        // For --test-net: the flyout drawn to a picture, with a sample result, never shown.
        public static void Snapshot(string png)
        {
            var keep = Speedtest.Last;
            if (keep == null) Speedtest.Last = new Speedtest.Result { Time = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"), Server = "Sample · Riyadh", ServerId = 1234, Down = 187.4, Up = 23.6, Ping = 14 };
            using (var f = new NetFlyout(new Rectangle(800, 1000, 60, 40)))
            {
                Thread.Sleep(1300); f.Read(null);
                using (var bmp = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height)); bmp.Save(png); }
            }
            Speedtest.Last = keep;
        }

        int P(float v) { return (int)Math.Round(v * s); }

        // On a pool thread, each second: the highest of the last 10 minutes, and the last result once.
        void Read(object _)
        {
            Speedtest.LoadLast();
            double d, u;
            if (Net.Recent(out d, out u)) { down = Net.Format(d); up = Net.Format(u); }
            else down = up = "-";
        }

        Rectangle Button { get { return new Rectangle(Width / 2 - P(34), P(42), P(68), P(28)); } }

        void Press()
        {
            if (Speedtest.Running) return;
            if (!Speedtest.Ready) { Close(); Speedtest.GetCli(null); return; }
            Speedtest.Start();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool busy = Speedtest.Running;
            var live = Speedtest.Now; var res = Speedtest.Last; string bad = Speedtest.Error;
            using (var edge = new Pen(Edge)) g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
            using (var fHead = new Font("Segoe UI Semibold", 10f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fBig = new Font("Segoe UI Semibold", 16.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fMid = new Font("Segoe UI Semibold", 13f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fLab = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (var fBtn = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point))
            {
                Action<string, Font, int, int, Color, bool> text = (t, f, x, y, c, right) =>
                {
                    if (right) x -= TextRenderer.MeasureText(t, f, Size.Empty, TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(g, t, f, new Point(x, y), c, TextFormatFlags.NoPadding);
                };
                int L = P(14), R = Width - P(14);
                text("Net", fHead, L, P(12), Color.White, false);
                text("Last 10 min", fLab, R, P(15), Dim, true);
                // The highest of the last 10 minutes, from the counters: Download left, Upload right, Test between them.
                text(down, fBig, L, P(38), Color.White, false);
                text("Download peak", fLab, L, P(66), Dim, false);
                text(up, fBig, R, P(38), Color.White, true);
                text("Upload peak", fLab, R, P(66), Dim, true);
                var r = Button;
                using (var path = Rounded(r, P(4)))
                {
                    Color fill = busy ? Btn : hot ? Color.FromArgb(96, 204, 255) : Accent;
                    using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                    using (var p = new Pen(busy ? BtnEdge : Accent)) g.DrawPath(p, path);
                }
                TextRenderer.DrawText(g, busy ? "…" : "Test", fBtn, r, busy ? Dim : Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                using (var line = new Pen(Edge)) g.DrawLine(line, L, P(92), R, P(92));
                // Speedtest by Ookla: the test running, or the last one.
                text("Speedtest", fLab, L, P(102), Dim, false);
                string state;
                Color sc = Dim;
                double dd = -1, uu = -1, pp = -1;
                if (busy)
                {
                    state = live.Phase == "starting" || live.Phase == "" ? "Starting…" : "Testing " + live.Phase + "  " + (live.Progress * 100).ToString("0") + "%";
                    sc = Accent; dd = live.Down; uu = live.Up; pp = live.Ping;
                }
                else
                {
                    if (bad != null) { state = bad.Length > 34 ? bad.Substring(0, 34) + "…" : bad; sc = Bad; }
                    else if (res != null) state = When(res.Time);
                    else state = "Not run yet";
                    if (res != null) { dd = res.Down; uu = res.Up; pp = res.Ping; }
                }
                text(state, fLab, R, P(102), sc, true);
                int c1 = L, c2 = Width / 2 - P(34), c3 = Width / 2 + P(52);
                text(Net.Format(dd), fMid, c1, P(122), Color.White, false); text("Down Mbps", fLab, c1, P(146), Dim, false);
                text(Net.Format(uu), fMid, c2, P(122), Color.White, false); text("Up Mbps", fLab, c2, P(146), Dim, false);
                text(pp < 0 ? "-" : pp.ToString("0"), fMid, c3, P(122), Color.White, false); text("Ping ms", fLab, c3, P(146), Dim, false);
                if (!busy && res != null && res.Server != "") text(res.Server + (res.ServerId > 0 ? "  #" + res.ServerId : ""), fLab, L, P(170), Dim, false);
            }
        }

        static string When(string iso)
        {
            DateTime t;
            if (!DateTime.TryParse(iso, out t)) return iso;
            return t.Date == DateTime.Today ? "Today " + t.ToString("HH:mm") : t.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }

        static GraphicsPath Rounded(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
