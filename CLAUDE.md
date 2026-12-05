# Currents Wallpaper

Windows app that replaces the wallpaper with an **animated ASCII-art** rendering of Tame Impala's *Currents* album cover (purple grooves, red line, metal sphere, flow around the sphere).

## Goals
- Smooth animated ASCII rendering of the cover (24 fps by default). Only the red stream moves (line, around the sphere, trail); every other cell keeps the same character.
- Shown **behind the desktop icons**, icons stay clickable, on every screen.
- Low footprint: CPU < 1 %. Pauses when the session is locked, on battery, or while the active window covers the screen.
- Starts with Windows; tray icon (Pause, Start with Windows, Settings, Quit).

## Constraints
- Target: Windows 10/11 only.
- Rendering = the cover itself, exact colours. The image is **never** committed or shipped: `--cover=path`, else `assets/cover.jpg` in dev (git-ignored), else `%APPDATA%\CurrentsWallpaper\cover.jpg`, else downloaded from the iTunes Search API on first run (`CoverDownloader.cs`).
- No permanent change to the system wallpaper: restore the original state on exit.

## Conventions
- Code, commits and repository docs: English. Conversation with the user: French.
- Settings (fps, font, size, character ramp, dim/boost, speed, pauses) live in `%APPDATA%\CurrentsWallpaper\settings.json` (`Settings.cs`), written with defaults on first run. Do not hard-code them.
- Update this file when the stack, build commands or architecture change.

## Architecture
- `Program.cs`: arguments; `TrayContext` (one `WallpaperWindow` per screen, menu, pauses, rebuild when Explorer restarts — `TaskbarCreated` — or screens change, attachment check every 5 s).
- `Desktop.cs`: desktop hosting. "Raised" layout (24H2+, `Progman` has `WS_EX_NOREDIRECTIONBITMAP`): **layered** child of `Progman`, right below `SHELLDLL_DefView`, system `WorkerW` pushed below. Classic layout: child of the top-level `WorkerW`.
- `WallpaperWindow.cs`: WinForms window attached to the desktop, with a `WS_EX_NOREDIRECTIONBITMAP` child shown through DirectComposition.
- `DCompPresenter.cs`: Direct3D 11 + composition swap chain (Vortice). The CPU uploads one texel per cell (colour + glyph index); a pixel shader draws glyphs from an atlas.
- `AsciiRenderer.cs`: computes cells (two-phase flow-map advection); `Render(Graphics…)` is still used by `--snapshot`.
- `FlowField.cs`: velocity field (potential flow around the sphere, wake following the trail), zero outside the red stream.
- `CoverImage.cs`: loading, title removal, uniform upstream grooves, side fill (measured vanishing point).
- `Installer.cs`: per-user install (`%LOCALAPPDATA%\Programs\CurrentsWallpaper`, `HKCU\…\Run` key).

## Known issues
- Windows 11 24H2+/26H2: the desktop does **not** composite GDI or redirected DirectX content of a foreign window attached to `Progman` — only **DirectComposition** content (that is what Lively does through WebView2). WPF strips `WS_EX_LAYERED` by itself: do not use it for the attached window.
- Attach the window **after** `Show()` (otherwise WinForms re-parents it under its parking window) and without `WS_CLIPSIBLINGS`.
- `SendMessageTimeout(0x052C)` and attaching trigger `DisplaySettingsChanged`/`TaskbarCreated`: rebuild only when the screens or `Progman` really changed, otherwise it loops.
- Computer-use screenshots only show the app if `currentswallpaper.exe` is in the allow-list.
- Smart App Control: turned off by the user on the dev machine. Never try to bypass it.

## Commands
Solution: `CurrentsWallpaper.slnx`, project: `src/CurrentsWallpaper/` (net10.0-windows). GitHub: `melmasset/currents-wallpaper`.
- Build: `dotnet build`
- Run (dev): `dotnet run --project src/CurrentsWallpaper` (`--mode=window`: normal window for debugging; `--snapshot=f.png`: one 1920×1080 frame; `--noflow`)
- Publish: `dotnet publish src/CurrentsWallpaper -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish`
- Install / uninstall: `publish\CurrentsWallpaper.exe --install` / `--uninstall`
