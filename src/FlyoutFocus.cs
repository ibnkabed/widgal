// Hides a small window beside the clock when the user goes to another one. Deactivate alone is not enough: it also comes for a
// moment while the window opens, which closed it as soon as it appeared, and never to a window Windows did not give the focus.
// While the window is shown the active window is looked at four times a second. In the first second the focus is asked for
// again (a mouse press ends that second); after it, two looks in a row outside the window and its dialogs hide it.
sealed class FlyoutFocus
{
    readonly System.Windows.Forms.Form form;
    readonly System.Action hide;
    readonly System.Func<bool> keep;
    readonly System.Action<string> log;
    readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 250 };
    bool owned;
    int looks, outside;
    System.IntPtr front;
    System.DateTime left;

    // The click on the tray icon may itself have hidden the window: that same click must not show it again.
    public bool JustHid { get { return (System.DateTime.UtcNow - left).TotalMilliseconds < 400; } }

    // hide: how this tool hides its window. keep: true while something of its own must keep it open. log: gets one line for each
    // hiding, with the name of the program that took the focus (never a window's title).
    public FlyoutFocus(System.Windows.Forms.Form form, System.Action hide, System.Func<bool> keep = null, System.Action<string> log = null)
    {
        this.form = form; this.hide = hide; this.keep = keep; this.log = log;
        watch.Tick += (s, e) => Look();
        form.VisibleChanged += (s, e) => { if (form.Visible) Opened(); else watch.Stop(); };
        form.Disposed += (s, e) => watch.Dispose();
    }

    void Opened()
    {
        owned = false; looks = outside = 0; front = System.IntPtr.Zero;
        GetAsyncKeyState(1); GetAsyncKeyState(2);   // forgets the presses before this moment
        watch.Stop(); watch.Start();
        form.BeginInvoke((System.Action)(() => { if (form.Visible && !Inside(GetForegroundWindow())) Take(); }));
    }

    bool Inside(System.IntPtr h) { return h == form.Handle || GetAncestor(h, 3) == form.Handle; }   // GA_ROOTOWNER: its own dialogs too

    void Look()
    {
        if (!form.Visible) { watch.Stop(); return; }
        var fg = GetForegroundWindow();
        if (fg == System.IntPtr.Zero) return;
        looks++;
        if (looks <= 4 && ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 1) != 0) looks = 5;
        if (Inside(fg)) { if (!owned && fg == form.Handle) Keyboard(); owned = true; outside = 0; return; }
        if (keep != null && keep()) { outside = 0; return; }
        if (looks <= 4) { Take(); front = GetForegroundWindow(); return; }
        if (!owned && fg == front) return;
        if (++outside < 2) return;
        if (log != null) log("window hidden: the focus went to " + ProgramOf(fg));
        left = System.DateTime.UtcNow;
        hide();
    }

    // Windows may refuse the focus to a window shown by a second launch: only then it joins the active window's input for the call.
    void Take()
    {
        var h = form.Handle;
        BringWindowToTop(h); SetForegroundWindow(h);
        if (GetForegroundWindow() != h)
        {
            uint fg = GetWindowThreadProcessId(GetForegroundWindow(), System.IntPtr.Zero), me = GetCurrentThreadId();
            bool joined = fg != 0 && fg != me && AttachThreadInput(me, fg, true);
            BringWindowToTop(h); SetForegroundWindow(h);
            if (joined) AttachThreadInput(me, fg, false);
        }
        Keyboard();
    }

    // Leaving the other window's input takes the keyboard from every control here, so Escape and typing did nothing until a click.
    void Keyboard()
    {
        if (GetForegroundWindow() != form.Handle || GetFocus() != System.IntPtr.Zero) return;
        var c = form.ActiveControl;
        SetFocus(c != null && c.CanFocus ? c.Handle : form.Handle);
    }

    static string ProgramOf(System.IntPtr h)
    {
        int pid;
        GetWindowThreadProcessId(h, out pid);
        try { using (var p = System.Diagnostics.Process.GetProcessById(pid)) return p.ProcessName; }
        catch (System.ArgumentException) { return "a program that has ended"; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern System.IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(System.IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern System.IntPtr GetFocus();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern System.IntPtr SetFocus(System.IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool BringWindowToTop(System.IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern System.IntPtr GetAncestor(System.IntPtr h, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(System.IntPtr h, System.IntPtr pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(System.IntPtr h, out int pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
