# Local installer build

Latest Windows agent version: 0.3.17 / Lite 19; mobile launchers remain 0.3.7.
Lite 12 is also available as `DeckPanel-RadioFix-Lite12.exe`, built from
`installer/DeckPanel-WebPatch.iss` after the panel build. It only replaces
`radio.js`, `lite.html` and `index.html` in the standard installed 0.3.13 directory;
it checks that version, does not stop the agent or create another uninstall entry.
Its radio player remains connected to the DOM and explicitly calls load before
play when selecting a resource in the user gesture. Use `lite.html?ui=12`.
Always identify the executable path of the running agent before updating web
files: it serves `wwwroot` beside that executable, not necessarily Program Files.
The current local session runs `dist/StreamConsole-0.3.13-PC/DeckPanel.Agent.exe`;
its web files are updated directly there. Validate the served build label over HTTP.
Lite 14 selects the official direct Icecast MP3 for iOS 5–9 on HTTP pages:
`http://icecast-rian.cdnvideo.ru/voicerus`. The user confirmed smooth playback
of this source in native Safari controls on the actual iPad 2; the Lite 13 HLS
alternative was audible but stuttered. The connected player and gesture handling
stay the same. Scheduling and resume after speech use the same direct MP3.
HTTPS pages and other devices retain the agent's same-origin MP3 relay.
Use `lite.html?ui=16` to refresh the cached page and `radio.js?v=4`.
Lite 16 collapses the clock's four controls into one downward arrow; expanding
reveals the 44px lock, spoken-clock, radio and settings buttons in a 2×2 group.
Main uses a larger red fader cap, light rail and white ticks/numerals, a bold red
MAIN label and a larger mute button; the separate volume percentage is hidden.
All full-panel horizontal ranges and vertical channel faders now share the red
hardware cap, light rail and white scale, including microphone effects and monitors.
Both headers are more compact. Lite's duplicate voice/test buttons are removed;
voice remains in the clock menu. Channel paging uses synchronous touch handling
with synthetic-click suppression; mix controls and paging wrap into separate rows
on narrow screens. A one-page bank hides the pager. The full-panel clock iframe
uses the explicit UI revision to refresh its cache.
Collapsing controls retains radio and voice state.
Radio settings open in a scrollable overlay inside the clock tile.
`/radio-check.html` offers native controls for direct Icecast MP3, HLS and relay,
plus media-event/ready-state information for Wi-Fi-only device diagnostics.
Main supports internal Sinilink BLE volume with a per-user `sinilink.json` binding;
see `docs/SINILINK.md`. Lite 9 includes Main beneath both analog meters, the output
selector, compact controls and the full-height clock. Lite 10 fixes iOS 9 touch
activation of voice and displays activation failures. Lite 11 adds device-local
Sputnik radio and an editable daily 08:00 alarm with optional stop time. The .NET
suite has 543 tests. Radio uses the fixed `/api/radio/sputnik` relay (MP3 128 kbps,
44.1 kHz stereo), without recording or transcoding. Safari must receive a gesture
after each page load; the schedule is local to the browser and requires an open,
running page. Its settings gear is inside the clock's collapsed controls. Full-panel
radio lives in the parent page, so closing its clock iframe does not cut playback.
Run `node tests/smoke/radio.mjs` and the console UI fixture for regression checks.
All tools and generated Android files
are local under `.build-tools/` and `android/android/`; both are gitignored.

## Windows

0.3.15 adds the Studio theme, a unified Settings view, and the native screensaver.
See `docs/SETTINGS.md`. Build the panel first; the .NET agent now supplies authenticated
`settings_get`/`settings_set` commands and a current-user-only read-only saver pipe.
Do not copy this new web UI into an old running agent and expect the new settings
commands to work. Upgrade the full package.


1. `npm --prefix panel run check` and `npm --prefix panel run build`.
2. `dotnet test agent/DeckPanel.Tests/DeckPanel.Tests.csproj`.
3. `scripts/package-windows.ps1 -Version 0.3.17 -CertificateThumbprint <existing-local-certificate>`.
   The script uses separate publish folders and puts the native renderer and its
   complete runtime under `screensaver/`. Never overlay its DLLs onto the agent root:
   0.3.16 replaced System.Threading.AccessControl and System.CodeDom 10.0 with
   8.0 files, breaking sensors. All agent files and dependency versions are checked;
   the package's own sensor source is then sampled without opening a panel.
4. `.build-tools/inno/ISCC.exe /DAppVersion=0.3.17 /DSourceDir=..\dist\StreamConsole-0.3.17-PC installer/DeckPanel.iss`.
5. Sign `dist/DeckPanel-Setup-0.3.17.exe` with the existing local certificate.

Visual Studio C++ Build Tools and Windows SDK build the small native `DeckPanel.scr`
launcher. Only it is copied to System32. It resolves the installed `screensaver/`
renderer through Inno Setup's administrator-owned `InstallLocation`. The legacy
root `DeckPanel.Screensaver.scr` is also a launcher, preserving an existing Windows
selection. Obsolete root renderer app files are removed during installation.
The telemetry pipe explicitly uses the current user SID as its owner and ACL,
so the same user's normal saver can read an elevated agent. It is output-only;
the client checks server ownership and uses anonymous impersonation level.

