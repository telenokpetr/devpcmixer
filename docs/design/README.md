# Stream Console design

Reference: Hercules Stream Control software, user manual pp. 24–29.
Source: https://ts.hercules.com/download/streaming/Manuals/STREAM200XLR/Hercules-Stream-200-XLR_user_manual.pdf

`stream-console-reference.png` was generated with the built-in ImageGen tool.
Prompt: redesign DeckPanel around Hercules Stream Control software: charcoal workspace,
violet accents, left navigation, four channels, paired Creator/Audience indicators,
rotary controls, mode controls to the right and four action pads underneath. Large
touch targets, Russian navigation, no Hercules logos or long vertical faders.

Implementation:
- Shared web interface (Windows, browser, Android): `panel/src/console.css`, `Encoder.svelte`.
- Legacy iPad interface: `panel/public/lite.html`, ES5 and prefixed flex for iOS 9.
- Android connection screen, native widgets and configuration screens: `android/`.
- Windows native mini mixer: `agent/DeckPanel.Agent/Widget/MiniMixer.cs`.

C/A bars show configured volume levels, not separate stereo measurements. The
web panel also retains the real VU stream next to its encoder. Drag an encoder
vertically; keyboard arrows change by 2, Shift+arrow by 10, Home/End select 0/100.

Visual checks use an isolated mock agent and do not execute actions on the PC:
`node tests/smoke/console-ui.cjs` (requires Playwright and Chrome on Windows).
Screenshots `console-*.png` show the implemented UI with fixture data, not ImageGen.
`node tests/smoke/lite-regressions.mjs` checks legacy client regressions.

The new web UI is served by the Windows agent. Updating the iPad DEB alone does
not update that page: update the agent's wwwroot as well.

## 0.3.4

Added a separate amber Sliders scheme, keeping Stream Console rotary controls.
The action editor now has one scrolling body and a pinned footer; its height
also respects the large UI zoom setting. A real default-output endpoint peak
is sent as `vu.levels.master` and drives the analog meter (scale -60…0 dBFS).
Missing measurements are shown as unavailable rather than fabricated.

The iPad screensaver now has a large analog clock labelled 12/3/6/9, a detailed
weather tile, CPU and RAM. Digital time and GPU tiles have been removed.
Open-Meteo current fields: `apparent_temperature`, `relative_humidity_2m`,
`precipitation`, plus the existing temperature, weather code and wind speed.
