// Glide - macOS-style desktop workflow for Windows.
//
// Mouse gestures (hold the middle button and drag, like Mac Mouse Fix's trackpad swipes):
//   Drag left / right  -> switch one desktop (fires while you drag; release to switch again)
//   Drag up            -> Task View (Win+Tab)
//   Drag down          -> Show desktop (Win+D)  [configurable]
//   Click (no drag)    -> a normal middle click is passed through
// Spaces (Spaces.cs): maximized windows get their own desktop, like full-screen apps on macOS.
// Extras (Extras.cs): hot corners, and Ctrl+1..9 to jump to a desktop.
//
// Build: run build.cmd (uses the C# compiler that ships with Windows, nothing to install).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// Load the Windows DLLs we call only from System32, never from the folder Glide.exe sits in
// (which may be Downloads), so a stray DLL with the same name can't be picked up.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

static class Program
{
    [STAThread]
    static void Main()
    {
        Native.SetDllDirectory(""); // also take the current directory out of the DLL search order

        // Must be per-monitor DPI aware, otherwise GetCursorPos and the hook's coordinates
        // disagree on scaled displays and we'd see phantom movement.
        try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch { try { Native.SetProcessDPIAware(); } catch { } }


        bool created;
        using (var mutex = new Mutex(true, "Glide_SingleInstance_Mutex", out created))
        {
            if (!created) return;
            Application.EnableVisualStyles();
            Application.Run(new GlideApp());
        }
    }
}

class GlideApp : ApplicationContext
{
    static readonly IntPtr Marker = new IntPtr(0x53574950); // tags our own injected input ("SWIP")
    const string RegKey = @"Software\Glide";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // Settings
    bool enabled = true;
    bool invert = false;
    int threshold = 80;        // px of mouse travel per desktop switch
    bool downShowsDesktop = true;
    bool maximizedSpaces = true; // maximized windows get their own desktop
    bool instantSwitch = false;  // skip Windows' slide animation when switching desktops
    readonly VirtualDesktops vd = new VirtualDesktops(); // UI thread only
    SpaceManager spaces;
    HotCorners hotCorners;
    DesktopJump jump;
    readonly Exclusions exclusions = new Exclusions();

    // Gesture state
    enum Axis { None, Horizontal, Vertical }
    bool pressed;
    bool gestureFired;
    Axis axis;
    int accX, accY;
    Native.POINT anchor;
    const int AxisDeadzone = 10;

    readonly Native.LowLevelMouseProc hookProc; // keep a reference so the GC doesn't collect it
    IntPtr hook = IntPtr.Zero;
    readonly Control invoker;        // UI thread: menus, tray, desktop management
    Control inputInvoker;            // input thread: mouse/keyboard hooks and the keys we send
    Thread inputThread;
    readonly NotifyIcon tray;
    Icon iconOn, iconOff;
    MenuItem miEnabled, miInvert, miDown, miStartup, miSpaces, miInstant, miFullscreen, miTaskbarAll;
    MenuItem[] miSens;

