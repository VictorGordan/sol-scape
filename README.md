# SolScape · γαῖα ἐξ οὐρανοῦ

A lightweight tray application that brings part of the Solar system to your desktop wallpaper straight from the satellites around Earth.

- lives in the tray, out of sight
- starts together with Windows
- only connects while fetching a new image, then disconnects
- no telemetry, no accounts
- a dozen or so MB of RAM, and no CPU between updates (a similar setup in Wallpaper Engine would consume hundreds of MB of RAM and 1-5% CPU usage)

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

The icon in the tray, next to the clock, is a black sun on the theme's colour (grey while updates are paused).

- **Left click** opens the settings.
- **Right click** shows the status, *Update now*, *Pause* and *Quit*.

### Screens

All your screens are drawn in their real arrangement, each previewing its settings. Click one, then choose:

- **View**: Himawari, EUMETSAT Earth View, the Sun, the Moon, or *Off* (SolScape leaves that screen alone and puts
  back the wallpaper it had before).
- **Framing**:
  - *Whole Earth* (or *Sun*, *Moon*): the full disk with a little space around it
  - *Fill*: the disk as wide as the screen (the poles run off the top and bottom)
  - *Horizon*: a huge Earth whose edge arcs across the lower part of the screen
  - *Custom*: your own **size** (the Earth's diameter, in % of the screen's height) and position (**across** in % of
    the screen's width, **down** in % of its height). Editing a number turns a preset into Custom.
- **Caption**: the satellite and the image's time, small, in a corner.

Changes are previewed straight away and take effect when you press **Apply**. *Use on all screens* copies one
screen's choices to the others; each is still rendered at its own resolution.

### Screen Updates

SolScape checks for a newer image every 10 minutes (adjustable). It waits while the PC is locked, the displays are off,
updates are paused, a game or other fullscreen app is running, or battery saver is on (the last two can be allowed).

**Lossless downloads from EUMETSAT** (off by default) fetches PNG instead of JPEG. On a 4K screen each new image
is then about 7 MB (Whole Earth) to 18 MB (Fill) instead of 0.6 to 1.3 MB: with a new image every 10 minutes, roughly
1 to 2.6 GB a day per screen instead of 80 to 190 MB. Smaller screens use proportionally less. Himawari is always
lossless (PNG tiles).

**Keep wallpapers at full quality** (on by default): Windows re-encodes every wallpaper as a JPEG at quality 85,
which shows as banding in the dark of space. SolScape raises that to 100 for your account
(`HKCU\Control Panel\Desktop\JPEGImportQuality`). Turning the option off puts Windows' default back.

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
