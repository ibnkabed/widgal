using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Widgal
{
    // The iPhone feed. An iPhone cannot reach this PC, so up to eight templates go as one small JSON to a tiny Worker that
    // Widgal creates in the user's own free Cloudflare account (worker\src\index.js, embedded below). The iPhone widget,
    // made by the Claude app on iPhone from the ready text «Copy text for Claude» gives, reads it with a plain GET.
    // Nothing passes through anyone else's server. The Cloudflare API token is used once, to create the Worker, and never
    // kept; the feed's own upload token is kept encrypted for this Windows user (DPAPI).
    static class PhoneFeed
    {
        public const int Version = 1, MaxBytes = 49152, MaxItems = 40, MaxLabel = 20, TimeoutMs = 10000;
        public const string WorkerName = "widgal-iphone";
        public static readonly TimeSpan MinGap = TimeSpan.FromMinutes(2);
        // The iPhone refreshes a widget no more than every 15 minutes or so, and picks the time itself.
        public const int PhoneMinutes = 15;
        public static readonly string[] Slots = Enumerable.Range(1, 8).Select(i => "t" + i).ToArray();
        public static readonly string[][] Styles = { new[] { "list", "List" }, new[] { "glance", "Glance" }, new[] { "counter", "Big number" } };
        public static readonly string[][] Themes = { new[] { "cobalt", "Cobalt" }, new[] { "purple", "Purple" }, new[] { "green", "Green" }, new[] { "graphite", "Graphite" }, new[] { "teal", "Teal" }, new[] { "red", "Red" } };
        public static readonly string[][] Accents = { new[] { "yellow", "Yellow" }, new[] { "mint", "Mint" }, new[] { "pink", "Pink" }, new[] { "orange", "Orange" }, new[] { "sky", "Sky" }, new[] { "white", "White" } };
        public const int MaxValue = 12, MaxLines = 6, MaxLine = 30;
        static bool Known(string[][] names, string v) { return names.Any(n => n[0] == v); }
        static string ConfFile { get { return Path.Combine(Store.Dir, "phone.json"); } }
        static string SecretFile { get { return Path.Combine(Store.Dir, "phone.secret"); } }
        static string StateFile { get { return Path.Combine(Store.Dir, "phone-state.json"); } }
        static readonly System.Text.RegularExpressions.Regex Num = new System.Text.RegularExpressions.Regex(@"^(-?\d[\d,]*(?:\.\d+)?)\s?(%|°|ms|GB|MB|km/h)?$");

        public class Conf { public string baseUrl = "", id = ""; }
        public class State { public string hash = "", generatedAt = "", publishedAt = "", lastTry = "", result = ""; }
        public class Snap { public List<object> Templates = new List<object>(); public string Hash = ""; public int Refresh = PhoneMinutes; }

        public static bool Shown(Template t) { return t != null && Slots.Contains(t.iphoneSlot ?? ""); }
        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static string Iso(DateTime utc) { return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture); }

        public static Conf Load()
        {
            try { return File.Exists(ConfFile) ? Json().Deserialize<Conf>(File.ReadAllText(ConfFile, Encoding.UTF8)) ?? new Conf() : new Conf(); }
            catch { return new Conf(); }
        }
        public static bool Ready { get { var c = Load(); return c.baseUrl != "" && c.id != "" && File.Exists(SecretFile); } }
        public static string Url() { var c = Load(); return c.baseUrl == "" || c.id == "" ? null : c.baseUrl + "/f/" + c.id + ".json"; }

        static string Token()
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(SecretFile), null, DataProtectionScope.CurrentUser)); }
            catch { return null; }
        }

        static string Random(int bytes)
        {
            var b = new byte[bytes];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        // ---------- setup: the Worker in the user's own Cloudflare account ----------

        // The user's Cloudflare API token, made from the template «Edit Cloudflare Workers». Pool threads only; returns
        // null when done, else what went wrong in plain words. The token itself is never written, logged or shown.
        public static string Setup(string cfToken)
        {
            cfToken = (cfToken ?? "").Trim();
            if (cfToken.Length < 20) return "That does not look like a Cloudflare API token.";
            try
            {
                Func<string, string, string, string, Dictionary<string, object>> api = (method, path, type, body) => Cf(cfToken, method, path, type, body);
                var accounts = api("GET", "/accounts", null, null);
                var list = accounts["result"] as System.Collections.ArrayList;
                if (list == null || list.Count == 0) return "The token cannot see any Cloudflare account. Make it with the «Edit Cloudflare Workers» template.";
                string account = (string)((Dictionary<string, object>)list[0])["id"];
                var sub = api("GET", "/accounts/" + account + "/workers/subdomain", null, null);
                var subRes = sub["result"] as Dictionary<string, object>;
                string subdomain = subRes != null ? subRes["subdomain"] as string : null;
                if (string.IsNullOrEmpty(subdomain))
                    return "Your Cloudflare account has no workers.dev name yet. Open dash.cloudflare.com, choose «Workers & Pages» once to pick one, then try again.";
                // The KV namespace that keeps the feed: found by its title, or made.
                string ns = null;
                var spaces = api("GET", "/accounts/" + account + "/storage/kv/namespaces?per_page=100", null, null)["result"] as System.Collections.ArrayList;
                if (spaces != null)
                    foreach (Dictionary<string, object> n in spaces) if ((string)n["title"] == WorkerName) ns = (string)n["id"];
                if (ns == null) ns = (string)((Dictionary<string, object>)api("POST", "/accounts/" + account + "/storage/kv/namespaces", "application/json", Json().Serialize(new Dictionary<string, object> { { "title", WorkerName } }))["result"])["id"];
                // The Worker, with the feed's upload token as its secret.
                string token = Random(32), id = Random(32);
                string boundary = "----widgal" + Random(12);
                var meta = new Dictionary<string, object> {
                    { "main_module", "index.js" }, { "compatibility_date", "2026-12-01" },
                    { "bindings", new object[] {
                        new Dictionary<string, object> { { "type", "kv_namespace" }, { "name", "FEED" }, { "namespace_id", ns } },
                        new Dictionary<string, object> { { "type", "secret_text" }, { "name", "UPLOAD_TOKEN" }, { "text", token } } } } };
                var sb = new StringBuilder();
                sb.Append("--").Append(boundary).Append("\r\nContent-Disposition: form-data; name=\"metadata\"; filename=\"metadata.json\"\r\nContent-Type: application/json\r\n\r\n").Append(Json().Serialize(meta)).Append("\r\n");
                sb.Append("--").Append(boundary).Append("\r\nContent-Disposition: form-data; name=\"index.js\"; filename=\"index.js\"\r\nContent-Type: application/javascript+module\r\n\r\n").Append(WorkerJs()).Append("\r\n");
                sb.Append("--").Append(boundary).Append("--\r\n");
                api("PUT", "/accounts/" + account + "/workers/scripts/" + WorkerName, "multipart/form-data; boundary=" + boundary, sb.ToString());
                api("POST", "/accounts/" + account + "/workers/scripts/" + WorkerName + "/subdomain", "application/json", "{\"enabled\":true}");
                Directory.CreateDirectory(Store.Dir);
                File.WriteAllBytes(SecretFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
                Store.WriteAtomic(ConfFile, Json().Serialize(new Conf { baseUrl = "https://" + WorkerName + "." + subdomain + ".workers.dev", id = id }));
                try { File.Delete(StateFile); } catch { }
                Store.Log("iphone feed: the Worker was set up in the user's Cloudflare account");
                return null;
            }
            catch (CfError e) { Store.Log("iphone feed setup: " + e.Message); return "Cloudflare said: " + e.Message; }
            catch (Exception e) { Store.Log("iphone feed setup: " + e.Message); return "It did not work: " + e.Message; }
        }

        class CfError : Exception { public CfError(string m) : base(m) { } }

        static Dictionary<string, object> Cf(string token, string method, string path, string type, string body)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create("https://api.cloudflare.com/client/v4" + path);
            req.Method = method; req.Timeout = 30000; req.UserAgent = "Widgal";
            req.Headers["Authorization"] = "Bearer " + token;
            if (body != null)
            {
                var bytes = new UTF8Encoding(false).GetBytes(body);
                req.ContentType = type; req.ContentLength = bytes.Length;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            }
            string text;
            try { using (var resp = req.GetResponse()) using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = r.ReadToEnd(); }
            catch (WebException e)
            {
                if (e.Response == null) throw new CfError(e.Status.ToString());
                using (var r = new StreamReader(e.Response.GetResponseStream(), Encoding.UTF8)) text = r.ReadToEnd();
            }
            var o = Json().DeserializeObject(text) as Dictionary<string, object>;
            if (o == null) throw new CfError("an unreadable answer");
            object ok; o.TryGetValue("success", out ok);
            if (!(ok is bool) || !(bool)ok)
            {
                object errs; o.TryGetValue("errors", out errs);
                var first = errs is object[] && ((object[])errs).Length > 0 ? ((object[])errs)[0] as Dictionary<string, object> : null;
                throw new CfError(first != null && first.ContainsKey("message") ? Convert.ToString(first["message"]) : "the request failed");
            }
            return o;
        }

        // The Worker's code, embedded in Widgal.exe at build time (worker\src\index.js).
        static string WorkerJs()
        {
            using (var s = typeof(PhoneFeed).Assembly.GetManifestResourceStream("worker.js"))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        // What the user pastes into the Claude app on iPhone (the free plan is enough) to make the widget.
        public static string ClaudeText()
        {
            string url = Url() ?? "<your feed link>";
            return "Make me an iPhone Home Screen widget for my Windows PC's stats, from this JSON feed (GET, no key):\n" + url + "\n\n"
                + "Format (version 1): { v, generatedAt, publishedAt (ISO times, UTC), refreshMinutes, device: { online }, templates: [ { id (t1..t8), name, "
                + "style (list | glance | counter, optional), theme (cobalt | purple | green | graphite | teal | red, optional), accent (yellow | mint | pink | orange | sky | white, optional), "
                + "items: [ { app, appName, key, label, value (a number, or text), unit (optional), status (ok | warn | bad | idle), trend (optional numbers, oldest first), at } ] } ] }.\n\n"
                + "Show one template per widget (let me pick which by its id or name), each item's label and value with its unit, coloured by status: ok green, warn yellow, bad red, idle white. "
                + "Use the template's theme and accent when given. If publishedAt is older than 45 minutes, show that the PC is offline. Refresh every refreshMinutes.";
        }

        // ---------- the feed ----------

        // The value as a number with its unit when it is one («12%», «24°», «1,234»), else as text.
        public static object Value(string shown, out string unit)
        {
            unit = null;
            string all = string.Join("\n", (shown ?? "").Split('\n').Select(l => l.Trim()).Where(l => l != ""));
            string v = all.Split('\n')[0];
            var m = Num.Match(v);
            double d;
            if (m.Success && double.TryParse(m.Groups[1].Value.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
            {
                if (m.Groups[2].Success) unit = m.Groups[2].Value;
                return d;
            }
            var lines = all.Split('\n');
            if (lines.Length > 1) return string.Join("\n", lines.Take(MaxLines).Select(l => Cut(l, MaxLine)));
            return Cut(all, MaxValue);
        }

        public static string Cut(string s, int under) { return s.Length < under ? s : s.Substring(0, under - 2) + "…"; }
        public static string Status(string level) { return level == "ok" || level == "warn" || level == "bad" ? level : "idle"; }
        static string Label(string label) { label = (label ?? "").Trim(); return label.Length < MaxLabel ? label : label.Substring(0, MaxLabel - 2) + "…"; }

        // Speedtest's results as the Net field's trend, oldest first.
        public static List<double> TrendOf(Field f)
        {
            if (f.Ref != Device.App + "/net") return null;
            try
            {
                if (!File.Exists(Speedtest.LogFile)) return null;
                var list = new List<double>();
                foreach (var line in File.ReadAllLines(Speedtest.LogFile, Encoding.UTF8).Reverse())
                {
                    if (list.Count >= 30) break;
                    if (!line.Trim().StartsWith("{")) continue;
                    try
                    {
                        var o = (Dictionary<string, object>)Json().DeserializeObject(line);
                        object d;
                        if (o.TryGetValue("download_mbps", out d) && d != null) list.Add(Math.Round(Convert.ToDouble(d, System.Globalization.CultureInfo.InvariantCulture), 1));
                    }
                    catch { }
                }
                list.Reverse();
                return list.Count > 0 ? list : null;
            }
            catch { return null; }
        }

        // The templates sent, read on the thread that owns Store. The hash leaves out the times, so only a change of
        // what is shown renews generatedAt.
        public static Snap Snapshot(IEnumerable<Template> templates, IDictionary<string, Field> fields, DateTime nowUtc, Func<Field, List<double>> trendOf)
        {
            var snap = new Snap();
            var sig = new StringBuilder();
            string now = Iso(nowUtc);
            foreach (var t in templates.Where(Shown).OrderBy(t => Array.IndexOf(Slots, t.iphoneSlot)))
            {
                var tpl = new Dictionary<string, object> { { "id", t.iphoneSlot }, { "name", (t.name ?? "").Trim() } };
                sig.Append("\u0001").Append(t.iphoneSlot).Append("\u0002").Append(t.name);
                var items = new List<object>();
                foreach (var r in t.fields)
                {
                    if (items.Count >= MaxItems) break;
                    Field f;
                    if (!fields.TryGetValue(r, out f) || f.App == "calc") continue;
                    string unit;
                    object value = Value(f.Value, out unit);
                    var item = new Dictionary<string, object> { { "app", f.App }, { "appName", f.AppName }, { "key", f.Id }, { "label", Label(f.Label) }, { "value", value } };
                    if (unit != null) item["unit"] = unit;
                    item["status"] = Status(f.Level);
                    var trend = trendOf == null ? null : trendOf(f);
                    if (trend != null && trend.Count > 0) item["trend"] = trend.Cast<object>().ToList();
                    item["at"] = now;
                    items.Add(item);
                    sig.Append("\u0003").Append(f.Ref).Append('=').Append(Json().Serialize(item.Where(k => k.Key != "at").ToDictionary(k => k.Key, k => k.Value)));
                }
                if (Known(Styles, t.iphoneStyle)) tpl["style"] = t.iphoneStyle;
                if (Known(Themes, t.iphoneTheme)) tpl["theme"] = t.iphoneTheme;
                if (Known(Accents, t.iphoneAccent)) tpl["accent"] = t.iphoneAccent;
                tpl["items"] = items;
                sig.Append("\u0004").Append(t.iphoneStyle).Append('|').Append(t.iphoneTheme).Append('|').Append(t.iphoneAccent);
                snap.Templates.Add(tpl);
            }
            using (var sha = SHA256.Create())
                snap.Hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sig.ToString()))).Replace("-", "").ToLowerInvariant();
            return snap;
        }

        // The feed's text: generatedAt kept from the last published content when it is the same. Over the size limit,
        // trends go first, then items from the end.
        public static string Build(Snap snap, State last, DateTime nowUtc)
        {
            string now = Iso(nowUtc);
            string generated = last != null && last.hash == snap.Hash && last.generatedAt != "" ? last.generatedAt : now;
            for (int round = 0; ; round++)
            {
                var root = new Dictionary<string, object> { { "v", Version }, { "generatedAt", generated }, { "publishedAt", now }, { "refreshMinutes", snap.Refresh }, { "device", new Dictionary<string, object> { { "online", true } } }, { "templates", snap.Templates } };
                string text = Json().Serialize(root);
                if (Encoding.UTF8.GetByteCount(text) <= MaxBytes || round > Slots.Length * MaxItems + 1) return text;
                var all = snap.Templates.Cast<Dictionary<string, object>>().ToList();
                var withTrend = all.SelectMany(t => (List<object>)t["items"]).Cast<Dictionary<string, object>>().Where(i => i.ContainsKey("trend")).ToList();
                if (withTrend.Count > 0) { foreach (var i in withTrend) i.Remove("trend"); continue; }
                var lastWith = all.LastOrDefault(t => ((List<object>)t["items"]).Count > 0);
                if (lastWith == null) return text;
                var list = (List<object>)lastWith["items"];
                list.RemoveAt(list.Count - 1);
            }
        }

        public static State LoadState()
        {
            try { return File.Exists(StateFile) ? Json().Deserialize<State>(File.ReadAllText(StateFile, Encoding.UTF8)) ?? new State() : new State(); }
            catch { return new State(); }
        }

        static DateTime Parse(string iso)
        {
            DateTime d;
            return DateTime.TryParse(iso ?? "", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out d) ? d : DateTime.MinValue;
        }

        // Pure, for --test-phone: due once MinGap has passed since the last try, at once when the content changed, else
        // (the heartbeat) once a refresh period has passed; a failed try is retried the next cycle. Cloudflare's free plan
        // allows 1000 writes a day, and this makes at most 720.
        public static bool Due(State st, string hash, DateTime nowUtc, int refresh)
        {
            var gap = nowUtc - Parse(st.lastTry);
            if (gap < MinGap) return false;
            if (st.result != "ok" || st.hash != hash) return true;
            return gap >= TimeSpan.FromMinutes(Math.Max(1, refresh)) - TimeSpan.FromSeconds(20);
        }

        static int busy;

        // Sends the snapshot when due, on a pool thread or --lock-feed's own: never a window's thread.
        public static void Send(Snap snap, int timeoutMs)
        {
            if (snap == null || snap.Templates.Count == 0 || !Ready) return;
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            try
            {
                var st = LoadState();
                var now = DateTime.UtcNow;
                if (!Due(st, snap.Hash, now, snap.Refresh)) return;
                string text = Build(snap, st, now);
                string result = Put(Url(), new UTF8Encoding(false).GetBytes(text), Math.Max(1000, Math.Min(TimeoutMs, timeoutMs)));
                var root = (Dictionary<string, object>)Json().DeserializeObject(text);
                var next = new State { lastTry = Iso(now), result = result, hash = st.hash, generatedAt = st.generatedAt, publishedAt = st.publishedAt };
                if (result == "ok") { next.hash = snap.Hash; next.generatedAt = (string)root["generatedAt"]; next.publishedAt = (string)root["publishedAt"]; }
                if (result != st.result) Store.Log(result == "ok" ? "iphone feed: uploaded" : "iphone feed: " + result);
                try { Store.WriteAtomic(StateFile, Json().Serialize(next)); } catch (Exception e) { Store.Log("iphone feed state: " + e.Message); }
            }
            catch (Exception e) { Store.Log("iphone feed: " + e.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }

        // One PUT with the token; «ok» or why not. The token never goes into what is returned or logged.
        static string Put(string url, byte[] body, int timeoutMs)
        {
            string token = Token();
            if (url == null || token == null) return "not set up";
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "PUT"; req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
                req.ContentType = "application/json; charset=utf-8"; req.UserAgent = "Widgal";
                req.Headers["Authorization"] = "Bearer " + token;
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                    return (int)resp.StatusCode == 200 ? "ok" : "HTTP " + (int)resp.StatusCode;
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                return r != null ? "HTTP " + (int)r.StatusCode : e.Status.ToString();
            }
            catch (Exception e) { return e.GetType().Name; }
        }

        // The window's line: the last try's time and result.
        public static string StatusLine()
        {
            if (!Ready) return "Not set up";
            var st = LoadState();
            if (st.lastTry == "") return "Nothing sent yet";
            var at = Parse(st.lastTry).ToLocalTime().ToString("HH:mm");
            return st.result == "ok" ? "Sent at " + at : "Last try " + at + " failed (" + st.result + ")";
        }

        // «Widgal.exe --test-phone <file>»: the feed builder alone, with made-up fields; no file, no network.
        public static string Test()
        {
            var o = new StringBuilder();
            int fails = 0;
            Action<bool, string> check = (ok, what) => { o.AppendLine((ok ? "ok   " : "FAIL ") + what); if (!ok) fails++; };
            var fields = new Dictionary<string, Field>();
            Action<string, string, string, string, string> add = (app, id, label, value, level) =>
            { var f = new Field { App = app, AppName = app, Id = id, Label = label, Value = value, Level = level }; fields[f.Ref] = f; };
            add(Device.App, "cpu", "CPU", "12%", "ok");
            add(Device.App, "net", "Mbps", "412", null);
            add(Weather.App, "sky", "Sky", "Partly cloudy", null);
            add(Weather.App, "wind", "Wind", "18 km/h", "warn");
            var t1 = new Template { id = "a", name = "First", iphoneSlot = "t1", iphoneStyle = "glance", iphoneTheme = "nope", fields = new List<string> { Device.App + "/cpu", Device.App + "/net", Weather.App + "/wind", "calc/pad" } };
            var t2 = new Template { id = "b", name = "Weather", iphoneSlot = "t2", fields = new List<string> { Weather.App + "/sky" } };
            var off = new Template { id = "c", name = "Not sent", fields = new List<string> { Device.App + "/cpu" } };
            var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
            var snap = Snapshot(new[] { off, t2, t1 }, fields, now, f => f.Id == "net" ? new List<double> { 100, 200 } : null);
            check(snap.Templates.Count == 2, "only templates with a slot are sent, in slot order");
            var a = (Dictionary<string, object>)snap.Templates[0];
            var items = (List<object>)a["items"];
            check((string)a["id"] == "t1" && items.Count == 3, "the calculator is never sent");
            var cpu = (Dictionary<string, object>)items[0];
            check(Convert.ToDouble(cpu["value"]) == 12 && (string)cpu["unit"] == "%" && (string)cpu["status"] == "ok", "«12%» goes as the number 12 with unit %");
            var wind = (Dictionary<string, object>)items[2];
            check(Convert.ToDouble(wind["value"]) == 18 && (string)wind["unit"] == "km/h" && (string)wind["status"] == "warn", "«18 km/h» goes as 18 km/h, warn");
            check(((List<object>)((Dictionary<string, object>)items[1])["trend"]).Count == 2, "Net carries Speedtest's trend");
            check((string)a["style"] == "glance" && !a.ContainsKey("theme"), "a known style is sent, an unknown theme is not");
            var sky = (Dictionary<string, object>)((List<object>)((Dictionary<string, object>)snap.Templates[1])["items"])[0];
            check((string)sky["value"] == "Partly clo…", "a long text value is cut for the iPhone's room");
            var again = Snapshot(new[] { off, t2, t1 }, fields, now.AddMinutes(5), f => f.Id == "net" ? new List<double> { 100, 200 } : null);
            check(again.Hash == snap.Hash, "the same content keeps its hash at another time");
            var text = Build(snap, new State { hash = snap.Hash, generatedAt = "2026-12-19T09:00:00Z" }, now);
            check(text.Contains("\"generatedAt\":\"2026-12-19T09:00:00Z\"") && text.Contains("\"publishedAt\":\"2026-12-19T10:00:00Z\""), "unchanged content keeps generatedAt, publishedAt is now");
            var st = new State { hash = snap.Hash, lastTry = "2026-12-19T09:59:00Z", result = "ok" };
            check(!Due(st, snap.Hash, now, 15), "never twice within 2 minutes");
            check(Due(new State { hash = "x", lastTry = "2026-12-19T09:57:00Z", result = "ok" }, snap.Hash, now, 15), "a change goes after 2 minutes");
            check(!Due(new State { hash = snap.Hash, lastTry = "2026-12-19T09:50:00Z", result = "ok" }, snap.Hash, now, 15) && Due(new State { hash = snap.Hash, lastTry = "2026-12-19T09:45:00Z", result = "ok" }, snap.Hash, now, 15), "the heartbeat waits its 15 minutes");
            check(ClaudeText().Contains("templates") && ClaudeText().Contains("status"), "the text for Claude describes the feed");
            string js = WorkerJs();
            check(js.Contains("UPLOAD_TOKEN") && js.Contains("/f/"), "the Worker's code is inside Widgal.exe");
            o.AppendLine(fails == 0 ? "all passed" : fails + " FAILED");
            return o.ToString();
        }
    }
}