    public GlideApp()
    {
        LoadSettings();

        invoker = new Control();
        invoker.CreateControl();
        var h = invoker.Handle; // force handle creation for BeginInvoke

        int iconSize = SystemInformation.SmallIconSize.Width;
        iconOn = GlideIcon.CreateTrayIcon(iconSize, true);
        iconOff = GlideIcon.CreateTrayIcon(iconSize, false);

        miEnabled = new MenuItem("Enabled", delegate { enabled = !enabled; SaveSettings(); RefreshUi(); });
        miInvert = new MenuItem("Invert swipe direction", delegate { invert = !invert; SaveSettings(); RefreshUi(); });
        miDown = new MenuItem("Drag down shows desktop", delegate { downShowsDesktop = !downShowsDesktop; SaveSettings(); RefreshUi(); });
        miSens = new[]
        {
            new MenuItem("Short (40 px)", delegate { threshold = 40; SaveSettings(); RefreshUi(); }),
            new MenuItem("Medium (80 px)", delegate { threshold = 80; SaveSettings(); RefreshUi(); }),
            new MenuItem("Long (140 px)", delegate { threshold = 140; SaveSettings(); RefreshUi(); }),
        };
        foreach (var m in miSens) m.RadioCheck = true;
        miSpaces = new MenuItem("Maximized windows get their own desktop", delegate { maximizedSpaces = !maximizedSpaces; spaces.Enabled = maximizedSpaces; SaveSettings(); RefreshUi(); });
        miStartup = new MenuItem("Start with Windows", delegate { SetStartup(!IsStartup()); RefreshUi(); });
        miTaskbarAll = new MenuItem("Taskbar shows apps from all desktops", delegate { SetTaskbarShowsAll(!TaskbarShowsAll()); RefreshUi(); });

        miFullscreen = new MenuItem("Pause in full-screen games and videos", delegate { exclusions.SetPauseInFullscreen(!exclusions.PauseInFullscreen); RefreshUi(); });
        hotCorners = new HotCorners(exclusions);
        jump = new DesktopJump(invoker, exclusions);
        jump.Instant = instantSwitch;
        miInstant = new MenuItem("Instant switching (no slide animation)", delegate { instantSwitch = !instantSwitch; jump.Instant = instantSwitch; SaveSettings(); RefreshUi(); });

        var menu = new ContextMenu(new[]
        {
            new MenuItem("Glide") { Enabled = false },
            miEnabled,
            new MenuItem("-"),
            new MenuItem("Mouse gestures", new[]
            {
                new MenuItem("Swipe distance", miSens),
                miInvert,
                miDown,
                new MenuItem("-"),
                miFullscreen,
                exclusions.BuildGestureMenu(),
            }),
            new MenuItem("Desktops", new[]
            {
                miSpaces,
                exclusions.BuildSpaceMenu(),
                miInstant,
                miTaskbarAll,
                jump.BuildMenu(),
            }),
            hotCorners.BuildMenu(),
            new MenuItem("-"),
            miStartup,
            new MenuItem("Exit", delegate { ExitThread(); }),
        });

        tray = new NotifyIcon { ContextMenu = menu, Visible = true };
        tray.DoubleClick += delegate { enabled = !enabled; SaveSettings(); RefreshUi(); };
        // Light/dark taskbar changed: redraw the tray icon in the matching colour.
        bool lightTaskbar = GlideIcon.TaskbarIsLight();
        SystemEvents.UserPreferenceChanged += delegate
        {
            // This fires for many reasons (including desktop switches); only redraw on a theme change.
            bool light = GlideIcon.TaskbarIsLight();
            if (light == lightTaskbar) return;
            lightTaskbar = light;
            Icon oldOn = iconOn, oldOff = iconOff;
            iconOn = GlideIcon.CreateTrayIcon(iconSize, true);
            iconOff = GlideIcon.CreateTrayIcon(iconSize, false);
            RefreshUi();
            Native.DestroyIcon(oldOn.Handle); // Icon.FromHandle doesn't free the handle itself
            Native.DestroyIcon(oldOff.Handle);
        };
        RefreshUi();

        spaces = new SpaceManager(maximizedSpaces, exclusions);

        hookProc = HookCallback;
        StartInputThread();
        if (hook == IntPtr.Zero)
            MessageBox.Show("Could not install the mouse hook (error " + Marshal.GetLastWin32Error() + ").", "Glide");
    }

