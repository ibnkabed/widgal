using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Widgal
{
    // The weather where the PC is. The place is Windows' own location (Settings > Privacy > Location), or a city the user
    // types in Settings; the numbers come from Open-Meteo (free, no key, no account), asked at most every 30 minutes and
    // only while a template in use shows the weather. A right click on a weather widget asks again at once; a left click
    // opens the Windows Weather app.
    static class Weather
    {
        public const string App = "weather", Name = "Weather";
        public static readonly string[][] Known = {
            new[] { "temp", "Temp" }, new[] { "feels", "Feels like" }, new[] { "sky", "Sky" }, new[] { "range", "Today" },
            new[] { "wind", "Wind" }, new[] { "humidity", "Humidity" }, new[] { "rain", "Rain" } };
        static readonly string Cache = Path.Combine(Store.Dir, "weather.json");
        static readonly object gate = new object();
        static DateTime asked = DateTime.MinValue, failed = DateTime.MinValue;
        public static List<Field> Now = new List<Field>();
        public static string Place = "";

        static Field F(string id, string label, string value, string detail = null, string level = null)
        {
            return new Field { App = App, AppName = Name, Id = id, Label = label, Value = value, Detail = detail, Level = level };
        }

        // Every 5 seconds from the timer thread while a weather field is in use; returns true when the values changed.
        public static bool Tick(bool fresh = false)
        {
            if (!Monitor.TryEnter(gate)) return false;
            try
            {
                if (Now.Count == 0) Load();
                var now = DateTime.Now;
                if (!fresh && (now - asked < TimeSpan.FromMinutes(30) || now - failed < TimeSpan.FromMinutes(5))) return false;
                double lat, lon;
                string place;
                if (!Where(out lat, out lon, out place)) { failed = now; Show(null, "Location off: turn it on in Windows or type a city in Settings"); return true; }
                var url = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:0.###}&longitude={1:0.###}&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code,precipitation&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=1{2}",
                    lat, lon, Store.Layout.fahrenheit ? "&temperature_unit=fahrenheit" : "");
                var text = Http(url);
                Directory.CreateDirectory(Store.Dir);
                File.WriteAllText(Cache, text, new UTF8Encoding(false));
                asked = now; Place = place;
                Show(text, null);
                return true;
            }
            catch (Exception e) { failed = DateTime.Now; Store.Log("weather: " + e.Message); return false; }
            finally { Monitor.Exit(gate); }
        }

        public static string Http(string url)
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            using (var w = new System.Net.WebClient { Encoding = Encoding.UTF8 })
            {
                w.Headers["User-Agent"] = "Widgal";
                return w.DownloadString(url);
            }
        }

        static void Load()
        {
            try { if (File.Exists(Cache)) Show(File.ReadAllText(Cache, Encoding.UTF8), null); } catch { }
            if (Now.Count == 0) Show(null, "…");
        }

        // The city the user typed wins; else Windows' location, asked with a 10-second limit.
        static bool Where(out double lat, out double lon, out string place)
        {
            lat = lon = 0; place = "";
            string city = (Store.Layout.weatherCity ?? "").Trim();
            if (city != "")
            {
                var o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Http("https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&name=" + Uri.EscapeDataString(city)));
                object r;
                if (o == null || !o.TryGetValue("results", out r) || !(r is System.Collections.ArrayList) || ((System.Collections.ArrayList)r).Count == 0) return false;
                var hit = (Dictionary<string, object>)((System.Collections.ArrayList)r)[0];
                lat = Convert.ToDouble(hit["latitude"]); lon = Convert.ToDouble(hit["longitude"]);
                object country; hit.TryGetValue("country", out country);
                place = hit["name"] + (country != null ? ", " + country : "");
                return true;
            }
            try
            {
                var geo = new Windows.Devices.Geolocation.Geolocator { DesiredAccuracy = Windows.Devices.Geolocation.PositionAccuracy.Default };
                var op = geo.GetGeopositionAsync(TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(10));
                for (int i = 0; i < 240 && op.Status == Windows.Foundation.AsyncStatus.Started; i++) Thread.Sleep(50);
                if (op.Status != Windows.Foundation.AsyncStatus.Completed) { op.Cancel(); return false; }
                var p = op.GetResults().Coordinate.Point.Position;
                lat = p.Latitude; lon = p.Longitude; place = "Your location";
                return true;
            }
            catch (Exception e) { Store.Log("weather location: " + e.Message); return false; }
        }

        static void Show(string json, string error)
        {
            var list = new List<Field>();
            if (json == null)
            {
                foreach (var k in Known) list.Add(F(k[0], k[1], error == "…" ? "…" : "N/A", error == "…" ? null : error));
                Now = list;
                return;
            }
            var o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var cur = (Dictionary<string, object>)o["current"];
            var day = (Dictionary<string, object>)o["daily"];
            Func<Dictionary<string, object>, string, double> num = (d, k) => { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToDouble(v) : double.NaN; };
            Func<string, double> first = k => { object v; var a = day.TryGetValue(k, out v) ? v as System.Collections.ArrayList : null; return a != null && a.Count > 0 && a[0] != null ? Convert.ToDouble(a[0]) : double.NaN; };
            string at = cur.ContainsKey("time") ? Convert.ToString(cur["time"]).Replace("T", " ") : "";
            string where = (Place != "" ? Place + " · " : "") + "Open-Meteo " + (at.Length >= 16 ? at.Substring(11, 5) : "");
            double t = num(cur, "temperature_2m"), feels = num(cur, "apparent_temperature"), wind = num(cur, "wind_speed_10m"), hum = num(cur, "relative_humidity_2m");
            int code = (int)num(cur, "weather_code");
            double hi = first("temperature_2m_max"), lo = first("temperature_2m_min"), rain = first("precipitation_probability_max");
            Func<double, string> deg = v => double.IsNaN(v) ? "N/A" : Math.Round(v).ToString("0") + "°";
            double hot = Store.Layout.fahrenheit ? 104 : 40, cold = Store.Layout.fahrenheit ? 32 : 0;
            list.Add(F("temp", "Temp", deg(t), where, t >= hot ? "bad" : t <= cold ? "warn" : null));
            list.Add(F("feels", "Feels like", deg(feels), where));
            list.Add(F("sky", "Sky", Sky(code), where));
            list.Add(F("range", "Today", deg(hi) + " / " + deg(lo), "High / low · " + where));
            list.Add(F("wind", "Wind", double.IsNaN(wind) ? "N/A" : Math.Round(wind) + " km/h", where, wind >= 50 ? "bad" : wind >= 30 ? "warn" : null));
            list.Add(F("humidity", "Humidity", double.IsNaN(hum) ? "N/A" : Math.Round(hum) + "%", where));
            list.Add(F("rain", "Rain", double.IsNaN(rain) ? "N/A" : Math.Round(rain) + "%", "Chance of rain today · " + where, rain >= 60 ? "warn" : null));
            Now = list;
        }

        // WMO weather codes, as Open-Meteo gives them.
        public static string Sky(int c)
        {
            if (c == 0) return "Clear";
            if (c <= 2) return "Partly cloudy";
            if (c == 3) return "Cloudy";
            if (c == 45 || c == 48) return "Fog";
            if (c >= 51 && c <= 57) return "Drizzle";
            if (c >= 61 && c <= 67) return "Rain";
            if (c >= 71 && c <= 77) return "Snow";
            if (c >= 80 && c <= 82) return "Showers";
            if (c >= 85 && c <= 86) return "Snow showers";
            if (c >= 95) return "Thunderstorm";
            return "N/A";
        }

        public static void OpenApp()
        {
            try { Process.Start("msnweather://"); } catch { try { Process.Start("https://www.msn.com/weather"); } catch { } }
        }

        // A city change asks again at once.
        public static void Reset() { asked = DateTime.MinValue; failed = DateTime.MinValue; }
    }

    // The external drives plugged into the PC (USB disks and sticks), with one action: eject them all safely, the same
    // request Windows' «Safely Remove Hardware» makes. A drive with an open file refuses, and Widgal says which.
    // They are found in Windows' device tree alone (SetupAPI and cfgmgr32): no disk is asked anything, so a sleeping
    // internal disk is never woken.
    static class Drives
    {
        public const string App = "drives", Name = "Drives";
        public static List<Field> Now = new List<Field> { new Field { App = App, AppName = Name, Id = "count", Label = "USB", Value = "…" } };
        public class Disk { public string Id, Model; public uint Inst; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(ref Guid cls, string enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref DevInfo info);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref DevInfo info, int prop, out int type, byte[] buf, int size, out int need);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint inst, StringBuilder buf, int len, int flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint inst, int flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint inst, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Request_Device_EjectW(uint inst, out int veto, StringBuilder name, int len, int flags);
        [StructLayout(LayoutKind.Sequential)] struct DevInfo { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        static Guid DiskClass = new Guid("4d36e967-e325-11ce-bfc1-08002be10318");
        const int DIGCF_PRESENT = 2, SPDRP_DEVICEDESC = 0, SPDRP_FRIENDLYNAME = 12;
        const uint DN_REMOVABLE = 0x4000;

        static string IdOf(uint inst)
        {
            var b = new StringBuilder(400);
            return CM_Get_Device_IDW(inst, b, b.Capacity, 0) == 0 ? b.ToString() : "";
        }

        // The disks that hang from a USB device, as Windows' device tree shows them.
        public static List<Disk> List()
        {
            var list = new List<Disk>();
            IntPtr set = SetupDiGetClassDevsW(ref DiskClass, null, IntPtr.Zero, DIGCF_PRESENT);
            if (set == new IntPtr(-1)) return list;
            try
            {
                var info = new DevInfo { cbSize = Marshal.SizeOf(typeof(DevInfo)) };
                for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
                {
                    bool usb = false;
                    uint at = info.DevInst;
                    for (int depth = 0; depth < 8 && !usb; depth++)
                    {
                        string id = IdOf(at);
                        usb = id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) || id.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase);
                        uint up;
                        if (CM_Get_Parent(out up, at, 0) != 0) break;
                        at = up;
                    }
                    if (!usb) continue;
                    list.Add(new Disk { Id = IdOf(info.DevInst), Inst = info.DevInst, Model = Text(set, ref info, SPDRP_FRIENDLYNAME) ?? Text(set, ref info, SPDRP_DEVICEDESC) ?? "USB drive" });
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return list;
        }

        static string Text(IntPtr set, ref DevInfo info, int prop)
        {
            var buf = new byte[1024]; int type, need;
            if (!SetupDiGetDeviceRegistryPropertyW(set, ref info, prop, out type, buf, buf.Length, out need)) return null;
            var s = Encoding.Unicode.GetString(buf, 0, Math.Max(0, need - 2)).Trim('\0').Replace(" USB Device", "").Trim();
            return s == "" ? null : s;
        }

        // Every 30 seconds while in use.
        public static void Sample()
        {
            List<Disk> disks;
            try { disks = List(); } catch (Exception e) { Store.Log("drives: " + e.Message); return; }
            string detail = disks.Count == 0 ? "No external drive" : string.Join("\n", disks.Select(d => d.Model)) + "\nRight-click to eject all";
            Now = new List<Field> { new Field { App = App, AppName = Name, Id = "count", Label = "USB", Value = disks.Count.ToString(), Detail = detail } };
        }

        // Ejects every external drive; returns what could not be ejected, empty when all went. Pool threads only.
        public static string EjectAll()
        {
            var fails = new List<string>();
            var disks = List();
            if (disks.Count == 0) return "";
            foreach (var d in disks)
            {
                uint inst = d.Inst;
                // The disk itself, or the first parent Windows marks removable (the USB device holding it).
                for (int i = 0; i < 4; i++)
                {
                    uint st, pr, up;
                    if (CM_Get_DevNode_Status(out st, out pr, inst, 0) == 0 && (st & DN_REMOVABLE) != 0) break;
                    if (CM_Get_Parent(out up, inst, 0) != 0) break;
                    inst = up;
                }
                bool done = false;
                var name = new StringBuilder(260);
                int veto = 0;
                for (int tryNo = 0; tryNo < 3 && !done; tryNo++)
                {
                    name.Clear();
                    done = CM_Request_Device_EjectW(inst, out veto, name, name.Capacity, 0) == 0 && veto == 0;
                    if (!done) Thread.Sleep(500);
                }
                if (!done) fails.Add(d.Model + (veto != 0 ? ": in use" + (name.Length > 0 ? " (" + name + ")" : "") : ": refused"));
            }
            Store.Log("drives: eject all, " + disks.Count + " drive(s)" + (fails.Count > 0 ? ", not ejected: " + string.Join("; ", fails) : ", all ejected"));
            Sample();
            return string.Join("\n", fails);
        }
    }
}
