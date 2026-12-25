# Lian Li Galahad II — status reply (register note)

SpaceDeck's readers are written from notes like this one, not from other projects' code (see the native sensors
plan, "Licence rule"). Each fact says where it came from.

## Device

| Product | USB id | Notes |
|---|---|---|
| Galahad II LCD | 0416:7391 | Firmware codename "Vision" (lewisgibson/FanControl.LianLi calls it "Galahad II Vision") |
| Galahad II LCD (second id) | 0416:7395 | Same family; liquidctl reads firmware string `CA_II-Vision` from it |
| Galahad II Trinity Performance / Trinity | 0416:7371 / 0416:7373 | Same status command, but no coolant fields |

**Dev PC (2026-11-26, `spacedeck-cli lianli-listen`):** the cooler is **0416:7395**, product string
`LianLi-GA_II-LCD_v1.6`, with **one** HID collection: usage page **0xFF1A**, usage 0x93, input 512 / output 1024 /
feature 0 bytes. lewisgibson's plugin opened only usage page 0xFF1B, so it didn't talk to this cooler, until
v1.1.45 (148248f, 2026-11-29): it now finds the LCD coolers on any interface and reads the coolant temperature.
Checked on the dev PC 2026-11-29 (Lighting build): cooler found, coolant 26.9 °C, pump 3030 rpm.

One HID interface carries three report ids (lian-li-linux `hydroshift_lcd/protocol.rs`):

| Report id | Size | Use |
|---|---|---|
| 0x01 | 64 | Command packets (status 0x81, firmware 0x86, set pump 0x8A, set fan 0x8B, …) |
| 0x02 | 1024 | Screen images (JPEG / H.264 chunks) |
| 0x03 | 512 | Screen data |

Windows sizes the collection by the largest report, so writes are padded with zeros to the output length (1024)
and reads arrive as 512-byte buffers; the command packet is the first 64 bytes. hidapi pads writes the same way.

## Frame (64-byte HID report)

| Byte | Meaning |
|---|---|
| 0 | Report id, 0x01 |
| 1 | Command (0x81 = status / handshake) |
| 2 | 0 |
| 3–4 | Packet number |
| 5 | Payload length |
| 6… | Payload |

Request: `01 81 00 00 00 00` followed by zeros. A query: no implementation sends settings with it. The cooler never
sends a report on its own; it only answers. Firmware query: `01 86` + zeros, answered with two packets of ASCII
(liquidctl expects `CA_II-Vision` in it).

**What SpaceDeck sends (owner's rule, 2026-11-26):** only the status (0x81) and firmware (0x86) queries, no payload,
and only when no other program is polling the cooler. Enforced in code by `GalahadProtocol.IsQuery`.

## Status reply payload

| Payload byte (packet byte) | Meaning |
|---|---|
| 0–1 (6–7) | Radiator fan RPM, big-endian |
| 2–3 (8–9) | Pump RPM, big-endian |
| 4 (10) | Coolant temperature valid, non-zero = valid |
| 5 (11) | Coolant temperature, whole °C |
| 6 (12) | Coolant temperature, tenths (0–9) |

Bytes 4–6 exist only when the payload length is 7. On the Trinity, packet byte 11 is not a temperature.

Example (real capture): `01 81 00 00 00 07 05 a0 0a 6e 01 25 08` = fan 1440 rpm, pump 2670 rpm, valid, 37.8 °C.

## Sources

- liquidctl, `liquidctl/driver/ga2_lcd.py` (handshake decode, requires length 7) and `tests/test_ga2_lcd.py` (the
  capture above, from a 0x7395 unit). GPL-3.0-or-later; only the facts were used, no code. https://github.com/liquidctl/liquidctl
- sgtaziz/lian-li-linux, `crates/lianli-devices/src/hydroshift_lcd/` (same layout, valid flag, tenths modulo 10;
  lists 0x7391 and 0x7395). MIT. https://github.com/sgtaziz/lian-li-linux
- chdao/FanControl.GalahadII (coolant from packet byte 11, 0x7395 only). MIT.
- lewisgibson/FanControl.LianLi `src/FanControl.LianLi/Protocol/Galahad2Protocol.cs` (decoded fan and pump only
  before v1.1.45, which adds the coolant; Trinity note in its issue #30). MIT.

## Confirmed on the dev PC (0x7395, firmware v1.6)

2026-11-26 (`spacedeck-cli lianli-listen --query`): payload length 7; coolant 21.5–21.6 °C with the owner confirming
the pump's own screen matched; pump 2910–2940 rpm.

## L-Connect's saved settings for this cooler (dev PC, 2026-11-29)

L-Connect 3 keeps each device's settings in `C:\ProgramData\Lian-Li\L-Connect 3\device\<folder>\<file>.0`, each file
a gzipped `{ DeviceID, Type, Data }`. On the dev PC (L-Connect 3 v2.1.29, from its own log; files dated 2026-10-17) this cooler's settings use the **fixed
`DeviceID` `Galahad2LCDV2`**, not a device path, and the folder name is `md5("galahad2lcdv2")` (the ID in lower case):
`845c76a535968b0299f4cae698d38dd3`. Types saved there: `FanLEDLighting` (colours as `Color1`..`Color4`),
`ScreenLEDLighting`, `ScreenRotation`, `ScreenConfigJson`, `ScreenBrightness`, `PumpSpeed`, `FanSpeed`. The TL
wireless settings follow the same rule: `LWireless-Controller` and `LWireless-UnBindDevice-Setting`, folders
`md5` of each lower-cased ID.

Consequence: lewisgibson's `LConnectConfigurationReader` (148248f) matches a saved look to a controller by a hex
instance token taken from the `DeviceID`. `Galahad2LCDV2` has none, so these settings are skipped without a log line
and the Lighting build replays no look for the cooler. Checked by running his reader on a copy of the dev PC's
folder: 0 looks; the same files with `DeviceID` set to the cooler's HID path: 1 look. One PC only, but it is the
same L-Connect version (2.1.29) that the plugin's lighting code was written from.

Fixed upstream in v1.1.46 (5b9df06, 2026-11-30): the reader now matches L-Connect's model-name keys (`Galahad2LCD`,
`Galahad2LCDV2`, `HydroShiftLCD`, `HydroShiftLCDRGB`, `HydroShiftLCDTL`) to the cooler by product id. Checked on the dev PC
with v1.1.47: "Lighting: read 1 L-Connect controller look(s)", "lighting applied for Galahad2LCDV2 (2 writes)".
