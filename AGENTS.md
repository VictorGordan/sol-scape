# AGENTS.md

Instructions for AI coding agents working in this repository. Keep tool-agnostic guidance here; CLAUDE.md imports this
file. README.md is for users and explains what the app does.

## What this is

SolScape: a Windows tray app (C#, WinForms, **.NET Framework 4.8**) that sets a live satellite image of the Earth as the
wallpaper, separately for each screen. Sources: Himawari-9 (NICT), EUMETSAT Earth View (Meteosat-12 via EUMETView),
the Sun (NASA SDO/HMI) and the Moon (a NASA SVS render, labelled as such in the UI and captions).
Built to be idle almost all the time. Its UI style follows the user's StandMate app (github.com/VictorGordan/stand-mate).

## Commands

The `dotnet` on PATH may be runtime-only. The SDK is the per-user one at `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`
(build.ps1 finds it).

- Everything (tests → publish to `build\app` → Inno Setup installer `dist\SolScape-Setup.exe`):
  `powershell -ExecutionPolicy Bypass -File build.ps1` (`-SkipTests` to skip tests)
- Build: `dotnet build src/SolScape/SolScape.csproj -c Release`
- Tests: `dotnet test tests/SolScape.Tests/SolScape.Tests.csproj -c Release`
- One test: `dotnet test tests/SolScape.Tests/SolScape.Tests.csproj -c Release --filter "FullyQualifiedName~FramingTests.Visible_ClipsToTheScreen"`
- Install for this user: `dist\SolScape-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES` (closes a running copy, restarts it in
  the tray)
- Render real wallpapers without touching the desktop (every source × preset × connected screen, plus `samples.log`):
  `SolScape.exe --render-samples <folder> [--sample-time 2026-11-20T03:00Z]`. Use a daytime `--sample-time` for
  Himawari when it's night over the Pacific.
- Screenshot the settings window (every page in the default theme, Screens and Theme in the others) without touching a
  running copy or saving settings: `SolScape.exe --ui-screenshots <folder>`.
- Test the app updater against a local feed: `SolScape.exe --update-url http://127.0.0.1:8765/latest.json` (see
  "Testing an update locally" below).
- Icon: `python tools/make_icon.py` (Pillow) rebuilds `assets/icon/solscape.ico` from `assets/icon/sun.png`. Keep it
  matching `UI/TrayIcons.Render`.

## Architecture

- **Framing** (`Core/Framing.cs`, pure, tested): every source delivers a square image with the disk centred, spanning
  `DiskFraction` of the side. A screen's settings resolve to a `Placement` (disk diameter and centre in screen pixels).
  From that come the square on screen, the visible part `dest` (whole pixels) and the matching source region `src`
  (0..1 fractions, computed from the rounded `dest`). Presets are recomputed per screen size. Custom framing is
  stored as % of screen height (size, down) and % of width (across).
- **Sources** (`Sources/`): `FetchLatest` is one tiny request (newest image time). `Render` downloads only `src`:
  - Himawari: 550 px tiles at levels 1/2/4/8/16/20; the smallest level ≥ the on-screen square is used. Tiles are drawn
    to pixel-snapped rects (`Framing.TileRect`) with `SourceCopy` + `TileFlipXY`, so there are no seams or dark lines.
    Product `D531106` has no coastlines. Never request NICT's `coastline` overlay.
  - EUMETSAT: WMS GetMap from `view.eumetsat.int/geoserver` in `EPSG:900003` (EUMETView's own
    `+proj=geos +h=35785831 +lon_0=0`, not in its capabilities but supported), bbox ±5,465,000 m, at exactly the
    screen size (server max 8192/side). Bbox axis order is east,north. Errors come back as HTTP 200 XML, which the
    content-type check catches. Layers: `mtg_fd:rgb_geocolour` (Earth View look) and `mtg_fd:rgb_truecolour`.
  - Sun (`SdoSource`): `sdo.gsfc.nasa.gov/assets/img/latest/latest_{512,1024,2048,4096}_HMIIC.jpg`, replaced in
    place; `FetchLatest` is a HEAD for Last-Modified. Disk centred, 3854/4096 px. NASA prints a caption under the disk:
    `MaskOutsideDisk` paints black outside the disk (engine and preview). `MinRefresh` 1 h.
  - Moon (`MoonSource`): `svs.gsfc.nasa.gov/api/dialamoon/<yyyy-MM-ddTHH:mm>` names the hour's frame (its links are
    http: rebuild them as https). Frames `…/frames/{1920x1080,3840x2160,5760x3240}_16x9_30p/plain/moon.NNNN.tif`
    (1.3/4.9/11 MB); the Moon is centred, the square is the frame height. Apparent size follows the distance
    (0.5193 px/arcsec at 1080 px); `DiskFraction` uses the mean, so the drawn size varies ±7%. `MinRefresh` 2 h.
  - `MinRefresh`: the engine treats a screen as unchanged until the newest image is that much newer than the shown one.
