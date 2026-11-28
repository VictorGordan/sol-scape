# SolScape · γαῖα ἐξ οὐρανοῦ

A lightweight tray application that brings part of the Solar system to your desktop wallpaper straight from the satellites around Earth.

- lives in the tray so it's out of sight
- can start automatically on boot-up
- only connects to the internet when it needs to download a new image or update
- NO annoying Windows notifications, no telemetry, no accounts
- a dozen or so MB of RAM, and no CPU between updates (a similar setup in Wallpaper Engine would consume hundreds of MB of RAM and 1-5% CPU usage)
- it's just a **cute** little app that's Greek themed (つ▀¯▀ )つ

## Sources

| Source | Satellite | Coverage | Notes |
|---|---|---|---|
| **Himawari** | Himawari-9 (successor of Himawari-8), 140.7° E | Asia and the Pacific | Real-time true colour full disk from NICT, without drawn-in shorelines. New image every 10 minutes. |
| **EUMETSAT Earth View** | Meteosat-12 (MTG-I1), 0° | Europe, Africa and the Atlantic | The imagery behind EUMETSAT's Earth View, from EUMETView. *GeoColour* (as in Earth View: daylight, with city lights at night) or *True colour* (daylight only). New image every 10 minutes. |

Both are geostationary, so each always shows the same side of the planet: Himawari's half is in night during the
European afternoon and evening, while Meteosat-12's GeoColour shows city lights at night.

| Source | From | Notes |
|---|---|---|
| **The Sun** | NASA Solar Dynamics Observatory (HMI, visible light) | The photosphere with its sunspots. Published every 15 minutes; SolScape refreshes it at most hourly, since it changes slowly. NASA's caption below the disk is masked away. |
| **The Moon** | NASA Scientific Visualization Studio | **A render, not a photograph**: the Moon as it looks at this hour (phase, libration and apparent size, which varies by about ±7% with its distance), made from Lunar Reconnaissance Orbiter maps. Refreshed every 2 hours. |

## Using it

The app lives hidden at the right of your taskbar in the tray. If the app is running, then the icon will be colorful, otherwise it will be greyed out.

<img width="179" height="80" alt="image" src="https://github.com/user-attachments/assets/288a8073-28c0-46bc-a83d-33fad32e543a" />


- **Left click** opens the settings.

<img width="627" height="601" alt="image" src="https://github.com/user-attachments/assets/e35e11e3-a491-4380-b288-1936fb27214c" />


- **Right click** shows the status, *Update now*, *Pause* and *Quit*.

<img width="261" height="168" alt="image" src="https://github.com/user-attachments/assets/3d987cdd-e018-4d3b-8947-3517827ddad3" />

## Network and privacy

- The only servers contacted are `himawari8.nict.go.jp`, `view.eumetsat.int`, `sdo.gsfc.nasa.gov` and
  `svs.gsfc.nasa.gov` (only those your screens use), over HTTPS (TLS 1.2 or newer, normal certificate checks), with a
  generic `SolScape/<version>` user agent. Redirects are refused, not followed.
- Each check opens a connection, asks for the newest image time (a few hundred bytes from NICT, about 1.6 KB from
  EUMETSAT, a header-only request to SDO, about 2 KB from NASA's Moon service) and, only if there's a newer image,
  downloads what your screen shows at the size it needs. Then the connections are closed.
- The Sun and the Moon come as whole images in a few fixed sizes; SolScape picks the smallest that's sharp enough.
  On a 4K screen that's about 3 MB for the Sun (at most hourly) and about 5 MB for the Moon (every 2 hours).
- Preview thumbnails are only fetched while the settings window is open, at most every 90 minutes.
- SolScape never looks for new versions of itself on its own. Only when you press **Check for a new version** in
  Settings › General (or open the version list there) does it go to GitHub (`github.com`, `api.github.com`, and its
  download hosts `objects.githubusercontent.com` / `release-assets.githubusercontent.com`), again over HTTPS only.
  An update is installed only if it's signed with SolScape's release key and the download matches its published
  checksum.
- Errors, if any, go to a local `error.log`. Nothing is ever sent anywhere.

The only network code is [src/SolScape/Sources/SecureHttp.cs](src/SolScape/Sources/SecureHttp.cs) for images and
[src/SolScape/Platform/AppUpdateClient.cs](src/SolScape/Platform/AppUpdateClient.cs) for updating the app.

## Files

| What | Where |
|---|---|
| Settings | `%APPDATA%\SolScape\settings.json` |
| Settings backed up before going back to an older version | `%APPDATA%\SolScape\backups\` |
| Rendered wallpapers, preview thumbnails, state, error log | `%LOCALAPPDATA%\SolScape\` |

Uninstalling (Settings › Apps) removes the app, its autostart entry and `%LOCALAPPDATA%\SolScape`. Your settings stay.

## Building from source

Needs the [.NET SDK](https://dotnet.microsoft.com/download) (8 or newer; the app targets .NET Framework 4.8, which ships
with Windows) and [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
winget install Microsoft.DotNet.SDK.10
winget install JRSoftware.InnoSetup
powershell -ExecutionPolicy Bypass -File build.ps1      # -> dist\SolScape-Setup.exe
```

```
src/SolScape/Core        settings, framing maths (pure logic, unit-tested)
src/SolScape/Sources     the image feeds and the HTTPS client
src/SolScape/Engine      update sessions: fetch, render, set wallpapers; preview thumbnails
src/SolScape/Platform    Win32/COM: per-monitor wallpaper API, monitors, power/session events, autostart
src/SolScape/UI          tray icon, settings window, theme
tests/SolScape.Tests     xUnit tests
installer/               Inno Setup script
release.ps1              publishes a signed release that installed copies can update to
tools/make_icon.py       draws assets/icon/solscape.ico
tools/new-release-key.ps1  creates the release signing key (once)
```

## Imagery credits

- Himawari-9: Japan Meteorological Agency, distributed by NICT (National Institute of Information and Communications
  Technology).
- Meteosat-12: © EUMETSAT, via EUMETView.
- The Sun: NASA/SDO and the HMI science team.
- The Moon: NASA's Scientific Visualization Studio ("Dial-a-Moon"), from Lunar Reconnaissance Orbiter data. A render.

SolScape downloads the images at run time for your own screens; it doesn't ship or redistribute any.
