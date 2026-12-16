// Extras: macOS-style hot corners and Ctrl+1..9 to jump straight to a desktop.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

/// Push the cursor into a screen corner to trigger an action.
class HotCorners
{
    public enum Corner { None = -1, TopLeft = 0, TopRight = 1, BottomLeft = 2, BottomRight = 3 }
    public enum Action { None, TaskView, ShowDesktop, StartMenu, NotificationCenter, QuickSettings, Widgets, LockScreen, ScreenOff }

    static readonly string[] CornerNames = { "Top left", "Top right", "Bottom left", "Bottom right" };
    static readonly string[] ActionNames = { "Nothing", "Task View", "Show desktop", "Start menu", "Notification center", "Quick settings", "Widgets", "Lock screen", "Turn off display" };
    const string RegKey = @"Software\Glide";
    const int RearmPx = 25;    // move this far out of the corner before it can fire again

    // Sensitivity levels: how long the cursor must rest in the corner, and how close to the
    // very corner counts as "in" it. Bigger area + shorter wait = less effort to trigger.
    static readonly string[] SensNames = { "Highest", "High", "Default", "Low" };
    static readonly int[] SensDwellMs = { 1, 20, 40, 150 };
    static readonly int[] SensZonePx = { 12, 9, 6, 3 };
    const int DefaultSens = 2;

    readonly Action[] actions = { Action.TaskView, Action.None, Action.None, Action.None };
    readonly MenuItem[][] items = new MenuItem[4][];
    readonly MenuItem[] sensItems = new MenuItem[SensNames.Length];
    readonly Timer dwell = new Timer();
    int sens = DefaultSens;
    int zonePx, dwellMs;
    Corner pending = Corner.None;
    Corner spent = Corner.None;   // corner that already fired, waiting for the cursor to leave
    Native.POINT spentAt;

