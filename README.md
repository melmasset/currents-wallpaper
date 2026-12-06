# Currents Wallpaper

Animated wallpaper for Windows: the cover of Tame Impala's album *Currents* turned into **full-colour ASCII art**, with the red stream flowing around the metal sphere. It runs **behind the desktop icons** (which stay clickable), on every screen.

![Currents Wallpaper in action](currents-preview.gif)



- Only the red stream moves (the line, around the sphere, the trail); the rest of the picture stays still.
- Very light: about 0.5 % CPU; the characters are drawn by the GPU.
- Pauses automatically when the session is locked, on battery, or while the active window is maximised / full screen.
- Starts with Windows; tray icon with Pause, Start with Windows, Settings and Quit.
- Works on Windows 10 and Windows 11, including 24H2 / 25H2 / 26H2 (new "raised" desktop).

> **The album cover is not included in this repository** (it is copyrighted). On first run the app downloads the official artwork from Apple's public iTunes API, so there is nothing to look for. You can also use your own copy (see [Use your own cover](#use-your-own-cover)).

---

## Installation guide

### 1. Requirements

- Windows 10 or 11, 64-bit.
- **.NET 10 Desktop Runtime** (x64): <https://dotnet.microsoft.com/download/dotnet/10.0> → *.NET Desktop Runtime* → *Windows x64*, or in one command:
  ```powershell
  winget install Microsoft.DotNet.DesktopRuntime.10
  ```
- A Direct3D 11 capable GPU (any recent graphics card, integrated ones included).
- An internet connection on first run (to download the cover).

### 2. Install the app

#### Option A: download the executable (easiest)

1. Open the **[Releases](../../releases)** page and download `CurrentsWallpaper.exe`.
2. Open PowerShell in the download folder and run:
   ```powershell
   .\CurrentsWallpaper.exe --install
   ```
   The app is copied to `%LOCALAPPDATA%\Programs\CurrentsWallpaper`, added to Windows startup, downloads the cover and starts.

> The executable is not signed: Windows SmartScreen may show "Windows protected your PC". Click *More info* → *Run anyway*. If **Smart App Control** is on, it may block the executable; in that case build the app yourself (option B), or decide for yourself whether to turn Smart App Control off in *Windows Security*.

#### Option B: build from source

1. Install the **.NET 10 SDK**: `winget install Microsoft.DotNet.SDK.10`
2. Clone and publish:
   ```powershell
   git clone https://github.com/melmasset/currents-wallpaper.git
   cd currents-wallpaper
   dotnet publish src/CurrentsWallpaper -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
   ```
3. Install:
   ```powershell
   .\publish\CurrentsWallpaper.exe --install
   ```

### 3. Check

Minimise your windows (`Win + D`): the animated cover is behind the icons. A *Currents Wallpaper* icon sits in the notification area (next to the clock, possibly under the `^` arrow).

If the cover could not be downloaded (no connection), a notification says so: see [Use your own cover](#use-your-own-cover), then restart the app.

---

## Usage

Right-click the tray icon:

| Menu | Effect |
|---|---|
| Pause | Freezes the animation |
| Start with Windows | Turns automatic start on / off |
| Settings… | Opens `settings.json` |
| Quit | Closes the app and brings back your usual wallpaper |

### Settings

File `%APPDATA%\CurrentsWallpaper\settings.json` (created on first run). Restart the app after editing it.

| Key | Default | Purpose |
|---|---|---|
| `Fps` | `24` | Frames per second (1–60) |
| `FontName` | `"Consolas"` | Monospace font of the characters |
| `FontSize` | `6` | Font size: smaller = more characters = finer picture |
| `Ramp` | `" .'`^\",:;Il!i><~+_-?][}{1)(\|\\/tfjrxnuvczXYUJCLQ0OZmwqpdbkhao*#MW&8%B@$"` | Characters from lightest to densest |
| `BackgroundDim` | `0.5` | Brightness of each cell's background (0–1) |
| `GlyphBoost` | `1.35` | Brightness of the characters |
| `FlowSpeed` | `1` | Speed of the flow |
| `PauseOnBattery` | `true` | Pause on battery |
| `PauseWhenCovered` | `true` | Pause while the active window covers the screen |

### Use your own cover

Save a square image of the *Currents* cover (JPG or PNG, 1200×1200 or more) as `%APPDATA%\CurrentsWallpaper\cover.jpg` (`Win + R`, type `%APPDATA%\CurrentsWallpaper`). It replaces the downloaded one. You can also pass `--cover=path`.

### Command-line options

| Option | Effect |
|---|---|
| `--install` / `--uninstall` | Install (copy + start with Windows) / uninstall |
| `--cover=path` | Use another cover image |
| `--mode=window` | Show in a normal window (debugging) |
| `--snapshot=image.png` | Save one 1920×1080 frame and exit |
| `--noflow` | Still picture, no flow |

---

## Uninstall

```powershell
& "$env:LOCALAPPDATA\Programs\CurrentsWallpaper\CurrentsWallpaper.exe" --uninstall
```

This removes automatic start, closes the app and deletes the program folder. Your settings and the cover stay in `%APPDATA%\CurrentsWallpaper` (delete it by hand to remove everything). Your Windows wallpaper is never modified.

---

## Troubleshooting

- **Nothing behind the icons**: check that the tray icon is there and *Pause* is not ticked. Another animated-wallpaper app (Lively, Wallpaper Engine…) may sit in the same place: close it.
- **The animation is frozen**: that is the automatic pause (active window full screen, battery, locked session). Turn `PauseOnBattery` / `PauseWhenCovered` off if needed.
- **After Explorer restarts** or the screens change, the wallpaper rebuilds itself within a few seconds.
- **Error log**: `%TEMP%\currents.log`.

---

## How it works

- **Desktop hosting** (`Desktop.cs`): on Windows 11 24H2+, the icons (`SHELLDLL_DefView`) and the wallpaper (`WorkerW`) are children of `Progman`, which has no redirection surface any more. The app's window becomes a *layered* child of `Progman`, right below the icons. On older versions it becomes a child of the `WorkerW` created by message `0x052C`.
- **Display** (`DCompPresenter.cs`): on the new desktop only **DirectComposition** content of foreign windows is composited (neither GDI nor classic DirectX). Frames therefore go through a Direct3D 11 composition swap chain; the CPU sends one value per cell (colour + character) and a pixel shader draws the characters from an atlas.
- **Animation** (`AsciiRenderer.cs`, `FlowField.cs`): two-phase flow-map advection over a velocity field = potential flow around the sphere + a wake that follows the trail, zero outside the red stream.
- **Picture** (`CoverImage.cs`): title removal, uniform grooves upstream, sides extended for 16:9 screens along the vanishing point measured on the cover.
- **Cover** (`CoverDownloader.cs`): fetched from the iTunes Search API on first run when no local copy exists.

Stack: C# / .NET 10, WinForms, [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) (Direct3D 11, DXGI, DirectComposition).

*Currents* artwork © its respective owners. This project is not affiliated with Tame Impala or their label.
