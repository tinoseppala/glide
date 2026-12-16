<p align="center">
  <img src="assets/glide.png" width="128" alt="Glide logo">
</p>

<h1 align="center">Glide</h1>

<p align="center">The macOS desktop workflow, on Windows: mouse gestures, apps in their own spaces, hot corners.</p>

---

Glide is a small tray app for Windows 11 for people who miss how macOS handles desktops. It is inspired by [Mac Mouse Fix](https://macmousefix.com/): hold the middle mouse button and drag to swipe between desktops, the way you would with three fingers on a trackpad.

## Features

### Mouse gestures
Hold the **middle mouse button** and drag:

| Gesture | Action |
|---|---|
| Drag left / right | Switch to the next / previous desktop. It fires while you're still dragging, not on release. |
| Drag up | Task View (like Mission Control). Drag up again to close it. |
| Drag down | Show desktop. Drag down again to bring the windows back. |
| Just click | A normal middle click, e.g. to open a link in a new tab. |

The direction is "natural", like a trackpad: dragging left takes you to the desktop on the right. You can invert it.

### Maximized apps get their own space
Like full-screen apps on macOS:

- **Maximize a window**: Glide creates a new desktop at the far right, names it after the app, and slides over to it, taking the window along.
- **Restore, minimize or close the window**: it goes back to the desktop it came from, at its old size and position, and the extra desktop is removed.

### Hot corners
Push the cursor into a screen corner to trigger Task View, Show desktop, Start, Notification center, Quick settings, Widgets, Lock screen or Turn off display. Each corner can be set separately. Corners don't fire while you're dragging something (so window snapping still works) or while a full-screen game or video is in front.

### Jump to a desktop
**Ctrl+1 … Ctrl+9** jumps straight to that desktop, like Ctrl+number on macOS. If there's no desktop with that number, the keys go to the app as usual. Can be switched to Ctrl+Shift+1–9 or turned off, if you'd rather keep Ctrl+number for browser tabs.

All of it can be configured from the tray icon's right-click menu. Double-click the tray icon to pause or resume Glide.

## Install

1. Download `Glide.exe` from [Releases](../../releases) and put it in a folder of your choice.
2. Run it. Windows SmartScreen may warn you because the app isn't code-signed: choose **More info → Run anyway**.
3. Optional: right-click the tray icon → **Start with Windows**.

### Build it yourself
No SDK or Visual Studio is needed. Windows already includes the C# compiler that Glide uses.

```
git clone <this repository>
cd glide
build.cmd
```

This produces `Glide.exe`. To change the logo, edit `Icon.cs` and run `tools\make-icon.cmd`.

## Requirements and limitations

- **Windows 11 24H2 or newer.** Creating desktops and moving other apps' windows between them is only possible through undocumented Windows interfaces, and these change between Windows versions. Glide was developed on build 26300. If a future Windows update changes those interfaces, the "own space" feature may stop working. Mouse gestures, hot corners and the other features use standard Windows functions.
- **No finger-following animation.** On macOS the desktops move with your fingers mid-swipe. Windows doesn't let apps drive that animation, so a swipe triggers Windows' normal slide.
- **Desktops cover all monitors.** Unlike macOS, a Windows desktop always covers all screens, so maximizing a window on one monitor gives it a desktop where the other monitors are empty.
- **Windows that open already maximized stay where they are.** Moving a window while it's still opening can crash Explorer, so only windows you maximize yourself get their own space.
- **Middle-button hold and drag in apps.** Glide uses middle-drag, so browser autoscroll (hold middle and move) and middle-drag camera controls in some games won't work while Glide is running. Pause it from the tray when needed.
- **Apps running as administrator** can't be controlled by a normal app. Run Glide as administrator if you need gestures over those windows.

## Uninstall

Right-click the tray icon → Exit, and delete `Glide.exe`. To remove its settings too, delete the registry key `HKEY_CURRENT_USER\Software\Glide`. If you turned on **Start with Windows**, turn it off before deleting the exe.

## About this project

Glide was built with AI: the code was written by Claude (Anthropic) through Claude Code, directed and tested by me. I'm sharing it because I wanted this on Windows and couldn't find anything like it. Issues and pull requests are welcome.

## License

[MIT](LICENSE)
