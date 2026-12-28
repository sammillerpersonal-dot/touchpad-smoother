# Touchpad Smoother

Smoother cursor motion for Windows Precision Touchpads on high-refresh displays.

Many built-in touchpads report their position about 125 times a second (once every 8 ms). On a 120–240 Hz display, some frames get no new cursor position, so the cursor can look choppy or floaty even when the touchpad is working normally. Touchpad Smoother takes over those touchpad moves and glides the cursor between reports, so every refresh shows fresh movement.

**中文说明：** [README.zh-CN.md](README.zh-CN.md)

- **Touchpad only.** Mouse movement is passed through to Windows; this app does not smooth or delay your mouse. (See [Known limits](#known-limits) for the 90 ms overlap case.)
- **Smoothest** adds about 10 ms of lag and gives fully even motion. **Lower lag** adds about 5 ms, predicts a little ahead, and can overshoot a few pixels when you stop suddenly.
- **Sync to screen refresh** (on by default) places the cursor for each screen refresh and adds about 1.5 ms.
- No driver, no administrator rights, no network access. Exit from the tray and Windows is back to normal.

Tested on the built-in Precision Touchpad of a Lenovo Legion laptop (ELAN touchpad) with a 240 Hz display.

## Requirements

- Windows 10 or 11. .NET Framework 4.x, PowerShell 5.1 and the C# compiler that ships with Windows are already present.
- A Windows Precision Touchpad. The app listens for HID digitizer touch-pad reports (usage page `0x0D`, usage `0x05`). Older touchpads that use vendor-specific drivers may not expose these reports and will not be smoothed.
- For smoothing to run: **"Enhance pointer precision" off** and **pointer speed at the middle notch** (Settings > Bluetooth & devices > Mouse). With other settings Windows moves the cursor in fractions of a pixel, so Touchpad Smoother steps aside rather than fight it. The touchpad's own speed and acceleration settings are separate and are not changed.
- The app smooths only on monitors with the same display scaling as your main monitor. On a monitor with a different scale, movement is left to Windows.

## Download

Get the latest version from the **[Releases page](https://github.com/sammillerpersonal-dot/touchpad-smoother/releases/latest)**. It has two options.

**Option A: `TouchpadSmoother.exe` (easiest)**

- Download it and double-click. A tray icon appears.
- The .exe isn't code-signed, so Windows SmartScreen will warn you. Click "More info", then "Run anyway".
- If **Smart App Control** is on, Windows may block unsigned .exe files outright. Use option B instead.

**Option B: script version (works with Smart App Control)**

1. Download `touchpad-smoother-<version>.zip` from the release, or clone this repo, and extract it.
2. Unblock the files, or PowerShell will refuse to run the script. In PowerShell, inside the folder:
   ```powershell
   Get-ChildItem -Recurse | Unblock-File
   ```
3. Double-click **`Start Touchpad Smoother.cmd`**. A tray icon appears after about a second.

   This launcher compiles the C# source in memory each time it starts, so there's no .exe to block.

To build the .exe yourself, run `build.cmd`. It produces `out\TouchpadSmoother.exe`.

## Use it

- The tray icon shows the state: green means on, grey means off, orange means paused because a fullscreen app is in front. Hover over it to see the state and the estimated touchpad report rate (for display only).
- Right-click the icon for options: Smoothest or Lower lag, Sync to screen refresh, Start with Windows, and Exit. Double-click it, or press **Ctrl+Alt+Shift+M**, to turn smoothing on or off. If another app already uses that hotkey, the menu and the startup message say so.
- **Pause in fullscreen apps** is on by default, so games are left alone. If the icon turns orange on a normal window (a maximized window can count as fullscreen, for example with an auto-hide taskbar), untick that option.
- **Start with Windows** adds a startup entry that points at the folder you ran it from. If you move the folder, turn it off and on again.
- Settings are stored in `HKCU\Software\TouchpadSmoother`.
- If Windows rejects the touchpad Raw Input registration, a tray balloon warns you and a short diagnostic is written to `%LOCALAPPDATA%\TouchpadSmoother\diag.log`.

## How it works

- A low-level mouse hook (`WH_MOUSE_LL`) catches cursor moves. A hidden Raw Input window listens for Precision Touchpad HID reports (digitizer page `0x0D`, touch pad usage `0x05`). A move is taken over only if a touchpad report arrived within the last 90 ms; otherwise it is passed through to Windows unchanged.
- Taken-over moves are added to a target position. A render thread places the cursor along the path between recent reports, about one report interval behind (half in Lower lag mode). It sends those steps through Windows' own input queue (`SendInput`, absolute), so they stay in order with real input.
- **Sync to screen refresh** (on by default): it waits for each refresh of the monitor the cursor is on (`D3DKMTWaitForVerticalBlankEvent`) and places the cursor about 2 ms before the next refresh. Every frame then moves by the right amount for its time. It adapts to any refresh rate. If refresh signals stop (remote desktop, some drivers), it falls back to a 1000 Hz timer by itself. Costs about 1.5 ms of extra lag; untick it in the menu to compare.
- The report interval is measured as you go, so it adapts to the touchpad. The touchpad's own acceleration is applied by Windows before the app sees cursor positions, so smoothing happens on top of it.
- It does not raise the hardware report rate; it interpolates between reports.

## Tests

`src/Tests.cs` has two tests:

- **Offline:** checks the smoothing math with simulated 90, 125 and 250 Hz touchpad reports, and checks the 90 ms touchpad recency gate.
- **`--live`:** drives the real cursor on the main screen with simulated touchpad moves, and checks that mouse moves are passed through untouched. Keep your hands off the mouse and close any other running copy first; if the real mouse moves, the run is marked INVALID. This test is sensitive to display scaling and is a developer diagnostic, not a stable automated gate.

```powershell
powershell -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\run-tests.ps1
powershell -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\run-tests.ps1 -Mode --live
```

Latest offline result: **PASS**. Simulated 125 Hz touchpad input, sampled at 185 fps:

| 125 Hz input | Frames with no movement | Step unevenness (CV) |
|---|---:|---:|
| Raw | 52 of 159 | 0.70 |
| Smoothest | 0 of 159 | 0.16 |
| Lower lag | 0 of 159 | 0.20 |

The 90 Hz and 250 Hz cases pass too, as does the touchpad recency gate.

## Known limits

- **Software smoothing, not a polling-rate boost.** It adds about 5–10 ms of lag (plus about 1.5 ms with refresh sync). Lower lag can overshoot a few pixels when you stop suddenly. Buffered movement drains over a few milliseconds after your finger stops.
- **Precision Touchpads only.** A touchpad that does not expose the standard HID touch-pad reports is not detected and will not be smoothed.
- **90 ms overlap:** a mouse move that arrives within about 90 ms of the last touchpad report can be treated as a touchpad move and smoothed. The reverse is not true. If you switch between touchpad and mouse rapidly, expect a tiny transition window.
- **Whole-pixel pointer settings required.** With pointer acceleration on or pointer speed away from the middle notch, or on a monitor scaled differently from the main one, the app steps aside. See [Requirements](#requirements).
- Only cursor movement is changed. Clicks, two-finger scrolling and Precision Touchpad gestures are handled by Windows as usual.
- Windows running as administrator: if Windows blocks the smoothed moves over such a window, the app falls back to placing the cursor directly. Not well tested.
- With Sync to screen refresh off, the cursor can travel up to about 1–2% further than the touchpad moved. Synced mode sends far fewer moves, so this rarely happens.
- Games that read raw mouse input are unaffected by the smoothing. Games that use the Windows cursor are affected, which is why it pauses in fullscreen apps by default.

## Files

- `src/Core.cs` has the smoothing math, touchpad gating and the hook engine.
- `src/App.cs` has the tray app and the Raw Input touchpad listener.
- `src/Tests.cs` has the tests.
- `TouchpadSmoother.ps1` and `Start Touchpad Smoother.cmd` are the launcher.
- `build.cmd` builds the optional .exe.
- `run-tests.ps1` runs the tests.

## Credits and license

Touchpad Smoother is built on [Cursor Smoother](https://github.com/7amoody1985/cursor-smoother) by 7amoody1985, used under the MIT License. The low-level hook interpolation engine, screen-refresh synchronization and the original test harness come from that project.

This project adds Precision Touchpad detection and gating, removes the all-device mode, and adds the touchpad-first UI, tests, documentation and packaging.

Thanks also to [Touchpad Booster](https://github.com/SunGoat1001/touchpad-booster) by SunGoat1001 for publicly demonstrating a Raw Input approach to telling Precision Touchpad input apart from mouse input. Touchpad Smoother's touchpad listener is its own implementation for the Cursor Smoother engine and includes no code from Touchpad Booster.

MIT. See [LICENSE](LICENSE).