Native rendering can be checked without showing a desktop window:
`DeckPanel.Screensaver.exe --render-test <absolute.png> 1920 1080`.
`--render-motion-test` also changes fixture signal/volume, advances 30 frames, and
writes a second image plus JSON pixel-difference counts for needle and Main.
Fixtures do not play audio or change the system clock. The 554 .NET tests include
two simultaneous saver clients, signal changes, Main volume, and unsubscription.
The package includes Lite 19. `node tests/smoke/lite-startup.cjs` checks legacy
entry routing, Home Screen mode, a missing settings script and visible startup
errors in an isolated browser. Actual iOS 9 Home Screen launch remains a device check.

The local DeckPanel certificate is self-signed; it is not a public CA certificate.
Building does not change the machine's certificate trust settings.

## Android

Use JDK 17 and Android SDK platform 34 / build-tools 34.0.0.

1. In `android/`: `npm ci`, `npx cap add android`, `npx cap sync android`.
2. `python apply_native.py`
3. `python prepare_package.py --version 0.3.7 --code 30700 --sdk <sdk-path>`
4. In `android/android/`: `gradlew.bat assembleDebug --no-daemon`.
5. Verify the output with `apksigner verify` and inspect the package with `aapt dump badging`.

This matches the repository CI: a locally signed debug APK for direct installation,
not a Play Store publication. Keep the local Android debug keystore for subsequent
updates signed with the same key. The launcher loads the full panel from the PC.

## iPad 2 / iOS 9

The Theos application targets armv7. Copy `ipad/` into the configured Theos build
directory in WSL and run `THEOS=~/theos make package FINALPACKAGE=1`.
The DEB installs through the jailbreak package manager. Optional IPA export uses
the same application under `Payload/DeckPanelPad.app`; it needs a suitable Apple
signing/provisioning workflow before installation without a jailbreak.

The IPA is not signed with an Apple distribution/development certificate. The
web UI, weather and meter updates are served by the Windows agent, so update that
agent as well as the mobile launcher.

For 0.3.8, verify that the published `wwwroot` includes `vintage-meter.js`
and `textures/vintage-meter-face.png`, plus `idle-clock.js`. These supply the
shared 30 fps meter and the 60-second idle clock in Lite. The full panel
uses the top lock button to open the clock; it stays visible until the lock
button inside the clock tile is pressed. Lite 6 uses native-size canvases,
no transformed scene and timer-based meter animation on iOS 9 Home Screen;
the ordinary web renderer retains requestAnimationFrame. Silent sockets are
reconnected after a bounded heartbeat timeout. Verify with `tests/smoke/idle-clock.mjs`,
`tests/smoke/volume-sync.mjs` and `tests/smoke/console-ui.cjs`.

Renderer revision 4 keeps the housing and dial on a static canvas and animates
only a small transparent needle layer. The clock also separates its static face
from its hands and seconds. Repeated mixer snapshots do not mutate unchanged
controls; covered controls are paused while the screensaver is visible.
Legacy Home Screen clients use a raster gear tile. Load `lite.html?ui=6` to
refresh the iPad shortcut's cached page; a mobile launcher rebuild is unnecessary.

Agent 0.3.8 gives each WebSocket client an independent bounded latest-value
queue. Slow clients cannot stall VU/metrics delivery to other devices, and sends
time out after five seconds. `WsSessionTests` checks coalescing, ordering,
unsubscribe and frozen sockets; the complete .NET suite has 497 passing tests.

## Spoken clock (0.3.9 / Lite 7)

Commit the generated `panel/public/speech/` assets alongside `speaking-clock.js`.
To regenerate them, install `edge-tts` in the local build environment, make ffmpeg
available and run `python scripts/build-clock-voices.py` before the panel build.
The script uses en-GB-RyanNeural and es-ES-AlvaroNeural at -20% rate, trims silence
and normalizes clips. Runtime playback uses the packaged MP3 files and Web Audio;
it needs no Python, synthesis service or additional OS voices on the device.

Local-time hours 08–22 are announced on the hour. Calendar-day parity reverses
English/Spanish each day. Weather follows at 08:00 and 20:00; wind retains one
decimal, temperatures and humidity are rounded to whole units. Missing/stale
weather is announced as unavailable. Preferences and the last announced local
hour are stored per origin; the embedded full-panel clock delegates to its parent
synchronously so a tap can unlock audio, without a second speaking engine.
Audio is opt-in through the button on each device and may need another tap after
relaunch. Foreground operation is required for reliable browser scheduling.

Checks: `node tests/smoke/speaking-clock.mjs`,
`node tests/smoke/spoken-clock-browser.cjs` and `node tests/smoke/console-ui.cjs`.
Open `lite.html?ui=7` after updating the Windows agent.

## RP5 forecast (0.3.10 / Lite 8)

HtmlAgilityPack parses the public hourly metric table (`forecastTable_1_3`). The
source never reads the sensor widget, daily extrema or Fahrenheit columns. Table
date colspans, the source timezone offset, midnight and year rollover determine
the selected forecast column. Missing current-hour data uses the nearest point
within 90 minutes. Unrecognised pages / invalid required cells retain the last
successful reading without updating its timestamp; there is no silent provider
fallback. Optional missing measurements remain null.

`weather.provider=auto` selects RP5 for the default Saratov coordinates and
Open-Meteo for other locations; explicit `rp5` uses `weather.rp5Url`, while explicit
`open-meteo` retains coordinate-based retrieval. Loading is every 15 minutes by
default, with a two-minute retry on error. The native app launchers need no rebuild.
Open `lite.html?ui=8` and verify the RP5 source label and forecast time after updating.
The .NET suite has 505 passing tests, including hourly column selection, metric
units, malformed/missing data, midnight/year rollover and source provenance.
