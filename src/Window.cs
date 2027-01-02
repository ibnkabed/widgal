using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Widgal
{
    class Slot
    {
        public string Id, Name;
        public override string ToString() { return Name; }
    }

    class Choice
    {
        public string Id, Name;
        public override string ToString() { return Name; }
    }

    // The tool's window: the template on top, then its data, settings and preview, one page at a time.
    class MainWindow : Form
    {
        const int Wide = 470, Tall = 600; // the size of the other tools' windows beside the clock
        readonly ComboBox list = new ComboBox();
        readonly TextBox name = new TextBox();
        readonly ComboBox style = new ComboBox(), slot = new ComboBox(), phone = new ComboBox();
        readonly Label phoneLine = new Label();
        readonly ComboBox phoneStyle = new ComboBox(), phoneTheme = new ComboBox(), phoneAccent = new ComboBox();
        readonly CheckBox desktop = new CheckBox(), taskbar = new CheckBox();
        Button barLeft, barRight;
        readonly TreeView tree = new TreeView();
        readonly ListBox order = new ListBox();
        readonly Panel preview = new Panel();
        readonly Label status = new Label();
        readonly ToolTip tips = new ToolTip();
        readonly float s;
        bool loading;
        Template Cur { get { return list.SelectedItem as TemplateItem != null ? ((TemplateItem)list.SelectedItem).T : null; } }

        class TemplateItem
        {
            public Template T;
            public override string ToString()
            {
                return T.name + (T.desktop ? "  ▣" : "");
            }
        }

        int S(int v) { return (int)(v * s); }

        Button Btn(string text, EventHandler click, bool primary = false)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, AutoSize = true, BackColor = primary ? Theme.Accent : Theme.Field, ForeColor = primary ? Color.Black : Theme.Fore, Margin = new Padding(S(4)), Padding = new Padding(S(6), S(2), S(6), S(2)) };
            b.FlatAppearance.BorderColor = Theme.Line;
            b.Click += click;
            return b;
        }

        // The same icon font as the other tools, with the name shown on hover.
        Button Icon_(string glyph, string tip, EventHandler click)
        {
            string family = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            var b = new Button { Text = glyph, Font = new Font(family, 12f), FlatStyle = FlatStyle.Flat, BackColor = Theme.Back, ForeColor = Theme.Sub, Size = new Size(S(34), S(30)), Margin = new Padding(S(2), 0, S(2), 0), RightToLeft = RightToLeft.No, TabStop = false, AccessibleName = tip };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Theme.Field;
            tips.SetToolTip(b, tip);
            b.Click += click;
            return b;
        }

        Form Sheet(string title, int w, int h)
        {
            var f = new Form { Text = title, BackColor = Theme.Back, ForeColor = Theme.Fore, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(S(w), S(h)) };
            f.HandleCreated += (a, b) => { int dark = 1; try { DwmSetWindowAttribute(f.Handle, 20, ref dark, 4); } catch { } };
            return f;
        }

        // «--shots»: a sheet is drawn to a picture instead of waiting for the user.
        internal static Action<Form> Capture;
        void ShowSheet(Form f)
        {
            if (Capture == null) { f.ShowDialog(this); return; }
            f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-4000, -4000);
            f.Show(); Application.DoEvents(); Capture(f); f.Close();
        }

        internal void ShowSettings()
        {
            using (var f = Sheet("Settings", 380, 456))
            {
                var box = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 12, Padding = new Padding(S(12)) };
                int row = 0;
                box.Controls.Add(Head("Read the data every"), 0, row++);
                var every = new ComboBox();
                Combo(every);
                var steps = new List<int> { 1, 5, 15, 30, 60 };
                int now = Math.Max(1, Store.Layout.refreshMinutes);
                if (!steps.Contains(now)) { steps.Add(now); steps.Sort(); }
                foreach (var m in steps) every.Items.Add(new Choice { Id = m.ToString(), Name = m == 1 ? "minute" : m == 60 ? "hour" : m + " minutes" });
                every.SelectedIndex = steps.IndexOf(now);
                every.SelectedIndexChanged += (a, b) => Program.Host.SetRefresh(int.Parse(((Choice)every.SelectedItem).Id));
                box.Controls.Add(every, 0, row++);
                box.Controls.Add(Head("Weather: a city, or empty for Windows' location"), 0, row++);
                var city = new TextBox { Dock = DockStyle.Top, BackColor = Theme.Field, ForeColor = Theme.Fore, BorderStyle = BorderStyle.FixedSingle, Text = Store.Layout.weatherCity ?? "" };
                city.Leave += (a, b) => { if (city.Text.Trim() != (Store.Layout.weatherCity ?? "")) { Store.Layout.weatherCity = city.Text.Trim(); Store.SaveLayout(); Program.Host.FreshWeather(); } };
                box.Controls.Add(city, 0, row++);
                Func<string, bool, Action<bool>, CheckBox> check = (text, on, set) =>
                {
                    var c = new CheckBox { Text = text, Checked = on, AutoSize = true, Margin = new Padding(0, S(10), 0, 0) };
                    c.CheckedChanged += (a, b) => { set(c.Checked); Store.SaveLayout(); };
                    box.Controls.Add(c, 0, row++);
                    return c;
                };
                check("Fahrenheit", Store.Layout.fahrenheit, v => { Store.Layout.fahrenheit = v; Program.Host.FreshWeather(); });
                check("Start with Windows", Store.Layout.startWithWindows, v => { Store.Layout.startWithWindows = v; Program.StartWithWindows(v); });
                check("One Speedtest a day (after you get Speedtest)", Store.Layout.dailySpeedtest, v => Store.Layout.dailySpeedtest = v);
                box.Controls.Add(Head("Lock screen widgets (optional)"), 0, row++);
                var lockRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
                var lockLine = new Label { AutoSize = true, ForeColor = Theme.Sub, Margin = new Padding(S(6), S(8), 0, 0), Text = LockScreen.Installed ? "Installed" : "Not installed" };
                lockRow.Controls.Add(Btn(LockScreen.Installed ? "Remove" : "Install", (a, b) => { lockLine.Text = LockScreen.Toggle(this); }));
                lockRow.Controls.Add(lockLine);
                box.Controls.Add(lockRow, 0, row++);
                var support = new LinkLabel { Text = "Support: report a problem or ask a question", AutoSize = true, LinkColor = Theme.Accent, ForeColor = Theme.Sub, Margin = new Padding(0, S(16), 0, 0) };
                support.LinkClicked += (a, b) => Program.Open("https://ibnkabed-support.pages.dev/?app=widgal&v=" + Program.Version + "&os=windows&lang=en");
                box.Controls.Add(support, 0, row++);
                var about = new LinkLabel { Text = "Widgal " + Program.Version + " · Copyright (c) 2026 IbnKabed · GPL-3.0 · Source", AutoSize = true, LinkColor = Theme.Accent, ForeColor = Theme.Sub, Margin = new Padding(0, S(6), 0, 0) };
                about.LinkClicked += (a, b) => Program.Open("https://github.com/ibnkabed/widgal-desktop");
                box.Controls.Add(about, 0, row++);
                f.Controls.Add(box);
                ShowSheet(f);
            }
        }

        // The iPhone widget's setup: the user's own free Cloudflare account keeps the feed, then Claude makes the widget.
        internal void ShowPhoneSetup()
        {
            using (var f = Sheet("iPhone widget", 440, 400))
            {
                var box = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(S(12)) };
                int row = 0;
                var steps = new Label { AutoSize = true, MaximumSize = new Size(S(410), 0), ForeColor = Theme.Fore, Text =
                    "1. Make a free account at cloudflare.com (no card needed).\n" +
                    "2. Create an API token from the template «Edit Cloudflare Workers» and paste it below. Widgal uses it once to make a tiny feed in your account, and never keeps it.\n" +
                    "3. Pick «iPhone 1-8» for the templates you want on the phone.\n" +
                    "4. Press «Copy text for Claude» and paste it into the Claude app on your iPhone (the free plan is enough): Claude makes the widget." };
                box.Controls.Add(steps, 0, row++);
                var linkRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(8), 0, 0) };
                linkRow.Controls.Add(Btn("Open Cloudflare tokens", (a, b) => Program.Open("https://dash.cloudflare.com/profile/api-tokens")));
                box.Controls.Add(linkRow, 0, row++);
                box.Controls.Add(Head("Cloudflare API token"), 0, row++);
                var token = new TextBox { Dock = DockStyle.Top, BackColor = Theme.Field, ForeColor = Theme.Fore, BorderStyle = BorderStyle.FixedSingle, UseSystemPasswordChar = true };
                box.Controls.Add(token, 0, row++);
                var line = new Label { AutoSize = true, MaximumSize = new Size(S(410), 0), ForeColor = Theme.Sub, Margin = new Padding(0, S(8), 0, 0), Text = PhoneFeed.Ready ? "Set up. Your feed: " + PhoneFeed.Url() : "Not set up yet" };
                var go = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(6), 0, 0) };
                Button make = null;
                make = Btn(PhoneFeed.Ready ? "Set up again" : "Set up", (a, b) =>
                {
                    string t = token.Text; token.Text = "";
                    make.Enabled = false; line.Text = "Setting up your feed…";
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        string err = PhoneFeed.Setup(t);
                        try { BeginInvoke((Action)(() => { make.Enabled = true; line.Text = err ?? "Done. Your feed: " + PhoneFeed.Url(); ShowPhone(); Program.Host.PhoneSoon(); })); } catch { }
                    });
                }, true);
                go.Controls.Add(make);
                go.Controls.Add(Btn("Copy text for Claude", (a, b) => { try { Clipboard.SetText(PhoneFeed.ClaudeText()); line.Text = "Copied. Paste it into the Claude app on your iPhone."; } catch { } }));
                box.Controls.Add(go, 0, row++);
                box.Controls.Add(line, 0, row++);
                f.Controls.Add(box);
                ShowSheet(f);
            }
        }

        void ShowLog()
        {
            using (var f = Sheet("Log", 430, 300))
            {
                string text = Store.ReadLog().Trim();
                var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Field, ForeColor = Theme.Fore, BorderStyle = BorderStyle.None, Text = text == "" ? "Nothing logged" : text };
                Dark(box, "DarkMode_Explorer");
                f.Controls.Add(box);
                f.Shown += (a, b) => { box.SelectionStart = box.TextLength; box.ScrollToCaret(); };
                f.ShowDialog(this);
            }
        }

        // «Tiles» and «Strip» take their size from their fields; leaving them gives back an ordinary size.
        void FitShape(bool left)
        {
            var t = Cur;
            bool calc = t.fields.Contains(Calc.Ref);
            var f = Painter.Fixed(t);
            if (!f.IsEmpty) { t.w = f.Width; t.h = f.Height; }
            else if (left && t.style != "free") { t.w = calc ? 260 : 300; t.h = calc ? 330 : t.style == "tiles" ? 290 : 190; }
            Program.Host.Refit(t);
        }

        Label Head(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Theme.Sub, Margin = new Padding(0, S(10), 0, S(4)) };
        }

        public MainWindow()
        {
            using (var g = CreateGraphics()) s = g.DpiX / 96f;
            Text = "Widgal"; BackColor = Theme.Back; ForeColor = Theme.Fore;
            Font = new Font("Segoe UI", 10f);
            Size = new Size(S(Wide), S(Tall)); MinimumSize = new Size(S(420), S(420));
            StartPosition = FormStartPosition.Manual;
            // A flyout beside the clock: no frame, not in the taskbar or Alt+Tab, hidden (kept) when it loses focus or on Escape.
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true;
            new FlyoutFocus(this, Hide);   // its own dialogs (settings, log, delete) do not count as leaving
            KeyDown += (a, b) => { var c = ActiveControl as ComboBox; if (b.KeyCode == Keys.Escape && (c == null || !c.DroppedDown)) Hide(); };
            try { Icon = Program.AppIcon; } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(S(10)) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            // The header: the name, and the icons every tool carries
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, S(6)) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Controls.Add(new Label { Text = "Widgal", AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = Theme.Fore, Margin = new Padding(0, S(2), 0, 0) }, 0, 0);
            var icons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            icons.Controls.Add(Icon_("\uE8EA", "iPhone widget", (a, b) => ShowPhoneSetup()));
            icons.Controls.Add(Icon_("\uE81C", "Log", (a, b) => ShowLog()));
            icons.Controls.Add(Icon_("\uE713", "Settings", (a, b) => ShowSettings()));
            header.Controls.Add(icons, 1, 0);
            root.Controls.Add(header, 0, 0);

            // The template in hand stays in view above every page
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Combo(list);
            list.Margin = new Padding(0, S(6), 0, 0); list.MaxDropDownItems = 12;
            list.SelectedIndexChanged += (a, b) => ShowTemplate();
            top.Controls.Add(list, 0, 0);
            top.Controls.Add(Btn("New template", (a, b) => AddTemplate()), 1, 0);
            top.Controls.Add(Btn("Delete", (a, b) => DeleteTemplate()), 2, 0);
            root.Controls.Add(top, 0, 1);

            var tabs = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(6), 0, S(6)) };
            root.Controls.Add(tabs, 0, 2);
            var pages = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            root.Controls.Add(pages, 0, 3);

            // What it shows
            var mid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            mid.RowStyles.Add(new RowStyle(SizeType.AutoSize)); mid.RowStyles.Add(new RowStyle(SizeType.AutoSize)); mid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var ask = Head("Choose what this template shows");
            ask.Margin = new Padding(0, 0, 0, S(4));
            mid.Controls.Add(ask, 0, 0);
            var note = new Label { Text = "Anyone in front of the PC sees the lock screen.", AutoSize = true, ForeColor = Theme.Sub, Margin = new Padding(0, 0, 0, S(6)) };
            mid.Controls.Add(note, 0, 1);
            tree.Dock = DockStyle.Fill; tree.CheckBoxes = true; tree.BackColor = Theme.Field; tree.ForeColor = Theme.Fore; tree.BorderStyle = BorderStyle.None;
            tree.ShowLines = false; tree.HideSelection = true;
            tree.AfterCheck += OnCheck;
            Dark(tree, "DarkMode_Explorer");
            mid.Controls.Add(tree, 0, 2);

            // Settings
            var right = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 16 };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 16; i++) right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            int row = 0;
            right.Controls.Add(Head("Name"), 0, row++);
            name.Dock = DockStyle.Top; name.BackColor = Theme.Field; name.ForeColor = Theme.Fore; name.BorderStyle = BorderStyle.FixedSingle;
            name.TextChanged += (a, b) => { if (!loading && Cur != null && name.Text.Trim() != "") { Cur.name = name.Text; Cur.nameSet = true; Cur.nameAuto = false; Changed(); RefreshList(); } };
            right.Controls.Add(name, 0, row++);
            right.Controls.Add(Head("Shape"), 0, row++);
            foreach (var c in new[] { new Choice { Id = "list", Name = "List" }, new Choice { Id = "big", Name = "Big number" }, new Choice { Id = "compact", Name = "Compact" }, new Choice { Id = "tiles", Name = "Tiles" }, new Choice { Id = "strip", Name = "Strip" }, new Choice { Id = "free", Name = "Free shape" } }) style.Items.Add(c);
            Combo(style);
            style.SelectedIndexChanged += (a, b) => { if (!loading && Cur != null) { bool left = Painter.IsFixed(Cur); Cur.style = ((Choice)style.SelectedItem).Id; FitShape(left); Changed(); } };
            right.Controls.Add(style, 0, row++);
            desktop.Text = "On the desktop"; desktop.AutoSize = true; desktop.Margin = new Padding(0, S(10), 0, 0);
            desktop.CheckedChanged += (a, b) => { if (!loading && Cur != null) { Cur.desktop = desktop.Checked; if (Cur.desktop) Program.Host.Place(Cur); Changed(); Program.Host.SyncCards(); RefreshList(); } };
            right.Controls.Add(desktop, 0, row++);
            taskbar.Text = "On the taskbar"; taskbar.AutoSize = true; taskbar.Margin = new Padding(0, S(6), 0, 0);
            taskbar.CheckedChanged += (a, b) => { barLeft.Enabled = barRight.Enabled = taskbar.Checked; if (!loading && Cur != null) { Cur.taskbar = taskbar.Checked; Changed(); } };
            var barRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false };
            barRow.Controls.Add(taskbar);
            barLeft = Btn("Left", (a, b) => { if (Cur != null && Cur.taskbar) Program.Host.MoveOnBar(Cur, -1); });
            barRight = Btn("Right", (a, b) => { if (Cur != null && Cur.taskbar) Program.Host.MoveOnBar(Cur, 1); });
            barRow.Controls.Add(barLeft); barRow.Controls.Add(barRight);
            right.Controls.Add(barRow, 0, row++);
            right.Controls.Add(Head("Lock screen widget"), 0, row++);
            Combo(slot);
            slot.SelectedIndexChanged += OnSlot;
            right.Controls.Add(slot, 0, row++);
            // The iPhone feed: up to eight templates go to the iPhone widget's feed.
            right.Controls.Add(Head("iPhone widget"), 0, row++);
            Combo(phone);
            phone.SelectedIndexChanged += OnPhone;
            tips.SetToolTip(phone, "Sends this template to your iPhone widget's feed");
            right.Controls.Add(phone, 0, row++);
            // Its look on the iPhone: the shape, the theme and the accent the widget understands.
            var lookRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(4), 0, 0), WrapContents = true };
            foreach (var p in new[] { new { C = phoneStyle, N = PhoneFeed.Styles, D = "Default shape", T = "The widget's shape on the iPhone" }, new { C = phoneTheme, N = PhoneFeed.Themes, D = "Default theme", T = "The widget's background" }, new { C = phoneAccent, N = PhoneFeed.Accents, D = "Default accent", T = "The widget's accent colour" } })
            {
                Combo(p.C);
                p.C.Dock = DockStyle.None; p.C.Width = S(128); p.C.Margin = new Padding(0, 0, S(4), S(2));
                p.C.Items.Add(new Choice { Id = "", Name = p.D });
                foreach (var n in p.N) p.C.Items.Add(new Choice { Id = n[0], Name = n[1] });
                tips.SetToolTip(p.C, p.T);
                p.C.SelectedIndexChanged += OnPhoneLook;
                lookRow.Controls.Add(p.C);
            }
            right.Controls.Add(lookRow, 0, row++);
            var phoneRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = true };
            phoneRow.Controls.Add(Btn("Set up…", (a, b) => ShowPhoneSetup()));
            phoneLine.AutoSize = true; phoneLine.ForeColor = Theme.Sub; phoneLine.Margin = new Padding(S(6), S(8), 0, 0);
            phoneRow.Controls.Add(phoneLine);
            right.Controls.Add(phoneRow, 0, row++);
            right.Controls.Add(Head("Order"), 0, row++);
            order.Dock = DockStyle.Top; order.Height = S(120); order.BackColor = Theme.Field; order.ForeColor = Theme.Fore; order.BorderStyle = BorderStyle.None; order.IntegralHeight = false;
            var ob = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            ob.Controls.Add(Btn("Up", (a, b) => MoveRow(-1)));
            ob.Controls.Add(Btn("Down", (a, b) => MoveRow(1)));
            right.Controls.Add(order, 0, row++);
            right.Controls.Add(ob, 0, row++);
            var setup = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0) };   // taller than the window: it scrolls
            setup.Controls.Add(right);
            Dark(setup, "DarkMode_Explorer");
            // The wheel over a closed picker moves the page, never the choice.
            foreach (var c in new[] { style, slot, phone, phoneStyle, phoneTheme, phoneAccent })
                c.MouseWheel += (a, b) =>
                {
                    if (((ComboBox)a).DroppedDown) return;
                    ((HandledMouseEventArgs)b).Handled = true;
                    setup.AutoScrollPosition = new Point(0, -setup.AutoScrollPosition.Y - b.Delta);
                };

            // Preview
            preview.Dock = DockStyle.Fill; preview.BackColor = Theme.Back;
            preview.Paint += (a, b) =>
            {
                if (Cur == null) return;
                int w = Math.Min(preview.Width, S(Cur.w)), h = Math.Min(preview.Height, S(Cur.h));
                Painter.Paint(b.Graphics, new Rectangle((preview.Width - w) / 2, 0, w, h), Cur, s);
            };

            var shown = new Control[] { mid, setup, preview };
            var heads = new[] { "Data", "Setup", "Preview" };
            var buttons = new Button[shown.Length];
            Action<int> open = at =>
            {
                for (int i = 0; i < shown.Length; i++)
                {
                    shown[i].Visible = i == at;
                    buttons[i].BackColor = i == at ? Theme.Accent : Theme.Field;
                    buttons[i].ForeColor = i == at ? Color.Black : Theme.Fore;
                }
            };
            for (int i = 0; i < shown.Length; i++)
            {
                int at = i;
                buttons[i] = Btn(heads[i], (a, b) => open(at));
                tabs.Controls.Add(buttons[i]);
                pages.Controls.Add(shown[i]);
            }
            open(0);

            var foot = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(6), 0, 0) };
            foot.Controls.Add(Btn("Read now", (a, b) => Program.Host.Collect(true)));
            status.AutoSize = true; status.ForeColor = Theme.Sub; status.Margin = new Padding(S(6), S(10), 0, 0);
            foot.Controls.Add(status);
            root.Controls.Add(foot, 0, 4);

            Reload();
        }

        // Opens above the point the icon was clicked at, or above the clock, and always whole on the screen.
        public void PlaceAboveClock(Point? at)
        {
            var edge = Screen.PrimaryScreen.WorkingArea;
            var p = at ?? new Point(edge.Right, edge.Bottom);
            var wa = Screen.FromPoint(p).WorkingArea;
            int w = Math.Min(S(Wide), wa.Width - S(16)), h = Math.Min(S(Tall), wa.Height - S(20));
            int x = Math.Max(wa.Left + S(8), Math.Min(p.X - w / 2, wa.Right - w - S(8)));
            Bounds = new Rectangle(x, wa.Bottom - h - S(10), w, h);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string list);
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.ExStyle |= 0x80; return cp; } // drop shadow, tool window
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; // rounded corners, like the other flyouts
            try { DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { }
        }

        // A picker loses a choice made before its handle exists, so the template is chosen again once the window shows.
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (list.Items.Count == 0) return;
            int at = Math.Max(0, list.SelectedIndex);
            list.SelectedIndex = -1;
            list.SelectedIndex = at;
        }

        // Windows redraws a control's parts from its theme, and a right-to-left change makes a new handle,
        // so the dark theme is set each time one is created.
        static void Dark(Control c, string theme)
        {
            c.HandleCreated += (a, b) => { try { SetWindowTheme(c.Handle, theme, null); } catch { } };
        }

        void Combo(ComboBox c)
        {
            c.DropDownStyle = ComboBoxStyle.DropDownList; c.FlatStyle = FlatStyle.Standard; c.BackColor = Theme.Field; c.ForeColor = Theme.Fore; c.Dock = DockStyle.Top;
            Dark(c, "DarkMode_CFD");
        }

        // After a reading only values change, so the lists stay as they are and only their lines and the preview
        // follow: rebuilding them under the mouse would make them vanish and reappear.
        public void DataChanged()
        {
            var apps = Store.Apps.Select(a => a.Key).ToList();
            bool same = !loading && tree.Nodes.Count == apps.Count && list.Items.Count == Store.Layout.templates.Count
                && apps.Select((a, i) => tree.Nodes[i].Name == a
                    && tree.Nodes[i].Nodes.Cast<TreeNode>().Select(c => c.Name).SequenceEqual(Store.Fields.Values.Where(x => x.App == a).Select(x => x.Ref))).All(x => x);
            if (!same) { Reload(); return; }
            foreach (TreeNode n in tree.Nodes)
                foreach (TreeNode c in n.Nodes)
                {
                    Field f;
                    if (Store.Fields.TryGetValue(c.Name, out f)) { c.Tag = f; if (c.Text != Line(f)) c.Text = Line(f); }
                }
            status.Text = "Read at " + DateTime.Now.ToString("HH:mm:ss");
            preview.Invalidate();
        }

        public void Reload()
        {
            var keep = Cur;
            loading = true;
            list.Items.Clear();
            foreach (var t in Store.Layout.templates) list.Items.Add(new TemplateItem { T = t });
            allLock.Clear();
            allLock.Add(new Slot { Id = "", Name = "Not shown" });
            for (int i = 1; i <= 3; i++) allLock.Add(new Slot { Id = "custom" + i, Name = "Widgal " + i });
            allPhone.Clear();
            allPhone.Add(new Slot { Id = "", Name = "Not sent" });
            for (int i = 1; i <= PhoneFeed.Slots.Length; i++) allPhone.Add(new Slot { Id = PhoneFeed.Slots[i - 1], Name = "iPhone " + i });
            FillSlots(slot, allLock, Cur, x => x.lockSlot);
            FillSlots(phone, allPhone, Cur, x => x.iphoneSlot);
            tree.Nodes.Clear();
            foreach (var a in Store.Apps)
            {
                var n = tree.Nodes.Add(a.Key, a.Value);
                foreach (var f in Store.Fields.Values.Where(x => x.App == a.Key))
                {
                    var c = n.Nodes.Add(f.Ref, Line(f));
                    c.Tag = f;
                }
            }
            loading = false;
            int idx = keep == null ? 0 : Store.Layout.templates.IndexOf(keep);
            if (list.Items.Count > 0) list.SelectedIndex = Math.Max(0, idx);
            status.Text = "Read at " + DateTime.Now.ToString("HH:mm:ss");
            ShowPhone();
            preview.Invalidate();
        }

        // The last upload of the iPhone feed and its result, from its state file.
        public void ShowPhone() { phoneLine.Text = PhoneFeed.StatusLine(); }

        void OnPhoneLook(object sender, EventArgs e)
        {
            if (loading || Cur == null) return;
            Func<ComboBox, string> id = c => c.SelectedItem is Choice ? ((Choice)c.SelectedItem).Id : "";
            Cur.iphoneStyle = id(phoneStyle); Cur.iphoneTheme = id(phoneTheme); Cur.iphoneAccent = id(phoneAccent);
            Changed();
            Program.Host.PhoneSoon();
        }

        void ShowPhoneLook()
        {
            var t = Cur;
            Action<ComboBox, string> pick = (c, v) => c.SelectedIndex = Math.Max(0, c.Items.Cast<Choice>().ToList().FindIndex(x => x.Id == (v ?? "")));
            pick(phoneStyle, t == null ? "" : t.iphoneStyle); pick(phoneTheme, t == null ? "" : t.iphoneTheme); pick(phoneAccent, t == null ? "" : t.iphoneAccent);
            phoneStyle.Enabled = phoneTheme.Enabled = phoneAccent.Enabled = PhoneFeed.Shown(t);
        }

        // A place held by another template is not offered: iPhone 3 held by one template is gone from the list of every
        // other template until it is deleted or gives it up; the same for the lock screen's widgets.
        readonly List<Slot> allLock = new List<Slot>(), allPhone = new List<Slot>();
        static void FillSlots(ComboBox box, List<Slot> all, Template cur, Func<Template, string> held)
        {
            var taken = new HashSet<string>(Store.Layout.templates.Where(t => t != cur).Select(held).Where(x => !string.IsNullOrEmpty(x)));
            box.Items.Clear();
            foreach (var s in all) if (s.Id == "" || !taken.Contains(s.Id)) box.Items.Add(s);
            box.SelectedIndex = Math.Max(0, box.Items.Cast<Slot>().ToList().FindIndex(x => x.Id == (cur == null ? "" : held(cur) ?? "")));
        }

        void OnPhone(object sender, EventArgs e)
        {
            if (loading || Cur == null) return;
            var id = ((Slot)phone.SelectedItem).Id;
            // One iPhone template per place, like the lock screen's widgets.
            if (id != "") foreach (var t in Store.Layout.templates) if (t != Cur && t.iphoneSlot == id) t.iphoneSlot = "";
            Cur.iphoneSlot = id;
            bool was = loading; loading = true; ShowPhoneLook(); loading = was;
            Changed();
            Program.Host.PhoneSoon();
        }

        public void SelectTemplate(Template t)
        {
            int i = Store.Layout.templates.IndexOf(t);
            if (i >= 0) list.SelectedIndex = i;
        }

        static string Line(Field f) { return f.Label + ":  " + (f.Value ?? "").Split('\n')[0]; }

        // Device status changes between gatherings, so its lines follow the sample as the preview does.
        public void RefreshPreview()
        {
            preview.Invalidate();
            foreach (var app in new[] { Weather.App, Drives.App })
            {
                var n = tree.Nodes[app];
                if (n != null)
                    foreach (TreeNode c in n.Nodes)
                    {
                        Field f;
                        if (Store.Fields.TryGetValue(c.Name, out f) && c.Text != Line(f)) c.Text = Line(f);
                    }
            }
            var node = tree.Nodes[Device.App];
            if (node == null) return;
            // A Bluetooth device paired after the window opened gets its line here.
            foreach (var f in Store.Fields.Values.Where(x => x.App == Device.App && !node.Nodes.ContainsKey(x.Ref)).ToList())
            {
                bool was = loading;
                loading = true;
                var c = node.Nodes.Add(f.Ref, Line(f));
                c.Tag = f;
                c.Checked = Cur != null && Cur.fields.Contains(f.Ref);
                loading = was;
            }
            foreach (TreeNode c in node.Nodes)
            {
                var f = Store.Fields.Values.FirstOrDefault(x => x.Ref == c.Name);
                if (f != null && c.Text != Line(f)) c.Text = Line(f);
            }
        }

        void RefreshList()
        {
            int i = list.SelectedIndex;
            loading = true;
            if (i >= 0) { list.Items[i] = list.Items[i]; list.SelectedIndex = i; }
            loading = false;
        }

        void ShowTemplate()
        {
            if (loading || Cur == null) return;
            bool renamed = false;
            foreach (var x in Store.Layout.templates.ToList()) renamed |= Store.AutoName(x);
            if (renamed) { Changed(); RefreshList(); }
            loading = true;
            var t = Cur;
            name.Text = t.name;
            style.SelectedIndex = Math.Max(0, new[] { "list", "big", "compact", "tiles", "strip", "free" }.ToList().IndexOf(t.style));
            desktop.Checked = t.desktop;
            taskbar.Checked = t.taskbar;
            FillSlots(slot, allLock, t, x => x.lockSlot);
            FillSlots(phone, allPhone, t, x => x.iphoneSlot);
            ShowPhoneLook();
            foreach (TreeNode n in tree.Nodes)
            {
                bool any = false;
                foreach (TreeNode c in n.Nodes) { c.Checked = t.fields.Contains(c.Name); any |= c.Checked; }
                if (any) n.Expand(); else n.Collapse();
            }
            FillOrder();
            loading = false;
            preview.Invalidate();
        }

        void FillOrder()
        {
            order.Items.Clear();
            foreach (var f in Store.Rows(Cur)) order.Items.Add(f.AppName + ": " + f.Label);
        }

        void OnCheck(object sender, TreeViewEventArgs e)
        {
            if (loading || Cur == null || e.Node.Tag == null || e.Action == TreeViewAction.Unknown) return;
            var r = e.Node.Name;
            if (e.Node.Checked && !Cur.fields.Contains(r)) Cur.fields.Add(r);
            if (!e.Node.Checked) Cur.fields.Remove(r);
            FillOrder();
            if (Painter.IsFixed(Cur)) FitShape(false);
            if (Store.AutoName(Cur)) { loading = true; name.Text = Cur.name; loading = false; RefreshList(); }
            Changed();
        }

        void OnSlot(object sender, EventArgs e)
        {
            if (loading || Cur == null) return;
            var id = ((Slot)slot.SelectedItem).Id;
            // One widget shows one template, so taking a slot frees it from the template that held it.
            if (id != "") foreach (var t in Store.Layout.templates) if (t != Cur && t.lockSlot == id) t.lockSlot = "";
            Cur.lockSlot = id;
            Changed();
            int keep = list.SelectedIndex;
            Reload();
            list.SelectedIndex = keep;
        }

        void MoveRow(int by)
        {
            int i = order.SelectedIndex, j = i + by;
            var rows = Store.Rows(Cur).Select(f => f.Ref).ToList();
            if (i < 0 || j < 0 || j >= rows.Count) return;
            var tmp = rows[i]; rows[i] = rows[j]; rows[j] = tmp;
            Cur.fields = rows;
            FillOrder();
            order.SelectedIndex = j;
            Changed();
        }

        void AddTemplate()
        {
            var t = new Template { id = "t" + DateTime.Now.Ticks, name = "New template" };
            Store.Layout.templates.Add(t);
            Store.SaveLayout();
            Reload();
            SelectTemplate(t);
        }

        void DeleteTemplate()
        {
            var t = Cur;
            if (t == null) return;
            if (MessageBox.Show(this, "Delete the template «" + t.name + "»?", "Widgal", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Store.Layout.templates.Remove(t);
            Store.SaveLayout();
            Program.Host.SyncCards();
            Reload();
        }

        void Changed()
        {
            Store.SaveLayout();
            Program.Host.Repaint();
            preview.Invalidate();
        }
    }
}
