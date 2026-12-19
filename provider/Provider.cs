// The packaged piece Windows talks to for lock screen widgets. It holds no logic of its own:
// Widgal.exe writes lock.json with what each widget shows, and this turns it into Adaptive Cards.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;

namespace WidgalProvider
{
    [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClassFactory
    {
        [PreserveSig] int CreateInstance(IntPtr outer, ref Guid riid, out IntPtr obj);
        [PreserveSig] int LockServer(bool fLock);
    }

    class Factory : IClassFactory
    {
        public int CreateInstance(IntPtr outer, ref Guid riid, out IntPtr obj)
        {
            obj = IntPtr.Zero;
            try
            {
                IntPtr unk = Marshal.GetComInterfaceForObject(Program.Instance, typeof(IWidgetProvider));
                Guid id = riid;
                int hr = Marshal.QueryInterface(unk, ref id, out obj);
                Marshal.Release(unk);
                return hr;
            }
            catch (Exception e) { Log.Write(e.ToString()); return Marshal.GetHRForException(e); }
        }
        public int LockServer(bool fLock) { return 0; }
    }

    static class Log
    {
        static readonly string File1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IbnKabed", "Widgal", "provider-log.txt");
        public static void Write(string s)
        {
            try
            {
                var info = new FileInfo(File1);
                if (info.Exists && info.Length > 200000) info.Delete();
                File.AppendAllText(File1, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n");
            }
            catch { }
        }
    }

    class Live { public string Definition; public WidgetSize Size; }

    class Provider : IWidgetProvider
    {
        public static readonly string LockFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IbnKabed", "Widgal", "lock.json");
        public static readonly string PinnedFile = Path.Combine(Path.GetDirectoryName(LockFile), "pinned.json");
        readonly Dictionary<string, Live> live = new Dictionary<string, Live>();
        DateTime seen;

        public int LiveCount { get { lock (live) return live.Count; } }

        static string Esc(string s) { return new JavaScriptSerializer().Serialize(s ?? ""); }

        static string Color(string level)
        {
            return level == "ok" ? "Good" : level == "warn" ? "Warning" : level == "bad" ? "Attention" : "Default";
        }

        static string Card(Dictionary<string, object> slot, WidgetSize size)
        {
            var body = new List<string>();
            bool center = false;
            var rows = slot == null ? new object[0] : ((ArrayList)slot["rows"]).ToArray();
            int room = size == WidgetSize.Small ? 2 : size == WidgetSize.Medium ? 4 : 8;
            string style = slot == null ? "list" : (string)slot["style"];
            if (rows.Length == 0)
                body.Add("{\"type\":\"TextBlock\",\"text\":" + Esc("Choose what to show in Widgal") + ",\"wrap\":true}");
            if (size == WidgetSize.Small && rows.Length > 0)
            {
                // The lock screen's one small size: like Windows' own cards, large values with their names, whatever the
                // template's shape. Windows already writes the widget's name in the card's head, so the card does not
                // repeat it. Up to four fields: three or four take two lines of two, one or two stay on one line,
                // centred in the card's height.
                var four = rows.Take(4).Cast<Dictionary<string, object>>().ToList();
                for (int at = 0; at < four.Count; at += 2)
                {
                    // A value with its name under it is too tall for two lines in the card, so the name sits beside the
                    // value, on its baseline, and two lines fit.
                    var cols = four.Skip(at).Take(2).Select(r =>
                        "{\"type\":\"Column\",\"width\":\"stretch\",\"items\":[{\"type\":\"ColumnSet\",\"columns\":[" +
                        "{\"type\":\"Column\",\"width\":\"auto\",\"items\":[{\"type\":\"TextBlock\",\"text\":" + Esc((string)r["value"]) + ",\"size\":\"ExtraLarge\",\"weight\":\"Bolder\",\"color\":\"" + Color((string)r["level"]) + "\",\"wrap\":false}]}," +
                        "{\"type\":\"Column\",\"width\":\"stretch\",\"verticalContentAlignment\":\"Bottom\",\"items\":[{\"type\":\"TextBlock\",\"text\":" + Esc((string)r["label"]) + ",\"isSubtle\":true,\"size\":\"Small\",\"wrap\":false}]}]}]}").ToList();
                    if (cols.Count == 1 && four.Count > 2) cols.Add("{\"type\":\"Column\",\"width\":\"stretch\",\"items\":[]}");
                    body.Add("{\"type\":\"ColumnSet\",\"spacing\":\"" + (at == 0 ? "None" : "Small") + "\",\"columns\":[" + string.Join(",", cols) + "]}");
                }
                rows = new object[0];
                center = true;
            }
            else if (style == "strip" && rows.Length > 0)
            {
                // «Strip»: every field in one line, side by side
                var cols = rows.Take(room).Cast<Dictionary<string, object>>().Select(r =>
                    "{\"type\":\"Column\",\"width\":\"stretch\",\"items\":[" +
                    "{\"type\":\"TextBlock\",\"text\":" + Esc((string)r["value"]) + ",\"weight\":\"Bolder\",\"color\":\"" + Color((string)r["level"]) + "\",\"horizontalAlignment\":\"Center\"}," +
                    "{\"type\":\"TextBlock\",\"text\":" + Esc((string)r["label"]) + ",\"isSubtle\":true,\"size\":\"Small\",\"spacing\":\"None\",\"horizontalAlignment\":\"Center\"}]}");
                body.Add("{\"type\":\"ColumnSet\",\"columns\":[" + string.Join(",", cols) + "]}");
                rows = new object[0];
            }
            int i = 0;
            foreach (Dictionary<string, object> r in rows.Take(room))
            {
                string label = (string)r["label"], value = (string)r["value"], color = Color((string)r["level"]);
                if (style == "big" && i == 0)
                {
                    body.Add("{\"type\":\"TextBlock\",\"text\":" + Esc(value) + ",\"size\":\"ExtraLarge\",\"weight\":\"Bolder\",\"color\":\"" + color + "\",\"wrap\":false}");
                    body.Add("{\"type\":\"TextBlock\",\"text\":" + Esc(label) + ",\"isSubtle\":true,\"spacing\":\"None\"}");
                }
                else
                {
                    body.Add("{\"type\":\"ColumnSet\",\"spacing\":\"Small\",\"columns\":[" +
                        "{\"type\":\"Column\",\"width\":\"stretch\",\"items\":[{\"type\":\"TextBlock\",\"text\":" + Esc(label) + ",\"isSubtle\":true}]}," +
                        "{\"type\":\"Column\",\"width\":\"auto\",\"items\":[{\"type\":\"TextBlock\",\"text\":" + Esc(value) + ",\"weight\":\"Bolder\",\"color\":\"" + color + "\",\"horizontalAlignment\":\"Right\"}]}]}");
                }
                i++;
            }
            return "{\"type\":\"AdaptiveCard\",\"version\":\"1.5\",\"$schema\":\"http://adaptivecards.io/schemas/adaptive-card.json\"," + (center ? "\"verticalContentAlignment\":\"Center\"," : "") + "\"body\":[" + string.Join(",", body) + "]}";
        }

        static Dictionary<string, object> Slots()
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var root = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(LockFile, Encoding.UTF8));
                    return (Dictionary<string, object>)root["slots"];
                }
                catch (IOException) { Thread.Sleep(200); }
                catch (Exception e) { Log.Write("lock.json: " + e.Message); break; }
            }
            return new Dictionary<string, object>();
        }

        void Push(string id, Live w, Dictionary<string, object> slots)
        {
            object slot;
            slots.TryGetValue(w.Definition, out slot);
            var o = new WidgetUpdateRequestOptions(id);
            o.Template = Card(slot as Dictionary<string, object>, w.Size);
            o.Data = "{}";
            WidgetManager.GetDefault().UpdateWidget(o);
        }

        void Track(WidgetContext c)
        {
            var w = new Live { Definition = c.DefinitionId, Size = c.Size };
            lock (live) live[c.Id] = w;
            try { Push(c.Id, w, Slots()); } catch (Exception e) { Log.Write(e.ToString()); }
        }

        void Drop(string id) { lock (live) live.Remove(id); }

        // Tells Widgal which widgets the user pinned, so it reads only those apps. Widgal.exe creates the
        // file: a file this package made under AppData would stay in its private copy, so only an existing one is changed.
        public static void SavePinned(string gone = null)
        {
            try
            {
                if (!File.Exists(PinnedFile)) return;
                // Null, not empty, when no widget of this provider is pinned.
                var ids = (WidgetManager.GetDefault().GetWidgetInfos() ?? new WidgetInfo[0])
                    .Where(i => i.WidgetContext.Id != gone).Select(i => i.WidgetContext.DefinitionId).Distinct().OrderBy(x => x);
                var bytes = new UTF8Encoding(false).GetBytes("{\"pinned\":[" + string.Join(",", ids.Select(Esc)) + "]}");
                using (var fs = new FileStream(PinnedFile, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                { fs.SetLength(0); fs.Write(bytes, 0, bytes.Length); }
            }
            catch (Exception e) { Log.Write("pinned: " + e.Message); }
        }

        // lock.json changes when data is gathered or the window is used; widgets follow it.
        public void Poll()
        {
            try
            {
                var at = File.GetLastWriteTimeUtc(LockFile);
                if (at == seen) return;
                seen = at;
                var slots = Slots();
                KeyValuePair<string, Live>[] now;
                lock (live) now = live.ToArray();
                foreach (var w in now) Push(w.Key, w.Value, slots);
            }
            catch (Exception e) { Log.Write(e.ToString()); }
        }

        public void CreateWidget(WidgetContext c) { Program.Touch(); Track(c); SavePinned(); }
        public void DeleteWidget(string id, string state) { Program.Touch(); Drop(id); SavePinned(id); }
        public void OnActionInvoked(WidgetActionInvokedArgs a) { Program.Touch(); }
        public void OnWidgetContextChanged(WidgetContextChangedArgs a) { Program.Touch(); Track(a.WidgetContext); }
        public void Activate(WidgetContext c) { Program.Touch(); Track(c); }
        public void Deactivate(string id) { Program.Touch(); Drop(id); }
    }

    static class Program
    {
        public static readonly Provider Instance = new Provider();
        static long last = DateTime.UtcNow.Ticks;
        public static void Touch() { Interlocked.Exchange(ref last, DateTime.UtcNow.Ticks); }

        [DllImport("ole32.dll")]
        static extern int CoRegisterClassObject(ref Guid clsid, [MarshalAs(UnmanagedType.IUnknown)] object obj, uint ctx, uint flags, out uint cookie);
        [DllImport("ole32.dll")]
        static extern int CoRevokeClassObject(uint cookie);

        [MTAThread]
        static int Main()
        {
            Guid clsid = new Guid("A82C8950-F2D9-443E-A11A-D205840CE862");
            uint cookie;
            int hr = CoRegisterClassObject(ref clsid, new Factory(), 4 /*LOCAL_SERVER*/, 1 /*MULTIPLEUSE*/, out cookie);
            if (hr != 0) { Log.Write("register failed 0x" + hr.ToString("X8")); return hr; }
            Provider.SavePinned();
            // Stays while a widget is showing; Windows starts it again when one is needed.
            while (Instance.LiveCount > 0 || DateTime.UtcNow.Ticks - Interlocked.Read(ref last) < TimeSpan.FromMinutes(5).Ticks)
            {
                Thread.Sleep(15000);
                Instance.Poll();
            }
            CoRevokeClassObject(cookie);
            return 0;
        }
    }
}