    /// Every mouse and keyboard event in the system waits for our hooks, so they get a thread of
    /// their own that never does anything slow (talking to Explorer, updating the tray, ...).
    void StartInputThread()
    {
        var ready = new ManualResetEvent(false);
        inputThread = new Thread(() =>
        {
            inputInvoker = new Control();
            inputInvoker.CreateControl();
            var handle = inputInvoker.Handle;
            hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, hookProc, Native.GetModuleHandle(null), 0);
            jump.InstallHook();
            ready.Set();
            Application.Run();
        });
        inputThread.IsBackground = true;
        inputThread.Priority = ThreadPriority.Highest;
        inputThread.SetApartmentState(ApartmentState.STA);
        inputThread.Name = "Glide input";
        inputThread.Start();
        ready.WaitOne();
    }

    protected override void ExitThreadCore()
    {
        try
        {
            inputInvoker.Invoke((Action)(() =>
            {
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
                jump.RemoveHook();
                Application.ExitThread();
            }));
        }
        catch { }
        spaces.Dispose(); // spaces are kept; the next start picks them up again
        jump.Dispose();
        tray.Visible = false;
        tray.Dispose();
        base.ExitThreadCore();
    }

    // ---------------------------------------------------------------- hook

    IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return Native.CallNextHookEx(hook, nCode, wParam, lParam);

        var info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
        if (info.dwExtraInfo == Marker) return Native.CallNextHookEx(hook, nCode, wParam, lParam);

        int msg = wParam.ToInt32();
        switch (msg)
        {
            case Native.WM_MBUTTONDOWN:
                if (!enabled) break;
                if (exclusions.GesturesBlocked()) break; // full-screen game or excluded app: a normal middle button
                pressed = true;
                gestureFired = false;
                axis = Axis.None;
                accX = accY = 0;
                anchor = info.pt;
                return (IntPtr)1; // swallow; we decide later whether it was a click

            case Native.WM_MBUTTONUP:
                if (!pressed) break;
                pressed = false;
                if (!gestureFired) inputInvoker.BeginInvoke((Action)SendMiddleClick);
                return (IntPtr)1;

            case Native.WM_MOUSEMOVE:
                if (!pressed) { if (enabled) hotCorners.OnMouseMove(info.pt); break; }
                // The cursor moves freely; measure total travel from where the button went down.
                accX = info.pt.X - anchor.X;
                accY = info.pt.Y - anchor.Y;
                ProcessDrag();
                break; // let the move through so the cursor doesn't freeze

            case Native.WM_LBUTTONDOWN:
            case Native.WM_RBUTTONDOWN:
                // Safety: if we ever missed a middle-up, don't leave the cursor frozen.
                if (pressed) { pressed = false; }
                break;
        }
        return Native.CallNextHookEx(hook, nCode, wParam, lParam);
    }

    void ProcessDrag()
    {
        if (axis == Axis.None)
        {
            if (Math.Abs(accX) < AxisDeadzone && Math.Abs(accY) < AxisDeadzone) return;
            axis = Math.Abs(accX) >= Math.Abs(accY) ? Axis.Horizontal : Axis.Vertical;
        }

        if (gestureFired) return; // exactly one action per press; release to do another

        if (axis == Axis.Horizontal)
        {
            if (Math.Abs(accX) >= threshold)
            {
                // "Natural" like a trackpad: drag left -> content moves left -> go to the desktop on the right.
                bool goRight = (accX < 0) != invert;
                gestureFired = true;
                if (instantSwitch)
                    invoker.BeginInvoke((Action)(() => SwitchInstant(goRight ? 1 : -1))); // talks to Explorer: UI thread
                else
                    inputInvoker.BeginInvoke((Action)(() => SendCombo(Native.VK_LCONTROL, Native.VK_LWIN, goRight ? Native.VK_RIGHT : Native.VK_LEFT)));
            }
        }
        else
        {
            if (accY <= -threshold)
            {
                gestureFired = true;
                inputInvoker.BeginInvoke((Action)(() => SendCombo(Native.VK_LWIN, Native.VK_TAB)));
            }
            else if (accY >= threshold)
            {
                gestureFired = true;
                if (downShowsDesktop)
                    inputInvoker.BeginInvoke((Action)(() => SendCombo(Native.VK_LWIN, Native.VK_D)));
            }
        }
    }

    /// Switches to the neighbouring desktop without the slide animation (about 8 ms instead of ~330 ms).
    void SwitchInstant(int direction)
    {
        if (vd.Ensure())
        {
            var order = VirtualDesktops.Order();
            int i = order.IndexOf(vd.CurrentId());
            if (i >= 0)
            {
                int j = i + direction;
                if (j >= 0 && j < order.Count && vd.Switch(order[j])) return;
                if (j < 0 || j >= order.Count) return; // already at the first/last desktop
            }
        }
        // Undocumented interface unavailable: fall back to the normal shortcut.
        SendCombo(Native.VK_LCONTROL, Native.VK_LWIN, direction > 0 ? Native.VK_RIGHT : Native.VK_LEFT);
    }

    // ---------------------------------------------------------------- input injection

    internal static void SendCombo(params ushort[] keys)
    {
        var inputs = new Native.INPUT[keys.Length * 2];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i] = KeyInput(keys[i], false);
            inputs[inputs.Length - 1 - i] = KeyInput(keys[i], true);
        }
        Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
    }

    static Native.INPUT KeyInput(ushort vk, bool up)
    {
        uint flags = up ? Native.KEYEVENTF_KEYUP : 0;
        if (vk == Native.VK_LEFT || vk == Native.VK_RIGHT || vk == Native.VK_LWIN) flags |= Native.KEYEVENTF_EXTENDEDKEY;
        var input = new Native.INPUT { type = Native.INPUT_KEYBOARD };
        input.u.ki = new Native.KEYBDINPUT
        {
            wVk = vk,
            wScan = (ushort)Native.MapVirtualKey(vk, 0),
            dwFlags = flags,
            dwExtraInfo = Marker,
        };
        return input;
    }

    static void SendMiddleClick()
    {
        var inputs = new Native.INPUT[2];
        inputs[0].type = Native.INPUT_MOUSE;
        inputs[0].u.mi = new Native.MOUSEINPUT { dwFlags = Native.MOUSEEVENTF_MIDDLEDOWN, dwExtraInfo = Marker };
        inputs[1].type = Native.INPUT_MOUSE;
        inputs[1].u.mi = new Native.MOUSEINPUT { dwFlags = Native.MOUSEEVENTF_MIDDLEUP, dwExtraInfo = Marker };
        Native.SendInput(2, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
    }

    // ---------------------------------------------------------------- UI / settings

    void RefreshUi()
    {
        miEnabled.Checked = enabled;
        miInvert.Checked = invert;
        miDown.Checked = downShowsDesktop;
        miSpaces.Checked = maximizedSpaces;
        miInstant.Checked = instantSwitch;
        miFullscreen.Checked = exclusions.PauseInFullscreen;
        miSens[0].Checked = threshold == 40;
        miSens[1].Checked = threshold == 80;
        miSens[2].Checked = threshold == 140;
        miStartup.Checked = IsStartup();
        miTaskbarAll.Checked = TaskbarShowsAll();
        tray.Icon = enabled ? iconOn : iconOff;
        tray.Text = enabled ? "Glide" : "Glide (paused)";
        if (!enabled) pressed = false;
        jump.Paused = !enabled;
    }

    void LoadSettings()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RegKey))
        {
            if (k == null) return;
            enabled = (int)k.GetValue("Enabled", 1) != 0;
            invert = (int)k.GetValue("Invert", 0) != 0;
            threshold = Math.Max(10, (int)k.GetValue("Threshold", 80));
            downShowsDesktop = (int)k.GetValue("DownShowsDesktop", 1) != 0;
            maximizedSpaces = (int)k.GetValue("MaximizedSpaces", 1) != 0;
            instantSwitch = (int)k.GetValue("InstantSwitch", 0) != 0;
        }
    }

    void SaveSettings()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RegKey))
        {
            k.SetValue("Enabled", enabled ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("Invert", invert ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("Threshold", threshold, RegistryValueKind.DWord);
            k.SetValue("DownShowsDesktop", downShowsDesktop ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("MaximizedSpaces", maximizedSpaces ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("InstantSwitch", instantSwitch ? 1 : 0, RegistryValueKind.DWord);
        }
    }

    static bool IsStartup()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue("Glide") != null;
    }

    static void SetStartup(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k.SetValue("Glide", "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue("Glide", false);
        }
    }

    // Windows' own setting (Settings > System > Multitasking > Desktops). With it on, clicking an
    // app on the taskbar jumps to the desktop its window is on instead of opening a new window.
    const string ExplorerAdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    static bool TaskbarShowsAll()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(ExplorerAdvancedKey))
        {
            object v = k == null ? null : k.GetValue("VirtualDesktopTaskbarFilter");
            return v is int && (int)v == 0; // missing = Windows default, current desktop only
        }
    }

    static void SetTaskbarShowsAll(bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(ExplorerAdvancedKey))
            k.SetValue("VirtualDesktopTaskbarFilter", on ? 0 : 1, RegistryValueKind.DWord);
        // Tell Explorer to reread its taskbar settings, as the Settings app does.
        UIntPtr result;
        Native.SendMessageTimeout(Native.HWND_BROADCAST, Native.WM_SETTINGCHANGE, UIntPtr.Zero, "TraySettings",
            Native.SMTO_ABORTIFHUNG, 1000, out result);
    }

}

static partial class Native
{
    public const int WH_MOUSE_LL = 14, WH_KEYBOARD_LL = 13;
    public const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204;
    public const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208;
    public const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;
    public const uint MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40;
    public const ushort VK_TAB = 0x09, VK_LEFT = 0x25, VK_RIGHT = 0x27, VK_D = 0x44, VK_LWIN = 0x5B, VK_LCONTROL = 0xA2;

    public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int max);

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool SetDllDirectory(string path);

    public static readonly IntPtr HWND_BROADCAST = (IntPtr)0xFFFF;
    public const uint WM_SETTINGCHANGE = 0x001A, SMTO_ABORTIFHUNG = 0x2;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, UIntPtr w, string l, uint flags, uint timeout, out UIntPtr result);
}
