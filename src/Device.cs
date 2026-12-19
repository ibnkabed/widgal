using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace Widgal
{
    // The PC's own state, read the way Task Manager reads it. Sampled every 5 seconds only while a template in use shows it
    // or the window is open, and then only the fields shown.
    static class Device
    {
        public const string App = "device", Name = "Device";
        public static List<Field> Now = new List<Field>();
        static PerformanceCounter cpu;
        static int tick;
        static string gpuName = "", topName = "";
        static float temp;
        static GpuMem gpu;

        [StructLayout(LayoutKind.Sequential)]
        class MEMORYSTATUSEX { public uint dwLength = 64, dwMemoryLoad; public ulong total, avail, tp, ap, tv, av, ev; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX m);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus p);
        [StructLayout(LayoutKind.Sequential)] struct PowerStatus { public byte ACLine, Flag, Percent, Saver; public int Life, Full; }

        static Field F(string id, string label, string value, string detail, string level)
        {
            return new Field { App = App, AppName = Name, Id = id, Label = label, Value = value, Detail = detail, Level = level };
        }

        // The fields Device offers, in the window's order, with their labels; a field not read yet shows «…».
        public static readonly string[][] Known = {
            new[] { "cpu", "CPU" }, new[] { "ram", "RAM" }, new[] { "gpu", "GPU" }, new[] { "temp", "Heat" }, new[] { "disk", "Disk C" },
            new[] { "battery", "Battery" }, new[] { "top", "Top RAM" }, new[] { "uptime", "Uptime" }, new[] { "net", "Mbps" }, new[] { "bt", "BT" } };

        // The processor's heat from the ACPI thermal zones Windows exposes; the hottest zone counts (a zone stuck at one
        // value never wins). Many PCs expose none: then Heat says N/A. The counters are made once.
        static List<PerformanceCounter> zones;
        static float Temperature()
        {
            float hot = 0;
            try
            {
                if (zones == null)
                    zones = new PerformanceCounterCategory("Thermal Zone Information").GetInstanceNames()
                        .Select(n => new PerformanceCounter("Thermal Zone Information", "High Precision Temperature", n, true)).ToList();
                foreach (var c in zones) hot = Math.Max(hot, c.NextValue() / 10f - 273.15f); // tenths of a kelvin
            }
            catch { zones = null; }
            return hot > 5 && hot < 130 ? hot : 0;
        }

        // want: the device fields a template in use shows, or null for all (the window is open). A field not shown
        // keeps its last value: the graphics card's read alone costs more than the rest.
        public static void Sample(HashSet<string> want = null)
        {
            Func<string, bool> need = id => want == null || want.Contains(id) || (id == "bt" && want.Any(w => w.StartsWith("bt")));
            try
            {
                if (cpu == null)
                {
                    // The measure Task Manager shows: «% Processor Utility» counts speed above the base clock and reads higher.
                    cpu = new PerformanceCounter("Processor Information", "% Processor Time", "_Total", true);
                    cpu.NextValue();
                    Thread.Sleep(500);
                    using (var q = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                        foreach (ManagementObject o in q.Get()) { gpuName = (string)o["Name"]; break; }
                }
                float load = Math.Min(100, cpu.NextValue());
                var m = new MEMORYSTATUSEX();
                GlobalMemoryStatusEx(m);
                double total = m.total / 1073741824.0, free = m.avail / 1073741824.0, used = total - free;
                if (need("temp")) temp = Temperature();
                tick++;
                if (need("gpu")) gpu = GpuMemory(free);
                if (tick % 6 == 1 && need("top"))
                {
                    var top = Process.GetProcesses().OrderByDescending(p => { try { return p.WorkingSet64; } catch { return 0; } }).FirstOrDefault();
                    if (top != null) topName = top.ProcessName + "  " + (top.WorkingSet64 / 1048576) + " MB";
                }
                var disk = new DriveInfo("C");
                double dfree = disk.AvailableFreeSpace / 1073741824.0, dsize = disk.TotalSize / 1073741824.0;
                var up = TimeSpan.FromMilliseconds(GetTickCount64());
                var now = new List<Field> {
                    F("cpu", "CPU", load.ToString("0") + "%", null, Watch.CpuLevelOf(load)),
                    F("ram", "RAM", m.dwMemoryLoad + "%", used.ToString("0.0") + " of " + total.ToString("0") + " GB used\n" + free.ToString("0.0") + " GB free", Watch.RamLevelOf(free)),
                    F("gpu", "GPU", gpu.Ceiling > 0 ? gpu.Percent.ToString("0") + "%" : "N/A", gpu.Detail, gpu.Level),
                    F("temp", "Heat", temp > 0 ? temp.ToString("0") + "°" : "N/A", temp > 0 ? "Processor " + temp.ToString("0.0") + " °C" : "This PC reports no thermal zone", temp >= Watch.HeatBad ? "bad" : temp >= Watch.HeatWarn ? "warn" : null),
                    F("disk", "Disk C", dfree.ToString("0") + " GB", "free of " + dsize.ToString("0") + " GB", dfree / dsize < .1 ? "warn" : "ok"),
                    Battery(),
                    F("top", "Top RAM", topName, null, null),
                    F("uptime", "Uptime", (int)up.TotalDays + "d " + up.Hours + "h", null, null),
                };
                // Net: the download speed from the adapter's own counters; the value is today's highest download.
                if (need("net"))
                {
                    var mark = Net.Read();
                    double down, sent;
                    bool read = Net.Rates(netLast, mark, out down, out sent);
                    var best = read ? Net.Note(down, sent) : Net.Today();
                    if (read) Speedtest.Auto(down, sent);
                    string at = best.at != "" ? " at " + best.at : "";
                    netField = F("net", "Mbps", Net.Format(best.down), "Today's top download " + Net.Format(best.down) + " Mbps" + at
                        + (read ? " · now ↓ " + Net.Format(down) + " ↑ " + Net.Format(sent) : mark == null ? " · no network" : "") + (Net.Adapter != "" ? " · " + Net.Adapter : ""), null);
                    netLast = mark;
                }
                now.Add(netField);
                if (tick % 6 == 1 && need("bt")) bt = Bluetooth();
                now.AddRange(bt);
                // Built whole, then swapped in: the main thread reads Now while this runs on a timer thread.
                Now = now;
            }
            catch (Exception e) { Store.Log("device: " + e.Message); }
        }

        static Field Battery()
        {
            PowerStatus p;
            if (!GetSystemPowerStatus(out p) || p.Percent == 255 || (p.Flag & 128) != 0)
                return F("battery", "Battery", "N/A", "This PC has no battery", null);
            bool plugged = p.ACLine == 1;
            string left = !plugged && p.Life > 0 ? " · " + (p.Life / 3600) + "h " + (p.Life / 60 % 60) + "m left" : "";
            return F("battery", "Battery", p.Percent + "%", (plugged ? "Plugged in" : "On battery") + left, !plugged && p.Percent <= 15 ? "bad" : !plugged && p.Percent <= 30 ? "warn" : "ok");
        }

        static List<Field> bt = new List<Field>();
        static Net.Mark netLast;
        static Field netField = F("net", "Mbps", "…", null, null);
        const string BattKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", ConnKey = "{83DA6326-97A6-4088-9453-A1923F573B29} 15";

        // Paired Bluetooth devices, each with whether it is connected and the battery it reports.
        // Read every 30 seconds through WMI's GetDeviceProperties; a device that sends no battery shows «On» only.
        static List<Field> Bluetooth()
        {
            var list = new List<Field>();
            var on = new List<string>();
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT DeviceID, Name FROM Win32_PnPEntity WHERE PNPClass='Bluetooth'"))
                    foreach (ManagementObject o in q.Get())
                    {
                        var id = (string)o["DeviceID"] ?? "";
                        var m = System.Text.RegularExpressions.Regex.Match(id, @"^(?:BTHENUM|BTHLE)\\DEV_([0-9A-F]{12})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        string name = System.Text.RegularExpressions.Regex.Replace(((string)o["Name"] ?? "").Trim(), @"\s+", " ");
                        bool conn = false; int batt = -1;
                        try
                        {
                            var args = o.GetMethodParameters("GetDeviceProperties");
                            args["devicePropertyKeys"] = new[] { BattKey, ConnKey };
                            var res = o.InvokeMethod("GetDeviceProperties", args, null);
                            var props = res["deviceProperties"] as ManagementBaseObject[];
                            if (props != null)
                                foreach (var p in props)
                                {
                                    // A property the device does not report comes back with no Data at all.
                                    var key = (string)p["KeyName"]; object data = null;
                                    foreach (PropertyData d in p.Properties) if (d.Name == "Data") data = d.Value;
                                    if (data == null) continue;
                                    if (key == ConnKey) conn = Convert.ToBoolean(data);
                                    else if (key == BattKey) batt = Convert.ToInt32(data);
                                }
                        }
                        catch { }
                        if (conn) on.Add(name);
                        string value = !conn ? "Offline" : batt >= 0 ? batt + "%" : "On";
                        string detail = !conn ? null : batt >= 0 ? (batt <= 15 ? "Battery low" : "Connected") : "Sends no battery level";
                        string kind = Kind(name);
                        if (kind != name) detail = detail == null ? name : name + " · " + detail;
                        list.Add((F("bt-" + m.Groups[1].Value.ToLower(), kind, value, detail, conn && batt >= 0 ? (batt <= 15 ? "bad" : batt <= 30 ? "warn" : "ok") : null)));
                    }
            }
            catch (Exception e) { Store.Log("bluetooth: " + e.Message); }
            list = list.OrderBy(f => f.Value == "Offline").ThenBy(f => f.Label).ToList();
            list.Insert(0, F("bt", "BT", on.Count + " on", on.Count > 0 ? string.Join(", ", on) : "Nothing connected", null));
            return list;
        }

        // Short English names fit the lock screen and the taskbar : a device is named by
        // what it is, and its full name moves to the detail line.
        static string Kind(string name)
        {
            string n = name.ToLowerInvariant();
            if (n.Contains("mouse")) return "Mouse";
            if (n.Contains("keyboard")) return "Keyboard";
            if (n.Contains("headphone") || n.Contains("headset") || n.Contains("buds") || n.Contains("pods") || System.Text.RegularExpressions.Regex.IsMatch(n, @"\bq\d{2}\b")) return "Headphones";
            if (n.Contains("speaker") || n.Contains("soundbar") || System.Text.RegularExpressions.Regex.IsMatch(n, @"^x\d{1,2}$")) return "Speaker";
            return name.Length <= 10 ? name : name.Split(' ')[0];
        }

        // The colour thresholds, in one place.
        public static class Watch
        {
            // GPU memory: yellow from 78%, red from 89%.
            public const double WarnPercent = 78, BadPercent = 89;
            // RAM by its free memory, the real limit: a video needs about 0.5-1.5 GB. Yellow under 3.5 GB free, red under 2 GB.
            public const double RamWarnGB = 3.5, RamBadGB = 2;
            // CPU by the instant load: yellow from 70%, red from 90%.
            public const double CpuWarnPercent = 70, CpuBadPercent = 90;
            public const float HeatWarn = 80, HeatBad = 92;

            public static string LevelOf(double percent) { return percent >= BadPercent ? "bad" : percent >= WarnPercent ? "warn" : "ok"; }
            public static string RamLevelOf(double ramFree) { return ramFree < RamBadGB ? "bad" : ramFree < RamWarnGB ? "warn" : "ok"; }
            public static string CpuLevelOf(double load) { return load >= CpuBadPercent ? "bad" : load >= CpuWarnPercent ? "warn" : "ok"; }
        }

        public struct GpuMem { public double Used, Ceiling, Percent; public string Detail, Level; }

        static double gpuCeiling = -1;
        static PerformanceCounterCategory gpuCat;

        // «GPU» is the graphics memory in use, not the card's load: the load sits at 100% for any short burst of work and
        // says little, while the memory is the real limit. The ceiling is the card's own qwMemorySize in the display
        // class's registry key, read once. Used is «GPU Adapter Memory\Dedicated Usage» of a card with memory of its own,
        // else «Shared Usage» (a graphics chip that borrows the RAM); never the sum of «GPU Process Memory», which counts
        // memory several times.
        static GpuMem GpuMemory(double ramFree)
        {
            var r = new GpuMem();
            try
            {
                if (gpuCeiling < 0)
                {
                    gpuCeiling = 0;
                    using (var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                        if (cls != null)
                            foreach (var n in cls.GetSubKeyNames())
                            {
                                if (n.Length != 4 || !n.All(char.IsDigit)) continue;
                                using (var k = cls.OpenSubKey(n))
                                {
                                    if (k == null) continue;
                                    object size = k.GetValue("HardwareInformation.qwMemorySize"), desc = k.GetValue("DriverDesc");
                                    if (size == null) continue;
                                    double gb = (size is byte[] ? BitConverter.ToUInt64((byte[])size, 0) : Convert.ToUInt64(size)) / 1073741824.0;
                                    if ((desc as string) == gpuName) { gpuCeiling = gb; break; }
                                    gpuCeiling = Math.Max(gpuCeiling, gb);
                                }
                            }
                }
                if (gpuCat == null) gpuCat = new PerformanceCounterCategory("GPU Adapter Memory");
                var data = gpuCat.ReadCategory();
                long ded = 0, shared = 0;
                if (data.Contains("dedicated usage")) foreach (InstanceData d in data["dedicated usage"].Values) ded = Math.Max(ded, d.RawValue);
                if (data.Contains("shared usage")) foreach (InstanceData d in data["shared usage"].Values) shared = Math.Max(shared, d.RawValue);
                r.Used = (ded > 64L << 20 ? ded : shared) / 1073741824.0;
            }
            catch (Exception e) { Store.Log("gpu: " + e.Message); }
            r.Ceiling = gpuCeiling;
            r.Percent = r.Ceiling > 0 ? Math.Min(100, r.Used / r.Ceiling * 100) : 0;
            r.Level = r.Ceiling > 0 ? Watch.LevelOf(r.Percent) : null;
            r.Detail = "Graphics memory " + r.Used.ToString("0.0") + " of " + r.Ceiling.ToString("0.0") + " GB"
                + "\nFree RAM " + ramFree.ToString("0.0") + " GB";
            return r;
        }
    }
}