    public HotCorners()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RegKey))
            if (k != null)
                for (int i = 0; i < 4; i++)
                    actions[i] = (Action)(int)k.GetValue("HotCorner" + i, (int)actions[i]);
        using (var k = Registry.CurrentUser.OpenSubKey(RegKey))
            if (k != null) sens = Math.Max(0, Math.Min(SensNames.Length - 1, (int)k.GetValue("HotCornerSensitivity", DefaultSens)));
        ApplySensitivity();
        dwell.Tick += delegate { dwell.Stop(); Fire(); };
    }

    public MenuItem BuildMenu()
    {
        var corners = new MenuItem[4];
        for (int c = 0; c < 4; c++)
        {
            items[c] = new MenuItem[ActionNames.Length];
            for (int a = 0; a < ActionNames.Length; a++)
            {
                int cc = c, aa = a;
                items[c][a] = new MenuItem(ActionNames[a], delegate { actions[cc] = (Action)aa; Save(); Refresh(); }) { RadioCheck = true };
            }
            corners[c] = new MenuItem(CornerNames[c], items[c]);
        }
        for (int i = 0; i < SensNames.Length; i++)
        {
            int ii = i;
            sensItems[i] = new MenuItem(SensNames[i], delegate { sens = ii; ApplySensitivity(); Save(); Refresh(); }) { RadioCheck = true };
        }
        var all = new List<MenuItem>(corners);
        all.Add(new MenuItem("-"));
        all.Add(new MenuItem("Sensitivity", sensItems));
        Refresh();
        return new MenuItem("Hot corners", all.ToArray());
    }

    void ApplySensitivity()
    {
        // Only plain fields here: the menu runs on the UI thread, the timer on the input thread.
        dwellMs = SensDwellMs[sens];
        zonePx = SensZonePx[sens];
    }

    void Refresh()
    {
        for (int c = 0; c < 4; c++)
            if (items[c] != null)
                for (int a = 0; a < items[c].Length; a++) items[c][a].Checked = (int)actions[c] == a;
        for (int i = 0; i < sensItems.Length; i++)
            if (sensItems[i] != null) sensItems[i].Checked = sens == i;
    }

    void Save()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RegKey))
        {
            for (int i = 0; i < 4; i++) k.SetValue("HotCorner" + i, (int)actions[i], RegistryValueKind.DWord);
            k.SetValue("HotCornerSensitivity", sens, RegistryValueKind.DWord);
        }
    }

    /// Called from the mouse hook for every move while no gesture is active. Must stay cheap.
    public void OnMouseMove(Native.POINT pt)
    {
        if (spent != Corner.None)
        {
            if (Math.Abs(pt.X - spentAt.X) < RearmPx && Math.Abs(pt.Y - spentAt.Y) < RearmPx) return;
            spent = Corner.None;
        }
        Corner c = CornerAt(pt);
        if (c == pending) return;
        pending = c;
        dwell.Stop();
        if (c != Corner.None && actions[(int)c] != Action.None)
        {
            dwell.Interval = dwellMs;
            dwell.Start();
        }
    }

    void Fire()
    {
        Native.POINT pt;
        Native.GetCursorPos(out pt);
        Corner c = CornerAt(pt);
        if (c == Corner.None || c != pending) return;
        pending = Corner.None;
        // Not while dragging (window snapping uses corners too) or while a full-screen app/game is in front.
        if (Native.GetAsyncKeyState(0x01) < 0 || Native.GetAsyncKeyState(0x02) < 0) return;
        if (ForegroundIsFullscreen()) return;
        spent = c;
        spentAt = pt;
        Run(actions[(int)c]);
    }

    static void Run(Action a)
    {
        switch (a)
        {
            case Action.TaskView: GlideApp.SendCombo(Native.VK_LWIN, Native.VK_TAB); break;
            case Action.ShowDesktop: GlideApp.SendCombo(Native.VK_LWIN, Native.VK_D); break;
            case Action.StartMenu: GlideApp.SendCombo(Native.VK_LWIN); break;
            case Action.NotificationCenter: GlideApp.SendCombo(Native.VK_LWIN, 0x4E /* N */); break;
            case Action.QuickSettings: GlideApp.SendCombo(Native.VK_LWIN, 0x41 /* A */); break;
            case Action.Widgets: GlideApp.SendCombo(Native.VK_LWIN, 0x57 /* W */); break;
            case Action.LockScreen: Native.LockWorkStation(); break;
            case Action.ScreenOff: Native.PostMessage((IntPtr)0xFFFF, 0x0112 /* WM_SYSCOMMAND */, (IntPtr)0xF170 /* SC_MONITORPOWER */, (IntPtr)2); break;
        }
    }

    /// Which outer corner of a monitor the point is in. Corners where two monitors meet don't count,
    /// since the cursor passes through those when moving between screens.
    Corner CornerAt(Native.POINT pt)
    {
        IntPtr mon = Native.MonitorFromPoint(pt, 2 /* NEAREST */);
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
        if (!Native.GetMonitorInfo(mon, ref mi)) return Corner.None;
        var r = mi.rcMonitor;
        bool left = pt.X < r.Left + zonePx, right = pt.X >= r.Right - zonePx;
        bool top = pt.Y < r.Top + zonePx, bottom = pt.Y >= r.Bottom - zonePx;
        if (!(left || right) || !(top || bottom)) return Corner.None;

        var outX = new Native.POINT { X = left ? r.Left - 2 : r.Right + 1, Y = top ? r.Top : r.Bottom - 1 };
        var outY = new Native.POINT { X = left ? r.Left : r.Right - 1, Y = top ? r.Top - 2 : r.Bottom + 1 };
        if (Native.MonitorFromPoint(outX, 0) != IntPtr.Zero || Native.MonitorFromPoint(outY, 0) != IntPtr.Zero) return Corner.None;

        return top ? (left ? Corner.TopLeft : Corner.TopRight) : (left ? Corner.BottomLeft : Corner.BottomRight);
    }

    static bool ForegroundIsFullscreen()
    {
        IntPtr fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        var cls = new StringBuilder(64);
        Native.GetClassName(fg, cls, cls.Capacity);
        string c = cls.ToString();
        if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
        // Windows' own full-screen views (Task View, etc.) belong to Explorer. Letting the corner
        // fire there is what makes it a toggle: the same corner closes Task View again.
        uint pid;
        Native2.GetWindowThreadProcessId(fg, out pid);
        try { if (System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return false; }
        catch { }
        Native.RECT wr;
        if (!Native.GetWindowRect(fg, out wr)) return false;
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(fg, 2), ref mi)) return false;
        var m = mi.rcMonitor;
        return wr.Left <= m.Left && wr.Top <= m.Top && wr.Right >= m.Right && wr.Bottom >= m.Bottom;
    }
}

