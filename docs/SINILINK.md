# Sinilink amplifier volume

Main can control the amplifier's internal volume independently of the Windows
audio endpoint. The Windows audio device still selects where applications play;
the separate BLE device `Sinilink-APP` carries control/status messages.

An optional `%AppData%/DeckPanel/sinilink.json` binds exactly one amplifier to
exactly one Windows render endpoint:

```json
{
  "bluetoothAddress": 123456789,
  "outputDeviceId": "the selected Windows render endpoint ID"
}
```

The address above is a placeholder, not a device to connect to. Without this file
the integration stays off. Changing the default output does not copy volumes
between devices. BLE reconnection reads the current hardware value and never
restores an old volume automatically. While disconnected or after three seconds
without valid status, the control is unavailable; it never falls back to changing
Windows volume for the bound endpoint.

Protocol facts were cross-checked against the Gadgetbridge Sinilink implementation
and the actual device:

- GATT service `0000ae00-0000-1000-8000-00805f9b34fb`.
- Writes: `0000ae10-0000-1000-8000-00805f9b34fb`; notifications:
  `0000ae04-0000-1000-8000-00805f9b34fb`.
- Frame: `7E`, one-byte total length, payload, two-byte big-endian additive checksum.
- Read status: payload `1F`; native volume is 0–30. UI percentages are rounded to
  actual steps before sending, so an acknowledgement cannot leave a stale slider.
- Set volume: 11-byte payload, `1D`, native volume, nine zero bytes.
- Only volume is extracted from status packets. Other fields include pairing
  information and must not be logged.
- Mute sends zero; unmute restores the most recent nonzero hardware reading
  (or the minimum nonzero step if none was observed).

Validated on XinYi: native 10 → 8 after the physical knob; a Main write changed
8 → 7, then restored 8. Windows master remained 62% throughout the BLE write test.
No test playback was used. `SinilinkProtocolTests` covers framing, checksums,
fragmentation, corruption, ranges and volume-step conversion. The browser smoke
test covers hardware readback, quantisation, disconnection and screensaver controls.

References:

- https://gadgetbridge.org/gadgets/speakers/sinilink/
- https://codeberg.org/Freeyourgadget/Gadgetbridge/src/branch/master/app/src/main/java/nodomain/freeyourgadget/gadgetbridge/service/devices/sinilink/SinilinkSupport.kt
