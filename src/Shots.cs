using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Widgal
{
    // «Widgal.exe --shots <dir>»: renders the starting templates, a taskbar strip, the window and the Net flyout to PNG
    // with sample values, in a throwaway data folder. The tests check every picture was made, and the app's video and
    // README use the same pictures, so they always show the current build.
    static class Shots
    {
        // The sample values: an ordinary afternoon on a PC.
        static readonly string[][] Sample = {
            new[] { Device.App, "cpu", "CPU", "12%", "ok" }, new[] { Device.App, "ram", "RAM", "9.4 GB", "ok" },
            new[] { Device.App, "gpu", "GPU", "3.1 GB", "ok" }, new[] { Device.App, "temp", "Heat", "54°", "ok" },
            new[] { Device.App, "disk", "Disk C", "212 GB", "ok" }, new[] { Device.App, "battery", "Battery", "86%", "ok" },
            new[] { Device.App, "top", "Top RAM", "Chrome", null }, new[] { Device.App, "uptime", "Uptime", "3d 4h", null },
            new[] { Device.App, "net", "Mbps", "412", null }, new[] { Device.App, "bt", "BT", "On", "ok" },
            new[] { Weather.App, "temp", "Temp", "24°", null }, new[] { Weather.App, "feels", "Feels like", "23°", null },
            new[] { Weather.App, "sky", "Sky", "Partly cloudy", null }, new[] { Weather.App, "range", "Today", "17° – 27°", null },
            new[] { Weather.App, "wind", "Wind", "14 km/h", null }, new[] { Weather.App, "humidity", "Humidity", "38%", null },
            new[] { Weather.App, "rain", "Rain", "10%", null }, new[] { Drives.App, "count", "USB", "2", null } };

        public static int Run(string dir)
        {
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            Store.Use(Path.Combine(Path.GetTempPath(), "widgal-shots-" + DateTime.Now.Ticks));
            Store.LoadLayout();
            Store.AddBuiltIn();
            foreach (var x in Sample)
            {
                var f = new Field { App = x[0], AppName = x[0] == Device.App ? Device.Name : x[0] == Weather.App ? Weather.Name : Drives.Name, Id = x[1], Label = x[2], Value = x[3], Level = x[4] };
                Store.Fields[f.Ref] = f;
            }
            var log = new StringBuilder();
            Action<string, Func<Bitmap>> shot = (name, make) =>
            {
                try { using (var b = make()) b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png); log.AppendLine("ok   " + name); }
                catch (Exception e) { log.AppendLine("FAIL " + name + ": " + e.Message); }
            };
            const float s = 2f;
            foreach (var t in Store.Layout.templates)
            {
                var size = Painter.Fixed(t);
                int w = (int)((size.IsEmpty ? t.w : size.Width) * s), h = (int)((size.IsEmpty ? t.h : size.Height) * s);
                shot("card-" + t.id, () =>
                {
                    var b = new Bitmap(w, h); b.SetResolution(96 * s, 96 * s);
                    using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(18, 24, 38)); Painter.Paint(g, new Rectangle(0, 0, w, h), t, s); }
                    return b;
                });
            }
            // Every style of one template, for the video's «pick a shape» scene.
            var device = Store.Layout.templates.First(t => t.id == "device");
            string keep = device.style;
            foreach (var style in new[] { "list", "big", "compact", "tiles", "strip" })
            {
                device.style = style;
                var size = Painter.Fixed(device);
                int w = (int)((size.IsEmpty ? 300 : size.Width) * s), h = (int)((size.IsEmpty ? 260 : size.Height) * s);
                shot("style-" + style, () =>
                {
                    var b = new Bitmap(w, h); b.SetResolution(96 * s, 96 * s);
                    using (var g = Graphics.FromImage(b)) { g.Clear(Color.FromArgb(18, 24, 38)); Painter.Paint(g, new Rectangle(0, 0, w, h), device, s); }
                    return b;
                });
            }
            device.style = keep;
            Action<string, Action<MainWindow>> view = (name, open) => shot(name, () =>
            {
                using (var win = new MainWindow())
                {
                    win.StartPosition = FormStartPosition.Manual; win.Location = new Point(-4000, -4000);
                    win.Show(); Application.DoEvents(); win.Reload(); Application.DoEvents();
                    if (open != null) { open(win); Application.DoEvents(); }
                    var b = new Bitmap(win.Width, win.Height);
                    win.DrawToBitmap(b, new Rectangle(0, 0, win.Width, win.Height));
                    win.Hide();
                    return b;
                }
            });
            view("window", null);
            Action<string, Action<MainWindow>> sheet = (name, open) => shot(name, () =>
            {
                Bitmap got = null;
                MainWindow.Capture = f => { got = new Bitmap(f.Width, f.Height); f.DrawToBitmap(got, new Rectangle(0, 0, f.Width, f.Height)); };
                try
                {
                    using (var win = new MainWindow())
                    {
                        win.StartPosition = FormStartPosition.Manual; win.Location = new Point(-4000, -4000);
                        win.Show(); Application.DoEvents(); open(win); win.Hide();
                    }
                }
                finally { MainWindow.Capture = null; }
                if (got == null) throw new Exception("no sheet");
                return got;
            });
            sheet("sheet-settings", w => w.ShowSettings());
            sheet("sheet-iphone", w => w.ShowPhoneSetup());
            try { NetFlyout.Snapshot(Path.Combine(dir, "net-flyout.png")); log.AppendLine("ok   net-flyout"); }
            catch (Exception e) { log.AppendLine("FAIL net-flyout: " + e.Message); }
            log.AppendLine(log.ToString().Contains("FAIL") ? "FAILED" : "all made");
            File.WriteAllText(Path.Combine(dir, "shots.txt"), log.ToString(), Encoding.UTF8);
            return log.ToString().Contains("FAIL") ? 1 : 0;
        }
    }
}