/// Ctrl+1..9 (or Ctrl+Shift+1..9) jumps straight to desktop N. Numbers with no desktop pass
/// through to the app, so e.g. Ctrl+9 still works in a browser if you have fewer desktops.
class DesktopJump : IDisposable
{
    public enum Mode { Off = 0, Ctrl = 1, CtrlShift = 2 }
    const string RegKey = @"Software\Glide";

    readonly VirtualDesktops vd = new VirtualDesktops();
    readonly Native.LowLevelKeyboardProc proc;
    IntPtr hook;
    readonly Control invoker;
    readonly HashSet<uint> swallowed = new HashSet<uint>(); // number keys whose key-up we must eat too
    readonly MenuItem[] items = new MenuItem[3];
    Mode mode = Mode.Ctrl;
    public bool Instant; // switch without the slide animation

    public DesktopJump(Control invoker)
    {
        this.invoker = invoker;
        using (var k = Registry.CurrentUser.OpenSubKey(RegKey))
            if (k != null) mode = (Mode)(int)k.GetValue("DesktopJump", (int)Mode.Ctrl);
        proc = Callback;
    }

    /// Called on the input thread, so key presses never wait for the UI thread.
    public void InstallHook()
    {
        hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
    }

    public void RemoveHook()
    {
        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }

    public MenuItem BuildMenu()
    {
        string[] names = { "Off", "Ctrl + 1-9", "Ctrl + Shift + 1-9" };
        for (int i = 0; i < 3; i++)
        {
            int ii = i;
            items[i] = new MenuItem(names[i], delegate
            {
                mode = (Mode)ii;
                using (var k = Registry.CurrentUser.CreateSubKey(RegKey)) k.SetValue("DesktopJump", ii, RegistryValueKind.DWord);
                Refresh();
            }) { RadioCheck = true };
        }
        Refresh();
        return new MenuItem("Jump to desktop", items);
    }

    void Refresh() { for (int i = 0; i < 3; i++) items[i].Checked = (int)mode == i; }

    public void Dispose()
    {
        RemoveHook();
        vd.Reset();
    }

    IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
            int msg = wParam.ToInt32();
            bool down = msg == 0x0100 || msg == 0x0104;   // WM_KEYDOWN / WM_SYSKEYDOWN
            bool up = msg == 0x0101 || msg == 0x0105;     // WM_KEYUP / WM_SYSKEYUP
            if (k.vkCode >= 0x31 && k.vkCode <= 0x39 && (k.flags & 0x10 /* injected */) == 0)
            {
                if (up && swallowed.Remove(k.vkCode)) return (IntPtr)1;
                if (down && swallowed.Contains(k.vkCode)) return (IntPtr)1; // auto-repeat
                if (down && ModifiersMatch())
                {
                    int n = (int)k.vkCode - 0x30;
                    if (n <= VirtualDesktops.Order().Count)
                    {
                        swallowed.Add(k.vkCode);
                        invoker.BeginInvoke((System.Action)(() => Jump(n)));
                        return (IntPtr)1;
                    }
                }
            }
        }
        return Native.CallNextHookEx(hook, nCode, wParam, lParam);
    }

    bool ModifiersMatch()
    {
        if (mode == Mode.Off) return false;
        bool ctrl = Native.GetAsyncKeyState(0x11) < 0;
        bool shift = Native.GetAsyncKeyState(0x10) < 0;
        bool alt = Native.GetAsyncKeyState(0x12) < 0;   // also excludes AltGr (= Ctrl+Alt), so @ { [ ] still type
        bool win = Native.GetAsyncKeyState(0x5B) < 0 || Native.GetAsyncKeyState(0x5C) < 0;
        if (!ctrl || alt || win) return false;
        return mode == Mode.CtrlShift ? shift : !shift;
    }

    void Jump(int n)
    {
        var order = VirtualDesktops.Order();
        if (n > order.Count || !vd.Ensure()) return;
        Guid target = order[n - 1];
        if (vd.CurrentId() == target) return;
        if (Instant || !vd.SwitchAnimated(target)) vd.Switch(target);
    }
}