- **SecureHttp** is the only network code for images: HTTPS only, TLS 1.2+, host allow-list (the four hosts above),
  redirects refused, size limits. One instance per session, using its own connection group, which `Dispose` closes.
  Keep it that way: no background traffic besides wallpaper checks and settings-window thumbnails, and no telemetry.
- **App updates** (updating SolScape itself; "Update now" elsewhere means the wallpapers): `Core/AppUpdates.cs` (pure,
  tested: versions, GitHub host allow-list, RSA signature and SHA-256 checks), `Platform/AppUpdateClient.cs` (the only
  other network code: HTTPS/TLS 1.2+ to GitHub's hosts only, each redirect checked against that list, size limits),
  `AppUpdateController.cs` (state, shared with Settings › General). It runs only when the user presses "Check for a new
  version", "Install" or opens the version list: never check in the background. Before running setup, `TrayApp`
  writes `Core/UpdateHandover` (the old version and the open settings page) so the new copy says "Updated from …" and
  reopens Settings. Going back to an older version can first copy settings.json to `%APPDATA%\SolScape\backups\<version>`
  (`Core/SettingsBackup.cs`); a version at least that new merges the keys the older one dropped back in at startup.
- **Engine** (`Engine/WallpaperEngine.cs`): one session runs on a BelowNormal **STA** thread, since `IDesktopWallpaper`
  is COM. It enumerates monitors, checks each source's latest time, and skips screens whose
  (source, image time, signature) is unchanged. `state.json` persists this, so a restart doesn't re-download. Changed
  screens are rendered at their exact size to a PNG in `%LOCALAPPDATA%\SolScape\wallpapers` (a new name each time, so
  Windows notices) and set per monitor. The engine remembers each screen's previous wallpaper and restores it when the
  screen is set to Off.
- **TrayApp**: one WinForms timer for the next check, with nothing polling in between. `SystemWatcher`, a hidden
  top-level window, delivers lock/unlock, display on/off (power setting notification), resume and `WM_DISPLAYCHANGE`.
  Sessions are skipped while paused, locked, displays off, fullscreen, on battery saver, or offline. Failures back off
  2/5/10 min. Memory is trimmed after sessions and after the settings window closes.
- **UI**: everything is built in code and DPI-scaled by `Ui.S()` (per-monitor v2). The settings window edits *drafts*
  of screen configs, which are committed by Apply. Never rebuild a page (dispose controls) from inside one of its
  controls' own event handlers. Defer with `BeginInvoke` or update controls in place. Don't make COM calls (e.g.
  `Monitors.Enumerate`) while handling input-synchronous messages like `WM_DPICHANGED` (RPC_E_CANTCALLOUT_ININPUTSYNCCALL);
  defer them too.
- **UI controls** (`UI/Controls.cs`): `RoundButton` (buttons and sidebar items, rounded, owner-drawn so a selected item
  is filled, never just outlined), `NumberBox` (−/+ drawn in the box) and `TextBlock` (all text on pages: wrapped with
  a 1.5 line height and no GDI padding, so titles, labels and paragraphs share one left edge). Type scale in `Ui`:
  title 24, section 16, body 13, notes 12 px. Every box has `Ui.Radius` corners. `DropDown` replaces ComboBox (its
  list opens as a continuation of the box). Longer explanations go in an `InfoIcon` (ⓘ) beside what
  they explain, not in paragraphs on the page; its `InfoBubble` is drawn inside the window on hover. Text in boxes is
  shifted by `TextMetrics.CenterOffset`, because GDI's
  line box puts it visibly low; numbers in badges use `Theme.DrawCentered`.
- **DPI**: per-monitor v2 needs both the manifest *and* the `DpiAwareness` key in App.config. Without the latter,
  WinForms on .NET Framework never raises `DpiChanged`, and the window keeps the old monitor's layout in a resized frame.
- **Taskbar colour**: every theme (the default too) gives the settings window its own AppUserModelID with a themed .ico
  (`Platform/TaskbarIdentity.cs`, `UI/AppIcon.cs` → `%LOCALAPPDATA%\SolScape\icons`). A theme change recreates the
  window handle, because the taskbar only reads the identity when a window appears.
- `ScreenConfig.Signature` plus the screen size (plus work area with a caption) decide whether a screen is re-rendered.
  Add any new look-affecting setting to it.
- **Default theme**: `ThemeIds.Default` (Terracotta, burnt sienna #B85A36). If it changes, also change
  `tools/make_icon.py`'s colours and rebuild `solscape.ico`, and keep that palette first in `Palette.All`.

## Design rules

- Greek theme, restrained: palette names with their Greek words (Palatino Linotype italic), the sidebar subtitle
  "γαῖα ἐξ οὐρανοῦ", one faint meander along the bottom of the sidebar (border to border, as tall as that subtitle).
  No mythology clip-art or Greek-looking fonts for UI text.
- No AI-generated art or sounds; the app has no sounds. The logo is the user's own drawing, `assets/icon/sun.png`
  (1024 px, black on transparent, metadata stripped). It's embedded and tinted per theme by `UI/TrayIcons.Render`
  (rounded square in the accent, sun in the theme background colour, sun spanning 80%). `tools/make_icon.py` makes
  the exe's `solscape.ico` from it the same way, in the default theme (Terracotta). Never redraw or alter the drawing itself.
- Settings JSON: the serializer doesn't run constructors, so new fields must default to zero/false/null or be filled
  in `Normalize()`.

## Releasing an update

Only release when the user asks for it. Pushing and publishing are public and hard to undo, so confirm the version
number and the release notes with the user first.

### Requirements (check, don't redo)
- Release signing key: `%USERPROFILE%\.solscape\release-key.xml` (its own key, not StandMate's). Its public half is
  compiled in as `src/SolScape/Platform/ReleaseKey.cs`.
  - Never commit, print or copy the private key.
  - Never regenerate it with `tools/new-release-key.ps1 -Force`. A new key makes every installed copy reject future
    updates, and users would have to reinstall manually.
  - If the key is missing, stop and ask the user to restore it from their backup.
- `<UpdateRepo>` in `src/SolScape/SolScape.csproj` must be the real GitHub `owner/repo`. The placeholder
  `OWNER/sol-scape` disables updates, and `release.ps1` refuses to run with it.
- The repository must be public: installed copies download releases without signing in, and GitHub answers 404 for
  a private repository's releases.
- The GitHub CLI must be installed and signed in (`gh auth status`). If it isn't, ask the user to run `gh auth login`
  themselves, because it's interactive.

### Steps
1. **Bump `<Version>`** in `src/SolScape/SolScape.csproj` (MAJOR.MINOR.PATCH). It's the single source; the installer
   gets it from `build.ps1`. Settings are kept on every update; `state.json` makes the new copy skip screens that are
   already up to date.
2. **Run the tests:** `build.ps1` runs them too.
3. **Commit and push** the version bump, so the release tag points at the released code.
4. **Publish:** `powershell -ExecutionPolicy Bypass -File release.ps1 -Notes "<one or two plain sentences>"`.
   - It builds `dist\SolScape-Setup.exe`, writes `dist\latest.json` (version, URL, SHA-256, size, notes) and signs it
     into `latest.json.sig`.
   - It then creates the GitHub release `vX.Y.Z` with those three files.
   - The app reads `https://github.com/<UpdateRepo>/releases/latest/download/latest.json`, so the newest release must
     always contain all three files.
   - Going back to an older version (Settings › General › version list) reads `releases/download/vX.Y.Z/latest.json`
     (+ `.sig`) of that release. Don't delete or replace old releases' files, and keep tags as `vX.Y.Z`.
5. **Tell the user** the release URL.

### Testing an update locally (no GitHub)
1. Build a throwaway newer version. Temporarily bump `<Version>` and restore it afterwards. Edit the csproj without
   adding a UTF-8 BOM, which PowerShell 5.1's `Set-Content -Encoding utf8` adds.
2. Run `release.ps1 -Local -BaseUrl http://127.0.0.1:8765`.
3. Copy `dist\SolScape-Setup.exe`, `latest.json` and `latest.json.sig` to a scratch folder, and serve it with
   `python -m http.server 8765 --bind 127.0.0.1 --directory <folder>`.
4. Run the installed older app with `--update-url http://127.0.0.1:8765/latest.json`, then use Settings › General.
   - The signature check still applies. Plain `http` is accepted only for loopback addresses.
5. Afterwards, reinstall the real current version so the user isn't left on the throwaway build.

## UI testing

The user may be at the PC. Don't move or click the real mouse. Find buttons with UI Automation and send `BM_CLICK`
(`0xF5`) to their window handle, or capture windows with `PrintWindow`.
