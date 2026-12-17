<p align="center">
  <img src="assets/glide.png" width="128" alt="Glide logo">
</p>

<h1 align="center">Glide</h1>

<p align="center">macOS-like workflow on Windows, workspace switching with mouse and hot corners</p>

---

Glide is a small tray app for Windows 11 for people who like how macOS handles desktops. It is inspired by [Mac Mouse Fix](https://macmousefix.com/): hold the middle mouse button and drag to swipe between desktops. Just like the way you would with three fingers on a trackpad.

This app is vibecoded. I only wrote this readme.
## Features
### Mouse gestures
Hold the middle mouse button and drag:

| Gesture           | Action                                 |
| ----------------- | -------------------------------------- |
| Drag left / right | Switch to the next or previous desktop |
| Drag up           | Task View                              |
| Drag down         | Show desktop                           |
| Click             | A normal middle click                  |

You can invert the drag direction if you'd like.

While a full-screen game or video is in front, the middle button works normally in it, since many games use middle-drag for the camera. You can also turn gestures off for chosen apps (tray menu → Mouse gestures → Turn off for apps). Hot corners and Ctrl+1–9 stay off in those apps too.
### Maximized apps get their own space
- Like full-screen apps on macOS, Glide creates a new desktop at the far right, names it after the app, and slides over to it
- Restore, minimize or close the window: it goes back to the desktop it came from, at its old size and position, and the extra desktop is removed
- Apps you'd rather keep on your current desktop can be left out (tray menu → Desktops → Never for apps)
### Hot corners
Push the cursor into a screen corner to trigger:
- Task View
- Show desktop
- Start Menu
- Notification center
- Quick settings
- Widgets
- Lock screen
- Turn off display

Each corner can be set separately. Corners don't fire while you're dragging something or while a full-screen game or video is in front.
### Jump to a desktop
**Ctrl+1 … Ctrl+9** jumps straight to that desktop. If there's no desktop with that number, the keys go to the app as usual. Can be switched to Ctrl+Shift+1–9 or turned off, if you'd rather keep Ctrl+number for browser tabs. While a full-screen game or video is in front, or an app you turned gestures off for, Ctrl+number always goes to the app.
### Taskbar across desktops
Tray menu → Desktops → **Taskbar shows apps from all desktops**. Clicking an app on the taskbar then jumps to the desktop its window is on, instead of opening a new window on the current one. This is the same as Windows' own setting under Settings → System → Multitasking → Desktops.
## Install

1. Download `Glide.exe` from [Releases](../../releases) and put it in a folder of your choice.
2. Run it. Windows will warn you because the app isn't code-signed. You may choose More info → Run anyway.
### Build it yourself
Windows includes the C# compiler that Glide uses.

```
git clone https://github.com/tinoseppala/glide.git
cd glide
build.cmd
```
## Requirements and limitations

- **Windows 11 24H2 or newer.** Keep in mind a Windows update could break the features that create and move desktops (own spaces for maximized apps, Ctrl+1–9, instant switching). Swiping between desktops uses a standard Windows shortcut and is not affected.
- **Desktops cover all monitors.** Unlike macOS, a Windows desktop always covers all screens, so maximizing a window on one monitor gives it a desktop where the other monitors are empty
- **Windows that open already maximized stay where they are.** Moving a window while it's still opening can crash Explorer, so only windows you maximize yourself get their own space
- **Middle-button hold and drag in apps.** Glide uses middle-drag, so browser autoscroll (hold middle and move) and middle-drag camera controls in some games won't work over apps where Glide's gestures are on. Turn gestures off for those apps from the tray, or pause Glide by double-clicking the tray icon
- **Apps running as administrator** can't be controlled by a normal app. Run Glide as administrator if you need gestures over those windows
## Uninstall

Exit Glide and delete `Glide.exe`. To remove its settings too, delete the registry key `HKEY_CURRENT_USER\Software\Glide`. If you turned on Start with Windows, turn it off before deleting the exe.

---

Glide was built with AI. The code was written by Claude. I'm sharing it because I wanted this on Windows and couldn't find anything like it. 
## License

[MIT](LICENSE)
