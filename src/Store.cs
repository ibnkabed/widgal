using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Widgal
{
    // Where Widgal keeps its settings and what it reads. Everything stays on this PC under %APPDATA%\IbnKabed\Widgal,
    // except the iPhone feed, which goes only to the user's own Cloudflare Worker (PhoneFeed).
    static class Store
    {
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IbnKabed", "Widgal");
        public static string Local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IbnKabed", "Widgal");
        public static string LayoutFile { get { return Path.Combine(Dir, "layout.json"); } }
        public static string LockFile { get { return Path.Combine(Dir, "lock.json"); } }
        public static string LogFile { get { return Path.Combine(Dir, "log.txt"); } }
        public static string PinnedFile { get { return Path.Combine(Dir, "pinned.json"); } }
        public static readonly string Project = Path.GetDirectoryName(Application.ExecutablePath);

        // For tests and the video: --data <folder> keeps everything in that folder instead.
        public static void Use(string dir) { Dir = Path.GetFullPath(dir); Local = Path.Combine(Dir, "local"); }

        public static Layout Layout = new Layout();
        public static List<KeyValuePair<string, string>> Apps = new List<KeyValuePair<string, string>>();
        public static Dictionary<string, Field> Fields = new Dictionary<string, Field>();

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        public static void Log(string s)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var f = new FileInfo(LogFile);
                if (f.Exists && f.Length > 1 << 20) File.WriteAllLines(LogFile, File.ReadAllLines(LogFile, Encoding.UTF8).Skip(2000), Encoding.UTF8);
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public static string ReadLog()
        {
            try { return File.Exists(LogFile) ? File.ReadAllText(LogFile, Encoding.UTF8) : ""; }
            catch (Exception e) { return e.Message; }
        }

        public static void WriteAtomic(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        // Widgal's own sources, in the window's order. Each is there from the start, with «…» until first read.
        public static void AddBuiltIn()
        {
            Apps = new List<KeyValuePair<string, string>> {
                new KeyValuePair<string, string>(Device.App, Device.Name), new KeyValuePair<string, string>(Weather.App, Weather.Name),
                new KeyValuePair<string, string>(Drives.App, Drives.Name), new KeyValuePair<string, string>("calc", "Calculator") };
            var fields = new Dictionary<string, Field>(Fields);
            fields[Calc.Ref] = new Field { App = "calc", AppName = "Calculator", Id = "pad", Label = "Calculator", Value = "Ready" };
            foreach (var p in Device.Known)
            {
                var f = new Field { App = Device.App, AppName = Device.Name, Id = p[0], Label = p[1], Value = "…" };
                if (!fields.ContainsKey(f.Ref)) fields[f.Ref] = f;
            }
            foreach (var f in Device.Now.Concat(Weather.Now).Concat(Drives.Now)) fields[f.Ref] = f;
            Fields = fields;
        }

        public static bool Own(string app) { return true; }
        public static bool UsesDevice(Template t) { return t.fields.Any(r => r.StartsWith(Device.App + "/")); }
        public static bool UsesWeather(Template t) { return t.fields.Any(r => r.StartsWith(Weather.App + "/")); }
        public static bool UsesDrives(Template t) { return t.fields.Any(r => r.StartsWith(Drives.App + "/")); }
        public static bool OnlyDrives(Template t) { var r = Rows(t); return r.Count > 0 && r.All(f => f.App == Drives.App); }

        // The lock screen widgets the user pinned, as the provider reports them in pinned.json.
        // Null when no provider has reported yet: then every lock slot counts as shown.
        public static HashSet<string> Pinned()
        {
            try
            {
                if (!File.Exists(PinnedFile))
                {
                    // Created here so the packaged provider changes this file in place: a new file it made
                    // under AppData would stay in its own package copy, unseen by Widgal.
                    WriteAtomic(PinnedFile, "{\"pinned\":null}");
                    return null;
                }
                var root = (Dictionary<string, object>)Json().DeserializeObject(File.ReadAllText(PinnedFile, Encoding.UTF8));
                object o;
                if (root == null || !root.TryGetValue("pinned", out o) || !(o is object[])) return null;
                return new HashSet<string>(((object[])o).Select(x => x as string).Where(x => x != null));
            }
            catch (Exception e) { Log("pinned: " + e.Message); return null; }
        }

        // A template is in use when it is a desktop card, a taskbar widget, a lock screen widget that is pinned
        // (or the provider is not installed yet), or one of the iPhone feed's templates.
        public static List<Template> InUse()
        {
            var pinned = LockScreen.Installed ? Pinned() : new HashSet<string>();
            return Layout.templates.Where(t => t.desktop || t.taskbar || PhoneFeed.Shown(t) || (!string.IsNullOrEmpty(t.lockSlot) && (pinned == null || pinned.Contains(t.lockSlot)))).ToList();
        }

        public static void LoadLayout()
        {
            try
            {
                if (File.Exists(LayoutFile)) Layout = Json().Deserialize<Layout>(File.ReadAllText(LayoutFile, Encoding.UTF8)) ?? new Layout();
            }
            catch (Exception e)
            {
                // A damaged file is kept beside the new one, never overwritten.
                Log("layout: " + e.Message);
                try { File.Copy(LayoutFile, LayoutFile + ".damaged", true); } catch { }
            }
            EnsureTemplates();
        }

        // The starting templates, made once: one the user deletes stays deleted.
        public static void EnsureTemplates()
        {
            if (Layout.made) return;
            Layout.made = true;
            Func<string, string[], List<string>> refs = (app, ids) => ids.Select(i => app + "/" + i).ToList();
            Layout.templates.AddRange(new[] {
                new Template { id = "device", name = "Device", style = "tiles", desktop = true, w = 330, h = 210, fields = refs(Device.App, new[] { "cpu", "ram", "gpu", "temp", "disk", "uptime" }) },
                new Template { id = "net", name = "Net", taskbar = true, fields = refs(Device.App, new[] { "net" }) },
                new Template { id = "weather", name = "Weather", style = "big", w = 260, h = 200, fields = refs(Weather.App, new[] { "temp", "sky", "range", "wind" }) },
                new Template { id = "drives", name = "Drives", fields = refs(Drives.App, new[] { "count" }) },
                new Template { id = "calc", name = "Calculator", w = 260, h = 330, fields = new List<string> { Calc.Ref } },
            });
            SaveLayout();
        }

        // A template's name follows its fields' apps until the user types one: one app gives its name, several «A + B».
        public static bool AutoName(Template t)
        {
            if (t == null || t.nameSet) return false;
            if (!t.nameAuto && !DefaultName(t.name)) return false;
            var apps = new List<string>();
            foreach (var r in t.fields)
            {
                Field f;
                if (!Fields.TryGetValue(r, out f)) return false;
                if (!apps.Contains(f.AppName)) apps.Add(f.AppName);
            }
            string name = apps.Count == 0 ? "New template" : string.Join(" + ", apps);
            if (name.Length > 30) name = apps[0] + " +" + (apps.Count - 1);
            t.nameAuto = true;
            if (name == t.name) return false;
            t.name = name;
            return true;
        }

        static bool DefaultName(string n)
        {
            n = (n ?? "").Trim();
            return n == "" || n == "New template" || Apps.Any(a => a.Value == n) || n.Contains(" + ");
        }

        public static void SaveLayout()
        {
            try { WriteAtomic(LayoutFile, Json().Serialize(Layout)); WriteLock(); }
            catch (Exception e) { Log("save: " + e.Message); }
        }

        // What the lock screen shows, ready for the provider: one entry per widget it can host.
        public static void WriteLock()
        {
            var slots = new Dictionary<string, object>();
            foreach (var t in Layout.templates.Where(t => !string.IsNullOrEmpty(t.lockSlot)))
            {
                var rows = new List<object>();
                foreach (var f in Rows(t).Where(f => f.Ref != Calc.Ref))
                    rows.Add(new Dictionary<string, object> { { "label", f.Label }, { "value", (f.Value ?? "").Split('\n')[0] }, { "level", f.Level ?? "" } });
                slots[t.lockSlot] = new Dictionary<string, object> { { "title", t.name }, { "style", t.style == "free" ? "strip" : t.style }, { "rows", rows } };
            }
            var root = new Dictionary<string, object> { { "at", DateTime.Now.ToString("HH:mm") }, { "slots", slots } };
            WriteAtomic(LockFile, Json().Serialize(root));
        }

        public static List<Field> Rows(Template t)
        {
            var list = new List<Field>();
            foreach (var r in t.fields) { Field f; if (Fields.TryGetValue(r, out f)) list.Add(f); }
            return list;
        }
    }
}
