# Edge Light for Windows

[Українська](README.md) · **English**

A glow frame around the edges of the screen while the camera is in use — like Edge Light on macOS.
During a video call the frame softly lights the face from the edges of the monitor,
does not block clicks and does not show up in screen sharing.

![Frame preview on the desktop](docs/design/preview-1_50(2).png)

## Features

- **Automatic during a call.** The frame turns on when the camera is really streaming.
  The signal is the camera only: a call with the camera off does not turn the frame on.
- **Width 10–90 px in steps of 10**, color temperature 2000–6500 K with a color scale,
  intensity 0–100 %.
- **Multiple monitors.** A list of screens with their resolution, a choice of which ones
  to draw on; different DPI and different resolutions are supported.
- **A "window" around the cursor** to see what is under the frame.
- **Does not show up in screen sharing.** Viewers see a clean screen, while the owner sees
  the frame on their own monitor (Windows 10 2004+).
- **Tray.** The program lives in the system tray: minimizing hides the panel, while the frame
  and camera detection keep running. Double-click the icon to bring the panel back.
- **Always in autostart.** At sign-in the program starts on its own, minimized
  to the tray. There is no separate switch: without it the program would not see the call.
- **Remembers everything by itself.** Width, temperature, intensity, language and the screen
  selection are written to a file right after a change. There is no "Save" button.
- **Single instance.** A second launch does not add a second tray icon — it just
  shows the panel of the copy that is already running.
- **Silent updates.** The program checks GitHub releases by itself, downloads a new
  `EdgeLight.exe` in the background and swaps the file on exit. No dialogs
  or text in the interface.
- **Ukrainian and English** with a switch in the panel.
- **Captures nothing.** The camera is not opened, the microphone is not listened to,
  and no image is sent anywhere.

## Requirements

- Windows 10 2004+ or Windows 11 (for hiding the frame from screen sharing).
- [.NET 8 SDK](https://dotnet.microsoft.com/download) — for building from source.
  The ready `.exe` is self-contained; no separate runtime is needed.

## Installation

The ready installer sets the program up as a normal Windows app: a shortcut
in the Start menu, an entry in "Apps & features", the uninstaller `unins000.exe`.
Administrator rights are not needed — everything goes into `%LOCALAPPDATA%\Programs\Edge Light`.
This is deliberate: the silent update replaces the exe in the program folder, and that is
impossible in `Program Files` without admin rights.

1. Download `EdgeLight-x.y.z-setup.exe` from
   [releases](https://github.com/Demetrius24/windows-edge-light/releases).
2. Run it and click "Next".

Silent updates work for the installed copy too: the program replaces
its own exe with the newer version, no installer is needed for that.

Building the installer (requires [Inno Setup 6](https://jrsoftware.org/isdl.php)):

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File installer/build.ps1
```

The result is `dist/EdgeLight-<version>-setup.exe`. The version comes from the exe,
that is, from `src/EdgeLight.App/EdgeLight.App.csproj`.

## Build and run

```bash
dotnet build src/EdgeLight.App
dotnet run --project src/EdgeLight.App
```

Publishing as one self-contained file:

```bash
dotnet publish src/EdgeLight.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/EdgeLight
```

## Tests and diagnostics

```bash
# 8 debounce scenarios on synthetic snapshots and a manual clock
dotnet run --project tests/EdgeLight.CameraSpike.Tests

# CLI for checking camera detection
dotnet run --project src/EdgeLight.CameraSpike -- watch --source mf
dotnet run --project src/EdgeLight.CameraSpike -- snapshot --source mf
dotnet run --project src/EdgeLight.CameraSpike -- matrix
```

Off-screen checks without a live display:

```bash
dotnet run --project src/EdgeLight.App -- --render %TEMP%\edge-light
dotnet run --project src/EdgeLight.App -- --overlay-probe %TEMP%\edge-light-overlay.txt
```

`--render` draws PNGs of the frame and brightness profiles, `--overlay-probe` checks the
overlay rectangles on each monitor (DPI, resolution, exclusion from capture).

The log and settings live in `%LOCALAPPDATA%\EdgeLight`: `edge-light.log`
(start, camera state, updates, errors) and `settings.json`.

## How a call is detected

- **Main source — Media Foundation Sensor Activity** (`IMFSensorActivityMonitor`):
  the system itself reports which process holds the camera and whether it is really
  streaming frames (`GetStreamingState`). The camera is not opened.
- **Additional source** — `HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam`
  for older Windows builds where the registry still writes usage timestamps.
- **The microphone is not used.** WASAPI sessions remain only as diagnostics
  (`--source audio`) in the spike CLI.

Details — in [docs/spike-camera-detection.md](docs/spike-camera-detection.md).

## Structure

| Path | What it does |
| --- | --- |
| `src/EdgeLight.App` | WPF panel, overlay, frame rendering |
| `src/EdgeLight.Core` | Camera detection, contracts and shared logic |
| `src/EdgeLight.CameraSpike` | CLI for exploring detection (watch/snapshot/matrix) |
| `tests/EdgeLight.CameraSpike.Tests` | Debounce scenarios |
| `docs/design` | Glow specification, design system, previews |

## Known limitations

- Hiding the frame from screen sharing works only on Windows 10 2004+;
  on older builds the frame stays visible.
- With no camera on the machine, automatic mode will never turn on.

## License

[MIT](LICENSE) © 2026 Dmytro.

The wallpaper in the preview (`src/EdgeLight.App/Assets/wallpaper.jpg`) is a generated
image in Windows 11 style, not original Microsoft wallpaper.
