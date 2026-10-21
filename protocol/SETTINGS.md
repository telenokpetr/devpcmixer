# Settings messages (agent 0.3.15)

All messages use the existing paired WebSocket. They are dispatched after the
authentication guard. Unpaired clients cannot retrieve or change settings.

`{"type":"settings_get"}` returns a `settings` message containing only:

- `agentName`, `autoStart` and `windowsSaverAvailable`;
- `weather`: enabled, city, latitude, longitude, refreshMinutes, provider, rp5Url;
- `screensaver`: allMonitors, showWeather, showSystem, showAudio;
- `internet`: automatic, providerHost (0.3.17).

There is no whole-config endpoint and no pairing/security material in this message.

`{"type":"settings_set","section":"weather|screensaver|general|internet","value":{...}}`
replaces the selected section. Send the complete current section object with the
changed field; do not treat this as a JSON merge patch. `general` accepts agentName
and autoStart. Weather intervals are 5–180 minutes, coordinates must be finite
and within geographic bounds, and RP5 URLs must be HTTPS on rp5.ru or a subdomain.
Weather and screensaver objects reject unknown properties. A successful save
broadcasts fresh `settings` to authenticated clients. A rejected value produces
`error` with code `bad_settings` and leaves validation-rejected settings unchanged.

`{"type":"screensaver_action","op":"preview|windows_settings"}` is accepted only
for an authenticated loopback session. The executable path and arguments are fixed
by the agent; the client cannot supply a command or path. `preview` launches the
installed SCR with `/s`. `windows_settings` opens the system screensaver selection
dialog with the installed SCR. These operations are explicit user actions.

Device-local idle preferences use `dp.saver.settings` in browser storage, separate
from agent preferences. Existing radio and speech storage keys are retained.

Native screensaver telemetry is not an HTTP endpoint. It uses a current-user-only
named pipe, in the server-to-client direction only, with 33 ms snapshots and a
two-second write deadline. Up to eight clients can receive independently, so a
Windows mini-preview cannot occupy the full-screen client's only connection.
Payload: display preferences, weather, nullable metric values, `master` (signal
level), `mainVolume` (0–100 volume position or null), and `mainMuted`. The volume
position uses the default render endpoint, including its Sinilink hardware volume.
The optional `internet` field contains the shared network check result. No control
messages, tokens or config paths are sent. Since 0.3.17 the server ACL and owner
use the Windows user SID, which is stable across UAC elevation, rather than the
token owner (which may be Administrators). The client validates the owner's user
SID and uses anonymous impersonation level. The
native renderer expires unread telemetry after five seconds and keeps local time.
