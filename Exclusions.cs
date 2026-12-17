// Exclusions: keep Glide out of the way of particular apps.
//
//   Pause in full-screen apps -> while a full-screen game or video is in front, the middle button
//                                works as usual in it (many game cameras use middle-drag).
//   Gestures off for apps     -> no gestures, hot corners or Ctrl+1..9 while one of these apps is in front.
//   No own desktop for apps   -> these apps stay where they are when maximized.
//
// Apps are matched by process name (e.g. "chrome"), stored in the registry.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class Exclusions
{
    const string RegKey = @"Software\Glide";
    const string GesturesValue = "NoGestureApps", SpacesValue = "NoSpaceApps";

    // Read from the input thread, changed on the UI thread: each change swaps in a new set.
    volatile HashSet<string> noGestures, noSpaces;
    public volatile bool PauseInFullscreen = true;

    public Exclusions()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RegKey))
        {
            noGestures = Load(k, GesturesValue);
            noSpaces = Load(k, SpacesValue);
            if (k != null) PauseInFullscreen = (int)k.GetValue("PauseInFullscreen", 1) != 0;
        }
    }

    static HashSet<string> Load(RegistryKey k, string value)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = k == null ? null : k.GetValue(value) as string[];
        if (names != null) foreach (var n in names) if (n.Trim().Length > 0) set.Add(n.Trim());
        return set;
    }

    void Save()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RegKey))
        {
            k.SetValue(GesturesValue, new List<string>(noGestures).ToArray(), RegistryValueKind.MultiString);
            k.SetValue(SpacesValue, new List<string>(noSpaces).ToArray(), RegistryValueKind.MultiString);
            k.SetValue("PauseInFullscreen", PauseInFullscreen ? 1 : 0, RegistryValueKind.DWord);
        }
    }

    public void SetPauseInFullscreen(bool on) { PauseInFullscreen = on; Save(); }

    /// Called from the mouse hook on every middle press: only fast calls, nothing that waits on another app.
    public bool GesturesBlocked()
    {
        IntPtr fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (PauseInFullscreen && AppInfo.IsFullscreen(fg)) return true;
        return IsListed(noGestures, fg);
    }

    /// Hot corners stay off in the same apps as gestures (full-screen apps are handled separately).
    public bool HotCornersBlocked(IntPtr fg) { return IsListed(noGestures, fg); }

    /// Ctrl+1..9 is left to the app in full-screen games/videos and in apps with gestures turned off.
    public bool KeysBlocked(IntPtr fg)
    {
        if (fg == IntPtr.Zero) return false;
        return AppInfo.IsFullscreen(fg) || IsListed(noGestures, fg);
    }

    public bool SpacesBlocked(IntPtr hwnd) { return IsListed(noSpaces, hwnd); }

    static bool IsListed(HashSet<string> set, IntPtr hwnd)
    {
        if (set.Count == 0 || hwnd == IntPtr.Zero) return false;
        string name = AppInfo.ProcessName(AppInfo.Pid(hwnd));
        return name != null && set.Contains(name);
    }

    // ------------------------------------------------------------ menus

    public MenuItem BuildGestureMenu() { return BuildAppMenu("Turn off for apps", false); }
    public MenuItem BuildSpaceMenu() { return BuildAppMenu("Never for apps", true); }

    /// A submenu listing the open apps plus the ones already excluded; ticking one toggles it.
    /// It is rebuilt every time it opens, so newly started apps show up.
    MenuItem BuildAppMenu(string title, bool spaces)
    {
        var menu = new MenuItem(title, new[] { new MenuItem("…") });
        menu.Popup += delegate
        {
            menu.MenuItems.Clear();
            var current = spaces ? noSpaces : noGestures;
            var apps = AppInfo.OpenApps();              // process name -> display name
            foreach (var n in current) if (!apps.ContainsKey(n)) apps[n] = n;

            var sorted = new List<KeyValuePair<string, string>>(apps);
            sorted.Sort((a, b) => string.Compare(a.Value, b.Value, StringComparison.CurrentCultureIgnoreCase));
            if (sorted.Count == 0) menu.MenuItems.Add(new MenuItem("No apps open") { Enabled = false });
            foreach (var app in sorted)
            {
                string proc = app.Key;
                var item = new MenuItem(app.Value.Replace("&", "&&"), delegate { Toggle(spaces, proc); });
                item.Checked = current.Contains(proc);
                menu.MenuItems.Add(item);
            }
        };
        return menu;
    }

    void Toggle(bool spaces, string proc)
    {
        var set = new HashSet<string>(spaces ? noSpaces : noGestures, StringComparer.OrdinalIgnoreCase);
        if (!set.Remove(proc)) set.Add(proc);
        if (spaces) noSpaces = set; else noGestures = set;
        Save();
    }
}

/// Facts about windows and their processes, using only calls that don't wait on the other app.
static class AppInfo
{
    public static uint Pid(IntPtr hwnd)
    {
        uint pid;
        Native.GetWindowThreadProcessId(hwnd, out pid);
        return pid;
    }

    public static string ExePath(uint pid)
    {
        if (pid == 0) return null;
        IntPtr h = Native.OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return Native.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { Native.CloseHandle(h); }
    }

    /// "chrome" for C:\...\chrome.exe, or null if the process can't be opened.
    public static string ProcessName(uint pid)
    {
        string path = ExePath(pid);
        return path == null ? null : System.IO.Path.GetFileNameWithoutExtension(path);
    }

    /// True if the window covers its whole monitor (a full-screen game or video), not counting the
    /// desktop, the taskbar and Explorer's own full-screen views such as Task View.
    public static bool IsFullscreen(IntPtr hwnd)
    {
        Native.RECT wr;
        if (!Native.GetWindowRect(hwnd, out wr)) return false;
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2), ref mi)) return false;
        var m = mi.rcMonitor;
        if (wr.Left > m.Left || wr.Top > m.Top || wr.Right < m.Right || wr.Bottom < m.Bottom) return false;

        var cls = new StringBuilder(64);
        Native.GetClassName(hwnd, cls, cls.Capacity);
        string c = cls.ToString();
        if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
        string proc = ProcessName(Pid(hwnd));
        return !string.Equals(proc, "explorer", StringComparison.OrdinalIgnoreCase);
    }

    /// Apps with a normal window open right now: process name -> friendly name.
    public static Dictionary<string, string> OpenApps()
    {
        var apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        uint myPid = (uint)Process.GetCurrentProcess().Id;
        Native.EnumWindows((h, l) =>
        {
            if (!Native.IsWindowVisible(h) || Native.GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            if ((Native.GetWindowLong(h, -20) & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return true;
            int cloaked;
            if (Native.DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out cloaked, 4) == 0 && cloaked != 0) return true;
            if (Native.GetWindowText(h, new StringBuilder(2), 2) == 0) return true; // untitled helper windows
            uint pid = Pid(h);
            if (pid == myPid) return true;
            string path = ExePath(pid);
            if (path == null) return true;
            string proc = System.IO.Path.GetFileNameWithoutExtension(path);
            // Explorer is the desktop and taskbar too; switching it off would switch Glide off everywhere.
            if (apps.ContainsKey(proc) || proc.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return true;
            string name = null;
            try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { }
            apps[proc] = string.IsNullOrWhiteSpace(name) ? proc : name.Trim();
            return true;
        }, IntPtr.Zero);
        return apps;
    }
}

static partial class Native
{
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
}
