// Spaces: macOS-style "full screen apps get their own space", using maximized windows.
//
//   Maximize a window  -> a new desktop is created at the far right, named after the
//                         app, and Windows slides over to it carrying the window along.
//   Restore / minimize -> the window goes back to the desktop it came from (Windows keeps its
//   / close / hide        restored size and position), you slide back, and the extra desktop is removed.
//
// Creating desktops and moving other apps' windows is only possible through undocumented
// Windows interfaces. The ones below are the Windows 11 24H2+ versions, checked on build 26300.
// Desktops are tracked by id (not by COM pointer), and the window->desktop mapping is saved in
// the registry, so an Explorer restart or a Glide restart doesn't lose track of anything.
//
// Windows that *open* already maximized are normally left alone: moving a window while it
// is still being created crashed Explorer on build 26300. Two exceptions, handled quietly (no
// slide) once the window has settled for a few seconds:
//   - windows already maximized when Glide starts (or when the feature is switched on)
//   - windows that open maximized in the first minutes after Glide starts, as apps do at sign-in
//
// A full-screen game or app that opens while you're on one of these spaces is sent to the
// space's home desktop instead, and you follow it there, so it never lands on top of a
// maximized app. Full-screen windows never get a space of their own.
//
// Exiting Glide leaves every space in place; the next start picks them up again from the
// registry, and tidies away any whose window closed or was restored in the meantime.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class VirtualDesktops
{
    static readonly Guid CLSID_ImmersiveShell = new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239");
    static readonly Guid IID_IServiceProvider = new Guid("6D5140C1-7436-11CE-8034-00AA006009FA");
    static readonly Guid CLSID_VDManagerInternal = new Guid("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
    static readonly Guid IID_VDManagerInternal = new Guid("53F5CA0B-158F-4124-900C-057158060B27");
    static readonly Guid IID_ViewCollection = new Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5");
    static readonly Guid CLSID_VDManager = new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A");
    static readonly Guid IID_VDManager = new Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B");
    const string RegPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

    // vtable slots of IVirtualDesktopManagerInternal (24H2 layout, each one verified on 26300)
    const int MgrCount = 3, MgrMoveView = 4, MgrCurrent = 6, MgrSwitch = 9, MgrSwitchCarry = 10,
              MgrCreate = 11, MgrRemove = 13, MgrFind = 14, MgrSetName = 16,
              MgrSwitchAnimated = 22;

    IntPtr mgr, coll, pub;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QS(IntPtr self, ref Guid sid, ref Guid iid, out IntPtr ppv);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInt(IntPtr self, out int v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetPtr(IntPtr self, out IntPtr v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetGuid(IntPtr self, out Guid v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PtrPtr(IntPtr self, IntPtr a, IntPtr b);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OnePtr(IntPtr self, IntPtr a);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int FindFn(IntPtr self, ref Guid id, out IntPtr d);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int HwndPtr(IntPtr self, IntPtr hwnd, out IntPtr v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int HwndGuid(IntPtr self, IntPtr hwnd, out Guid v);

    [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int ctx, ref Guid iid, out IntPtr ppv);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr hs);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hs);

    static T Fn<T>(IntPtr obj, int slot) where T : class
    {
        IntPtr vt = Marshal.ReadIntPtr(obj);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, slot * IntPtr.Size), typeof(T));
    }

    /// Connects (or reconnects after an Explorer restart). Call at the start of every action.
    public bool Ensure()
    {
        if (mgr != IntPtr.Zero)
        {
            int n;
            try { if (Fn<GetInt>(mgr, MgrCount)(mgr, out n) == 0) return true; } catch { }
            Reset();
        }
        try
        {
            Guid clsid = CLSID_ImmersiveShell, iid = IID_IServiceProvider;
            IntPtr sp;
            if (CoCreateInstance(ref clsid, IntPtr.Zero, 4, ref iid, out sp) != 0) return false;
            try
            {
                Guid sid = CLSID_VDManagerInternal, iidM = IID_VDManagerInternal;
                if (Fn<QS>(sp, 3)(sp, ref sid, ref iidM, out mgr) != 0) { mgr = IntPtr.Zero; return false; }
                Guid sidC = IID_ViewCollection, iidC = IID_ViewCollection;
                if (Fn<QS>(sp, 3)(sp, ref sidC, ref iidC, out coll) != 0) { coll = IntPtr.Zero; Reset(); return false; }
            }
            finally { Marshal.Release(sp); }

            Guid clsidP = CLSID_VDManager, iidP = IID_VDManager;
            if (CoCreateInstance(ref clsidP, IntPtr.Zero, 1 | 4, ref iidP, out pub) != 0) { pub = IntPtr.Zero; Reset(); return false; }
            return true;
        }
        catch { Reset(); return false; }
    }

    public void Reset()
    {
        foreach (var p in new[] { mgr, coll, pub })
            if (p != IntPtr.Zero) try { Marshal.Release(p); } catch { }
        mgr = coll = pub = IntPtr.Zero;
    }

    static Guid IdOf(IntPtr desktop)
    {
        Guid g;
        return desktop != IntPtr.Zero && Fn<GetGuid>(desktop, 4)(desktop, out g) == 0 ? g : Guid.Empty;
    }

    /// Runs f with a temporary pointer to the desktop with this id.
    bool With(Guid id, Func<IntPtr, int> f)
    {
        if (mgr == IntPtr.Zero || id == Guid.Empty) return false;
        IntPtr d;
        if (Fn<FindFn>(mgr, MgrFind)(mgr, ref id, out d) != 0 || d == IntPtr.Zero) return false;
        try { return f(d) == 0; }
        finally { Marshal.Release(d); }
    }

    public Guid CurrentId()
    {
        IntPtr d;
        if (mgr == IntPtr.Zero || Fn<GetPtr>(mgr, MgrCurrent)(mgr, out d) != 0) return Guid.Empty;
        try { return IdOf(d); } finally { Marshal.Release(d); }
    }

    public Guid Create()
    {
        IntPtr d;
        if (mgr == IntPtr.Zero || Fn<GetPtr>(mgr, MgrCreate)(mgr, out d) != 0) return Guid.Empty;
        try { return IdOf(d); } finally { Marshal.Release(d); }
    }

    public bool Switch(Guid id) { return With(id, d => Fn<OnePtr>(mgr, MgrSwitch)(mgr, d)); }
    public bool SwitchAnimated(Guid id) { return With(id, d => Fn<OnePtr>(mgr, MgrSwitchAnimated)(mgr, d)); }
    /// Switches desktop taking the foreground window along, so it stays on screen during the slide.
    public bool SwitchCarry(Guid id) { return With(id, d => Fn<OnePtr>(mgr, MgrSwitchCarry)(mgr, d)); }

    public bool Remove(Guid id, Guid fallback)
    {
        return With(id, d =>
        {
            int hr = -1;
            With(fallback, f => hr = Fn<PtrPtr>(mgr, MgrRemove)(mgr, d, f));
            return hr;
        });
    }

    public bool SetName(Guid id, string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return With(id, d =>
        {
            IntPtr hs;
            if (WindowsCreateString(name, name.Length, out hs) != 0) return -1;
            try { return Fn<PtrPtr>(mgr, MgrSetName)(mgr, d, hs); }
            finally { WindowsDeleteString(hs); }
        });
    }

    public bool MoveWindow(IntPtr hwnd, Guid id)
    {
        if (coll == IntPtr.Zero) return false;
        IntPtr view;
        if (Fn<HwndPtr>(coll, 6)(coll, hwnd, out view) != 0 || view == IntPtr.Zero) return false;
        try { return With(id, d => Fn<PtrPtr>(mgr, MgrMoveView)(mgr, view, d)); }
        finally { Marshal.Release(view); }
    }

    public Guid WindowDesktop(IntPtr hwnd)
    {
        Guid g;
        return pub != IntPtr.Zero && Fn<HwndGuid>(pub, 4)(pub, hwnd, out g) == 0 ? g : Guid.Empty;
    }

    /// Desktop ids in the order shown in Task View.
    public static List<Guid> Order()
    {
        var list = new List<Guid>();
        using (var k = Registry.CurrentUser.OpenSubKey(RegPath))
        {
            var b = k == null ? null : k.GetValue("VirtualDesktopIDs") as byte[];
            if (b == null) return list;
            for (int i = 0; i + 16 <= b.Length; i += 16)
            {
                var g = new byte[16];
                Array.Copy(b, i, g, 0, 16);
                list.Add(new Guid(g));
            }
        }
        return list;
    }
}

class SpaceManager : IDisposable
{
    class Entry
    {
        public IntPtr Hwnd;
        public uint Pid;
        public Guid HomeId, OwnId;
    }

    const string StateKey = @"Software\Glide\Spaces";
    const int NewWindowGraceMs = 1500; // windows younger than this that are maximized are left alone
    const int SettleMs = 3000;           // how long to wait before adopting a window that opened maximized
    const int StartupMs = 120000;        // windows opening maximized this soon after Glide starts are adopted
    const int LaunchMs = 20000;          // a new window going full screen this soon after appearing counts as a launch

    readonly VirtualDesktops vd = new VirtualDesktops();
    readonly Dictionary<IntPtr, Entry> entries = new Dictionary<IntPtr, Entry>();
    readonly Dictionary<IntPtr, bool> zoomed = new Dictionary<IntPtr, bool>();
    readonly Dictionary<IntPtr, DateTime> firstSeen = new Dictionary<IntPtr, DateTime>();
    readonly HashSet<IntPtr> pending = new HashSet<IntPtr>();
    readonly HashSet<IntPtr> launched = new HashSet<IntPtr>(); // full-screen launches already dealt with
    readonly Timer debounce = new Timer { Interval = 150 };
    readonly Native.WinEventProc proc;
    readonly IntPtr hookObj, hookMin;
    readonly uint myPid = (uint)Process.GetCurrentProcess().Id;
    readonly DateTime startedAt = DateTime.UtcNow;
    bool enabled;
    bool busy;

    readonly Exclusions exclusions;

    public SpaceManager(bool enabled, Exclusions exclusions)
    {
        this.enabled = enabled;
        this.exclusions = exclusions;
        Snapshot();
        LoadState();

        debounce.Tick += delegate { debounce.Stop(); ProcessPending(); };
        proc = OnWinEvent;
        hookObj = Native.SetWinEventHook(Native.EVENT_OBJECT_DESTROY, Native.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        hookMin = Native.SetWinEventHook(Native.EVENT_SYSTEM_MINIMIZESTART, Native.EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        Later(SettleMs, AdoptExisting);
    }

    public bool Enabled
    {
        get { return enabled; }
        set
        {
            if (enabled == value) return;
            enabled = value;
            if (!enabled) ReturnAll(); else { Snapshot(); Later(500, AdoptExisting); }
        }
    }

    public void Dispose()
    {
        Native.UnhookWinEvent(hookObj);
        Native.UnhookWinEvent(hookMin);
        debounce.Dispose();
        // Spaces stay as they are: the saved state lets the next start carry on with them.
        SaveState();
        vd.Reset();
    }

    /// Records current window states (AdoptExisting then gives maximized ones their own space).
    void Snapshot()
    {
        Native.EnumWindows((h, l) =>
        {
            if (Native.IsWindowVisible(h))
            {
                zoomed[h] = Native.IsZoomed(h);
                if (!firstSeen.ContainsKey(h)) firstSeen[h] = DateTime.MinValue;
            }
            return true;
        }, IntPtr.Zero);
    }

    // ------------------------------------------------------------ events

    void OnWinEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;
        bool tracked = entries.ContainsKey(hwnd);
        if (ev == Native.EVENT_OBJECT_DESTROY || ev == Native.EVENT_OBJECT_HIDE)
        {
            if (tracked) Queue(hwnd);
            else if (ev == Native.EVENT_OBJECT_DESTROY) { zoomed.Remove(hwnd); firstSeen.Remove(hwnd); launched.Remove(hwnd); }
            return;
        }
        if (ev != Native.EVENT_OBJECT_LOCATIONCHANGE && ev != Native.EVENT_OBJECT_SHOW &&
            ev != Native.EVENT_SYSTEM_MINIMIZESTART && ev != Native.EVENT_SYSTEM_MINIMIZEEND) return;
        if (!firstSeen.ContainsKey(hwnd)) firstSeen[hwnd] = DateTime.UtcNow;
        if (!enabled && !tracked) return;

        bool z = Native.IsZoomed(hwnd);
        bool prev;
        zoomed.TryGetValue(hwnd, out prev);
        if (z != prev || (tracked && !z) || (!tracked && enabled && Young(hwnd, LaunchMs) && !launched.Contains(hwnd))) Queue(hwnd);
    }

    bool Young(IntPtr hwnd, int ms)
    {
        DateTime seen;
        return firstSeen.TryGetValue(hwnd, out seen) && (DateTime.UtcNow - seen).TotalMilliseconds < ms;
    }

    void Queue(IntPtr hwnd)
    {
        pending.Add(hwnd);
        debounce.Stop();
        debounce.Start();
    }

    void ProcessPending()
    {
        if (busy) { debounce.Start(); return; }
        busy = true;
        try
        {
            var list = new List<IntPtr>(pending);
            pending.Clear();
            foreach (var hwnd in list)
            {
                try { HandleWindow(hwnd); } catch { }
            }
        }
        finally { busy = false; }
    }

    void HandleWindow(IntPtr hwnd)
    {
        bool alive = Native.IsWindow(hwnd) && Native.IsWindowVisible(hwnd);
        bool z = alive && Native.IsZoomed(hwnd);
        bool prev;
        zoomed.TryGetValue(hwnd, out prev);
        if (alive) zoomed[hwnd] = z; else zoomed.Remove(hwnd);

        Entry e;
        if (entries.TryGetValue(hwnd, out e))
        {
            if (!z) Return(e, true);
        }
        else if (alive && enabled && Young(hwnd, LaunchMs) && !launched.Contains(hwnd) && FullscreenApp(hwnd))
        {
            launched.Add(hwnd);
            // Wait until it's past the age where moving it could crash Explorer.
            DateTime seen;
            firstSeen.TryGetValue(hwnd, out seen);
            int wait = Math.Max(200, NewWindowGraceMs + 500 - (int)(DateTime.UtcNow - seen).TotalMilliseconds);
            Later(wait, () => SendHome(hwnd));
        }
        else if (z && !prev && enabled)
        {
            DateTime seen;
            if (firstSeen.TryGetValue(hwnd, out seen) && (DateTime.UtcNow - seen).TotalMilliseconds < NewWindowGraceMs)
            {
                // Opened maximized: moving a window mid-creation can crash Explorer, so normally leave it.
                // Right after Glide starts (signing in, apps restoring themselves) adopt it once it has settled.
                if ((DateTime.UtcNow - startedAt).TotalMilliseconds < StartupMs)
                    Later(SettleMs, () => Adopt(hwnd));
                return;
            }
            Enter(hwnd, false);
        }
    }

    // ------------------------------------------------------------ enter

    // ------------------------------------------------------------ full-screen launches

    /// A game or app covering the whole monitor without a title bar (not just a maximized window).
    static bool FullscreenApp(IntPtr hwnd)
    {
        const int WS_CAPTION = 0x00C00000;
        return (Native.GetWindowLong(hwnd, -16 /* GWL_STYLE */) & WS_CAPTION) != WS_CAPTION && AppInfo.IsFullscreen(hwnd);
    }

    /// Moves a full-screen window that opened on a maximized app's space to that space's home, and follows it.
    void SendHome(IntPtr hwnd)
    {
        if (busy) { Later(300, () => SendHome(hwnd)); return; }
        if (!enabled || entries.ContainsKey(hwnd) || !Native.IsWindow(hwnd) || !Eligible(hwnd) || !FullscreenApp(hwnd)) return;
        if (!vd.Ensure()) return;
        Guid cur = vd.CurrentId();
        if (cur == Guid.Empty || vd.WindowDesktop(hwnd) != cur) return;

        Guid home = Guid.Empty;
        foreach (var other in entries.Values)
            if (other.OwnId == cur) { home = other.HomeId; break; }
        if (home == Guid.Empty || !VirtualDesktops.Order().Contains(home)) return; // not on a space: leave it

        busy = true;
        try
        {
            if (!vd.MoveWindow(hwnd, home)) return;
            vd.Switch(home);
            MakeForeground(hwnd);
        }
        finally { busy = false; }
    }

    // ------------------------------------------------------------ adopt

    /// Gives every maximized window on the current desktop its own space, without sliding.
    void AdoptExisting()
    {
        if (!enabled) return;
        var list = new List<IntPtr>();
        Native.EnumWindows((h, l) => { if (Native.IsWindowVisible(h) && Native.IsZoomed(h)) list.Add(h); return true; }, IntPtr.Zero);
        list.Reverse(); // EnumWindows goes top to bottom: create the frontmost window's space last
        foreach (var h in list) Adopt(h);
    }

    void Adopt(IntPtr hwnd)
    {
        if (!enabled || busy || entries.ContainsKey(hwnd)) return;
        if (!Native.IsWindow(hwnd) || !Native.IsWindowVisible(hwnd) || !Native.IsZoomed(hwnd)) return;
        busy = true;
        try { zoomed[hwnd] = true; Enter(hwnd, true); }
        catch { }
        finally { busy = false; }
    }

    /// quiet: no slide; the desktop only changes (instantly) if the window is the one in front.
    void Enter(IntPtr hwnd, bool quiet)
    {
        if (!Eligible(hwnd) || exclusions.SpacesBlocked(hwnd) || FullscreenApp(hwnd) || !vd.Ensure()) return;

        Guid curId = vd.CurrentId();
        if (curId == Guid.Empty || vd.WindowDesktop(hwnd) != curId) return;

        // Maximizing from inside another app's space: come back to that app's home, like macOS.
        Guid homeId = curId;
        foreach (var other in entries.Values)
            if (other.OwnId == curId) { homeId = other.HomeId; break; }

        // New desktops are added at the far right, so the newest maximized app is always last.
        Guid ownId = vd.Create();
        if (ownId == Guid.Empty) return;
        vd.SetName(ownId, AppName(hwnd));

        if (quiet)
        {
            bool front = Native.GetForegroundWindow() == hwnd;
            if (!vd.MoveWindow(hwnd, ownId)) { vd.Remove(ownId, curId); return; }
            if (front) vd.Switch(ownId); // keep the window you're looking at on screen
        }
        else
        {
            // Slide over carrying the window, so it never disappears from the screen.
            bool switched = MakeForeground(hwnd) && vd.SwitchCarry(ownId);
            if (vd.WindowDesktop(hwnd) != ownId && !vd.MoveWindow(hwnd, ownId))
            {
                if (switched) vd.Switch(curId);
                vd.Remove(ownId, curId);
                return;
            }
            if (!switched) vd.Switch(ownId);
        }

        uint pid;
        Native.GetWindowThreadProcessId(hwnd, out pid);
        entries[hwnd] = new Entry { Hwnd = hwnd, Pid = pid, HomeId = homeId, OwnId = ownId };
        SaveState();
    }

    // ------------------------------------------------------------ return

    void Return(Entry e, bool animate)
    {
        entries.Remove(e.Hwnd);
        SaveState();
        if (!vd.Ensure()) return;

        var order = VirtualDesktops.Order();
        bool ownExists = order.Contains(e.OwnId);
        Guid homeId = e.HomeId;
        if (!order.Contains(homeId))
        {
            homeId = Guid.Empty; // home was closed: fall back to the first other desktop
            foreach (var id in order) if (id != e.OwnId) { homeId = id; break; }
        }
        if (homeId == Guid.Empty) return;

        bool exists = Native.IsWindow(e.Hwnd);
        bool showing = exists && Native.IsWindowVisible(e.Hwnd) && !Native.IsIconic(e.Hwnd);
        bool onOwn = vd.CurrentId() == e.OwnId;

        if (onOwn)
        {
            bool carried = animate && showing && MakeForeground(e.Hwnd) && vd.SwitchCarry(homeId);
            if (!carried)
            {
                if (exists) vd.MoveWindow(e.Hwnd, homeId);
                vd.Switch(homeId);
            }
        }
        else if (exists)
        {
            vd.MoveWindow(e.Hwnd, homeId);
        }

        if (!ownExists) return;
        Guid own = e.OwnId;
        IntPtr hwnd = e.Hwnd;
        if (onOwn && animate) Later(600, () => RemoveOwn(own, homeId, hwnd)); // after the slide
        else RemoveOwn(own, homeId, hwnd);
    }

    void RemoveOwn(Guid own, Guid home, IntPtr hwnd)
    {
        if (!vd.Ensure() || !VirtualDesktops.Order().Contains(own)) return;
        // Make sure the window really left (in case the carry didn't take it along).
        if (Native.IsWindow(hwnd) && vd.WindowDesktop(hwnd) == own) vd.MoveWindow(hwnd, home);
        Guid cur = vd.CurrentId();
        vd.Remove(own, cur != own && cur != Guid.Empty ? cur : home);
    }

    void ReturnAll()
    {
        foreach (var e in new List<Entry>(entries.Values))
        {
            try { Return(e, false); } catch { }
        }
        entries.Clear();
        SaveState();
    }

    // ------------------------------------------------------------ saved state

    void SaveState()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(StateKey, false);
            if (entries.Count == 0) return;
            using (var k = Registry.CurrentUser.CreateSubKey(StateKey))
                foreach (var e in entries.Values)
                    k.SetValue(e.Hwnd.ToInt64().ToString(), e.Pid + "|" + e.HomeId + "|" + e.OwnId);
        }
        catch { }
    }

    /// Picks up spaces from a previous run (Glide restarted or crashed).
    void LoadState()
    {
        var stale = new List<Entry>();
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(StateKey))
            {
                if (k == null) return;
                foreach (var name in k.GetValueNames())
                {
                    var parts = (k.GetValue(name) as string ?? "").Split('|');
                    if (parts.Length != 3) continue;
                    var e = new Entry
                    {
                        Hwnd = new IntPtr(long.Parse(name)),
                        Pid = uint.Parse(parts[0]),
                        HomeId = new Guid(parts[1]),
                        OwnId = new Guid(parts[2]),
                    };
                    uint pid;
                    Native.GetWindowThreadProcessId(e.Hwnd, out pid);
                    bool same = Native.IsWindow(e.Hwnd) && pid == e.Pid;
                    if (same && Native.IsZoomed(e.Hwnd)) entries[e.Hwnd] = e;
                    else stale.Add(e);
                }
            }
        }
        catch { }
        // Windows that closed or were restored while we weren't running: tidy up their spaces.
        foreach (var e in stale)
        {
            uint pid;
            Native.GetWindowThreadProcessId(e.Hwnd, out pid);
            if (!Native.IsWindow(e.Hwnd) || pid != e.Pid) e.Hwnd = IntPtr.Zero;
            try { Return(e, false); } catch { }
        }
        SaveState();
    }

    // ------------------------------------------------------------ helpers

    bool Eligible(IntPtr hwnd)
    {
        if (Native.GetAncestor(hwnd, 2 /* GA_ROOT */) != hwnd) return false;
        if (!Native.IsWindowVisible(hwnd)) return false;
        if (Native.GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return false;
        int ex = Native.GetWindowLong(hwnd, -20);
        if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return false;
        int cloaked;
        if (Native.DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out cloaked, 4) == 0 && cloaked != 0) return false;
        uint pid;
        Native.GetWindowThreadProcessId(hwnd, out pid);
        if (pid == myPid) return false;
        var cls = new StringBuilder(256);
        Native.GetClassName(hwnd, cls, cls.Capacity);
        switch (cls.ToString())
        {
            case "Shell_TrayWnd": case "Shell_SecondaryTrayWnd": case "Progman": case "WorkerW":
                return false;
        }
        return true;
    }

    static bool MakeForeground(IntPtr hwnd)
    {
        if (Native.GetForegroundWindow() == hwnd) return true;
        // Windows only lets the process that sent the last input change focus: tap an unused key (F24).
        Native.keybd_event(0x87, 0, 0, UIntPtr.Zero);
        Native.keybd_event(0x87, 0, 2, UIntPtr.Zero);
        Native.SetForegroundWindow(hwnd);
        return Native.GetForegroundWindow() == hwnd;
    }

    static string AppName(IntPtr hwnd)
    {
        try
        {
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            var p = Process.GetProcessById((int)pid);
            string name = p.MainModule.FileVersionInfo.FileDescription;
            if (!string.IsNullOrEmpty(name)) return name;
            return p.ProcessName;
        }
        catch
        {
            var sb = new StringBuilder(256);
            Native.GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    static void Later(int ms, Action a)
    {
        var t = new Timer { Interval = ms };
        t.Tick += delegate { t.Stop(); t.Dispose(); try { a(); } catch { } };
        t.Start();
    }
}

static partial class Native
{
    public const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    public const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003;
    public const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    public const uint WINEVENT_OUTOFCONTEXT = 0;

    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    public delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
}
