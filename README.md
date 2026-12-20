# Blinder

Tray application for **Windows 11** with multiple monitors. It keeps every monitor the mouse is **not** on dimmed, in two ways at once:

- **Real monitor brightness**: DDC/CI on external monitors and WMI on a laptop's built-in panel.
- **Dark overlay**: a translucent black window, always on top and click-through, over each inactive monitor (with a smooth fade).

As soon as the mouse crosses to another monitor, that one lights up and the previous one dims. This and fullscreen dimming are **two independent features**: you can leave mouse tracking off (all monitors lit) and have them dim only when a game or video goes fullscreen. If a game or video goes fullscreen, its monitor stays lit even if the mouse is on another one (see [Fullscreen](#fullscreen-games-and-video)).

## Build and run

Requirements: Windows 10/11 x64 and the [.NET 9 SDK](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.9`). With SDK 8 you only need to change `TargetFramework` to `net8.0-windows` in `Blinder.csproj`.

```powershell
git clone https://github.com/powermcz/blinder.git
cd blinder
.\build.ps1          # produces .\dist\Blinder.exe
.\build.ps1 -Run     # builds and launches it
```

`build.ps1` checks that the installed SDK is compatible with the project's `TargetFramework` and cleans up leftovers from earlier restores. The result is a single `Blinder.exe` that needs the *.NET Desktop Runtime* of that same version (it comes with the SDK).

`dotnet run` also works during development.

## Usage

Blinder lives in the system tray (if you don't see the icon, it is in the `^` overflow).

| Action | Effect |
|---|---|
| **Ctrl+Alt+B** | Turn mouse tracking on / pause it |
| **Ctrl+Alt+G** | Turn dimming on fullscreen on / off (shows a notification with the new state) |
| **Click** the icon | Turn mouse tracking on / pause it (fullscreen dimming follows its own setting) |
| Right-click | Dim based on the mouse, Dim with fullscreen games and video, Settings, Start with Windows, Exit |

When paused (and with no fullscreen app) or on exit, all monitors return to their original brightness.

### Settings

| Setting | What it does | Default |
|---|---|---|
| Dark overlay / Overlay darkness | Opacity of the black overlay on inactive monitors (0–95 %) | on, 60 % |
| Lower the monitor's own brightness / Inactive monitor brightness | Brightness of inactive monitors as a % of their normal brightness | on, 30 % |
| Fade duration | Overlay animation when switching monitors | 200 ms |
| Delay before switching monitors | How long the mouse must stay on another monitor before the active one changes; avoids flicker when you just pass through | 100 ms |
| Dim inactive monitors based on the mouse | Mouse tracking (clicking the tray icon turns it on and pauses it) | on |
| Dim the other screens when a game or video goes fullscreen | A fullscreen game or video pins its monitor as the active one and dims the rest, wherever the mouse is **and even if mouse tracking is off** | on |
| Start with Windows | Autostart (the user's `Run` registry key) | off |

You can use both techniques, just one, or neither. Changes are applied and saved instantly.

The settings window lists the detected monitors and the brightness method each one uses (`DDC/CI`, `WMI (built-in panel)` or `no brightness control (overlay only)`, in which case only the dark overlay is used).

### Theme

The settings window follows the Windows theme (*Settings › Personalization › Colors › Choose your mode*): dark title bar and controls if apps use dark mode. If you change the mode while the window is open, it updates immediately. The tray icon's context menu keeps the system look.

## Fullscreen (games and video)

Every 250 ms Blinder looks at the foreground window. It counts it as "fullscreen" if it fills an entire monitor and is not a normal maximized window:

- its rectangle matches the monitor's (fullscreen or borderless games, F11 in browsers, YouTube/Netflix fullscreen, video players, Store apps), or
- it has no title bar and covers the whole monitor.

If neither rule recognizes it, Windows is asked (`SHQueryUserNotificationState`, which the system uses to silence notifications during a game): if it says an application is fullscreen and the foreground window takes up at least 80 % of its monitor, that counts too.

It must also stay that way for about 600 ms (this avoids false positives with Alt+Tab or animations). The taskbar, task view, Start menu and Blinder's own windows (including the settings window) **do not change the state**: you can open the settings with a fullscreen game on another monitor without it being released. Clicking the desktop or another application does end it.

While it lasts, that window's monitor stays lit and the others are dimmed. **When you click another window (for example on another monitor) the focus changes and Blinder goes back to following the mouse** until a fullscreen window is in the foreground again. The settings window shows `Fullscreen: <process> (<class>) → monitor N` when one is detected and, below it, `Last window analyzed`, with the decision for the last foreground window (and why).

### GeForce NOW

The GeForce NOW desktop client (`GeForceNOW.exe`) is recognized as a cloud gaming client and gets a somewhat more permissive rule (covering the monitor within an 8 px margin, even with a title bar, as long as it is not maximized). Playing in the browser (play.geforcenow.com) is treated like any other browser fullscreen.

> NVIDIA does not document how the client creates its fullscreen window, so this is **not verified on a real machine**. If GeForce NOW is not detected, open the settings with the game fullscreen on another monitor and look at the "Fullscreen" line. Blinder writes to `blinder.log` every foreground window change with what it decided (`Foreground: process=… class=… style=… window=… monitor1=… coverage=… → …`) and when fullscreen starts and ends, which is what is needed to tune the rule.

## How it works

- **Tracking**: a timer (40 ms) reads the cursor position and works out which monitor it is on. Changing the active monitor costs just a few Win32 calls.
- **Dark overlay** (`OverlayForm`): one window per monitor with the styles `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`. The alpha is animated with `SetLayeredWindowAttributes`. It never takes focus, does not appear in Alt+Tab and lets the mouse and keyboard through. Every second it re-asserts that it is above the taskbar.
- **Real brightness** (`HardwareBrightness`): DDC/CI and WMI are slow, so each monitor has its own thread and commands are coalesced (only the last one counts). Before dimming a monitor, its current brightness is read, so whatever you have set by hand is respected; when it is re-activated, exactly that value is restored. The dimmed brightness percentage is applied to the span between the monitor's minimum and your normal brightness, so it never goes below that minimum.
- **Configuration changes**: when monitors are connected/disconnected, the resolution changes, the PC resumes from sleep or the session is unlocked, everything is detected again. Display events that change neither the monitors nor their rectangles (typical when a game opens) are ignored, so brightness is not touched in the middle of a game.
- **DPI**: the app is *PerMonitorV2*, so it works with monitors at different scale factors.

## Data files

In `%APPDATA%\Blinder\`:

- `settings.json`: settings.
- `state.json`: the normal brightness of monitors *while they are dimmed*. If Blinder were closed abruptly, that brightness is restored on the next start. The same happens if you unplug a monitor while it is dimmed: its value is kept (even if you restart Blinder in the meantime) and restored when the monitor is plugged back in, whether Blinder is running or starts afterwards. Each entry is deleted only once its monitor has been restored, and the file disappears when none are left. Monitors are told apart by their device path, so one plugged back into a different port may not be recognised and its entry is left unused.
- `blinder.log`: activity and error log. It includes startup, fullscreen, and every foreground window change that is analyzed (process name, class and window position). When it exceeds 256 KB it is deleted and started again. It is not sent anywhere, but review it before sharing it.

## Limitations and common problems

- **The monitor's brightness does not change, only the overlay**: the monitor must have **DDC/CI** enabled in its OSD menu. Some adapters and docks (DisplayLink, some HDMI/KVM switches) do not pass DDC/CI through; in that case only the dark overlay is used.
- **Laptop with built-in panel**: it is controlled through WMI. If the graphics driver does not expose it, that panel only uses the overlay.
- **DDC/CI writes**: they only happen when the active monitor changes or when you touch the settings, never continuously.
- **Taskbar**: Windows may put the taskbar back on top for a second after you interact with it; the overlay recovers right away.
- **Exclusive fullscreen** (some games): the overlay cannot be drawn over that monitor, but that is exactly the monitor that stays lit; the others are dimmed as usual.
- **Games that minimize when the mouse moves or you click on another monitor**: that is the game's behavior, not Blinder's. The overlay lets clicks through, so clicking on a dimmed monitor acts on what is underneath.
- **Screenshots and recordings**: the dark overlay appears in them.
- **Special Windows screens** (UAC, lock screen): they are a different desktop and the overlay is not visible on them.

## Structure

```
Blinder.csproj        project (.NET, WinForms)
Program.cs            entry point, single instance, DPI
TrayApp.cs            tray icon, menu, global hotkeys
SettingsForm.cs       settings window
ThemeHelper.cs        light/dark theme for the settings window
BlinderEngine.cs      mouse tracking and dimming logic
FullscreenWatcher.cs  detection of fullscreen games and video
MonitorSlot.cs        one monitor: overlay + brightness
OverlayForm.cs        dark overlay window
HardwareBrightness.cs physical brightness (DDC/CI and WMI) on its own thread
MonitorEnumerator.cs  monitor detection
BlinderSettings.cs    persistent settings
StateStore.cs         recovery after an abrupt shutdown or an unplugged monitor
HotkeyWindow.cs       global hotkeys Ctrl+Alt+B and Ctrl+Alt+G
AutoStart.cs          start with Windows
AppPaths.cs           data folder and log (blinder.log)
TrayIcons.cs          icons drawn at runtime
NativeMethods.cs      P/Invoke
Assets\blinder.ico    application icon
build.ps1             build script
```
