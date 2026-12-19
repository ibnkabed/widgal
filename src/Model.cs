// Widgal: pick what your PC shows in templates on the desktop, the taskbar, the lock screen and your iPhone.
// Copyright (c) 2026 IbnKabed. Licensed under GPL-3.0 (see LICENSE).
// Built with the C# compiler that ships with Windows (.NET Framework 4): nothing to install.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Widgal
{
    class Field
    {
        public string App, AppName, Id, Label, Value, Detail, Level;
        public string Ref { get { return App + "/" + Id; } }
    }

    class Template
    {
        public string id, name, style = "list", lockSlot = "";
        // The name follows the apps of its fields until the user types one: nameAuto marks a name Widgal gave.
        public bool nameAuto, nameSet;
        // The iPhone widget's look, only from the names the widget understands (PhoneFeed.Styles, Themes, Accents).
        public string iphoneStyle = "", iphoneTheme = "", iphoneAccent = "";
        public string iphoneSlot = ""; // t1..t8: sent to the iPhone feed; empty when not sent
        public List<string> fields = new List<string>();
        public bool desktop, taskbar;
        public int x = -1, y = -1, w = 300, h = 190;
        public int barX = -1;   // its place in the taskbar, in the taskbar's pixels; -1 until first placed
        public int barTray = -1; // docked beside the tray icons; -1 when free
    }

    class Layout
    {
        public List<Template> templates = new List<Template>();
        public int refreshMinutes = 5;
        public bool made;          // the starting templates were made once; one the user deletes stays deleted
        public string weatherCity = ""; // empty: Windows location; else a city the user typed
        public bool fahrenheit;
        public bool startWithWindows = true;
        public bool dailySpeedtest = true; // one Speedtest a day, once the user has the CLI
    }
}
