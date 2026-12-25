# Lian Li GA II LCD — screen frames and the screen ring (register note)

SpaceDeck's code is written from notes like this one, not from other projects' code (native sensors plan, "Licence
rule"). Each fact says where it came from. Device: GA II LCD `0416:7395` (also `0416:7391`), firmware `1.6`, one HID
collection on usage page 0xFF1A (see `lianli-galahad2.md` for the device and the 64-byte command frame).

## What SpaceDeck (through its FanControl plugin) sends

| Command | Report | Why |
|---|---|---|
| 0x81 status, 0x86 firmware | 0x01 | Readings (already in use); since plugin 2.0.183 also behind each screen frame, to pace the frames (see 0x0E) |
| 0x8A set pump, source = motherboard | 0x01 | Pump follows the header (already in use) |
| **0x0E SendJpeg** | 0x02 | One 480×480 JPEG frame on the screen |
| **0x83 SetPumpLighting** | 0x01 | The ring of LEDs around the screen: a built-in effect, up to 4 colours |
| **0x14 SetLEDColors, screen path** | 0x02 | The ring, one colour per LED (OpenRGB "Direct") |
| 0x82 GetPumpLightingInfo | 0x01 | Query: the ring's effect list, max speed, max brightness |

**Never sent:** 0x0F UploadJpeg (may write flash; no visible effect on fw 1.6), 0x8E ResetDevice (drops the device off
USB for 1–3 s and the pump with it), 0x0D/H.264 streaming, 0x0C LCDControl test mode.

## B packet (report 0x02, 1024 bytes out)

| Byte | Meaning |
|---|---|
| 0 | Report id 0x02 |
| 1 | Command |
| 2–5 | Total payload size across all packets, big-endian u32, the same on every packet |
| 6–8 | Packet number, big-endian u24, from 0 |
| 9–10 | Payload bytes in this packet, big-endian u16 (≤ 1013) |
| 11–1023 | Payload, zero-padded |

A payload is split into 1013-byte chunks. ll-control reports that the cooler answers a B command with
one B packet (cmd echo), and that L-Connect reads it with a 20 ms timeout and discards it. Status (0x81) replies can
arrive in between.

**Not seen on the dev PC for 0x0E (0x7395 fw 1.6, 2026-12-24, plugin 2.0.182/2.0.183):** 0 of 59 frames were answered
within 100 ms, and 40 s of passive listening (`spacedeck-cli lianli-listen --seconds 40`) showed 40 status replies and
nothing else. Whether other B commands (0x14, 0x0C) are answered here is not known.

Other programs: lian-li-linux and CaseHUD read for an answer after each frame (20 ms) and carry on without one; CaseHUD
says it is not tested on hardware. lian-li-linux always sends JPEGs in 1024-byte report 0x02; CaseHUD uses 512-byte
report 0x03 on firmware 1.5 and up. SpaceDeck uses report 0x02.

Sources: lian-li-linux `hydroshift_lcd/protocol.rs` (`build_lcd_packet`, B_HEADER_LEN 11, B_MAX_PAYLOAD 1013) and
`controller.rs` (`send_chunked_with`, `read_ack`); ll-control `docs/development/protocol/galahad2-lcdv2.md`
("BCommandPacket", from L-Connect's `BCommandPacket.cs`).

## 0x0E SendJpeg

- Payload = the raw JPEG (starts FF D8, ends FF D9), 480×480. No header, no flag byte.
- Shown within ~50 ms of the last packet. Live-verified on 0x7395 fw 1.6 with 20–56 KB JPEGs (21–56 packets).
- **Dev PC (0x7395 fw 1.6, 2026-11-26/27, SpaceDeck):** pictures, GIFs and video at up to 30 frames a second with
  0 dropped; frames of about 20 KB take ~3–6 ms to write. Video at JPEG quality 100 (frames of ~128 KB) flashed on
  the screen; quality 85 fixed it. SpaceDeck caps animated frames at 72 KiB (its own budget, not a cooler limit).
- **Persistent on the dev PC (0x7395 fw 1.6, 2026-12-24):** the last frame stayed on for five minutes and more after the
  frames stopped, with the plugin still polling status (0x81). So SpaceDeck sends a black picture itself
  (`docs/SCREEN-PIPE.md`, Failsafe). ll-control's notes say the opposite: that the screen goes back to its built-in
  display ("LocalUI") about 20 s after the last frame, whatever the LCD mode, so that a still picture must be sent again
  every ~15 s. That was never seen here. Whether the polling makes the difference isn't tested; what the screen does after
  FanControl closes isn't measured either.
- No LCDControl (0x0C) "Application" mode is needed first on fw 1.6.
- A write that fails part-way leaves the cooler's transfer state unknown; the next complete frame recovers it, unless
  the cooler's USB side has hung (next point).
- **USB hangs on the dev PC (0x7395 fw 1.6, 2026-12-24):** four within 18 hours of moving pictures at 24–30 frames a
  second (01:32, 03:09, 09:47, 19:20) with plugin 2.0.180, and a fifth at 22:40 with 2.0.183. A write fails with error 31, then every write times out until Windows restarts
  the USB device. None in 4.4 days at about 0.5 frames a second. An earlier hang (2026-12-18) has no frame data. The
  cause is not proven.
- **Pacing since plugin 2.0.183:** a status request (0x81) goes out behind each frame, and the next frame waits up to
  100 ms for its answer; one missing answer pauses frames for 1 s. Measured on the dev PC (2026-12-24): the answer came
  32 ms after the frame on average at 1 frame a second, and 27 ms (49 ms at most) at 28.6. How much of that is the
  cooler's normal reply delay is not measured. Inference, not documented: the cooler takes packets in order, so its
  answer means it has read the frame. It doesn't prevent the hangs: the test begun
  2026-12-24 20:10 ended with the one at 22:40.

Sources: ll-control `galahad2-lcdv2.md` §SendJpeg (live captures 2026-04-25, 0x7395 fw 1.6); lian-li-linux
`controller.rs` `send_jpeg` (report 0x02); CaseHUD (kewe87) `internal/panel/hydroshift.go` (same command; report 0x03 on
fw 1.5 and up).

## 0x83 SetPumpLighting (the screen ring's built-in effects)

A-packet (report 0x01), payload length 19:

| Payload byte | Meaning |
|---|---|
| 0 | Scope: 0 inner, 1 outer, 2 all. On the Vision only **outer (1) or all (2) light the ring**; inner is accepted but shows nothing (ll-control live test). **Dev PC (0x7395 fw 1.6, 2026-11-27): outer (1) works** — Static, Breathing and Rainbow from OpenRGB through SpaceDeck's plugin. **Inner (0) works too (dev PC, 2026-11-30):** lewisgibson's Lighting build v1.1.47 writes the ring with scope 0, as L-Connect does, and replayed L-Connect's saved Rainbow (mode 1); the ring changed from the white Breathing look saved through OpenRGB. So ll-control's "inner shows nothing" does not hold for this cooler on fw 1.6. (v1.1.45 never wrote the ring here: it could not match L-Connect's saved look; v1.1.46 fixed that, see `lianli-galahad2.md`, "L-Connect's saved settings".) |
| 1 | Mode (below) |
| 2 | Brightness 0–4 (0 = off) |
| 3 | Speed 0–4 |
| 4–15 | Four colours, R,G,B each |
| 16 | Direction: 0 clockwise, 1 counter-clockwise, 2 up, 3 down, 4 spread, 5 gather |
| 17 | Disabled (1 = ring off) |
| 18 | Signal source: 0 the cooler's MCU (our colours), 1 the motherboard's ARGB header |

Modes (0x82 on 0x7395 fw 1.6 lists 16): 1 Rainbow, 2 Rainbow morph, 3 Static, 4 Breathing, 5 Runway, 6 Meteor,
7 Ticker tape, 8 Fluctuation, 9 Transmit, 10 Colourful starry night, 11 Static starry night, 12 Voice, 13 Big bang,
14 Burst, 15 Colours morph, 16 Bounce. lian-li-linux offers only Off, Static, Rainbow, Rainbow morph, Breathing,
Runway, Meteor for the Vision.

No reply. Several writes in quick succession can leave the ring showing an older one until it is idle for a moment;
L-Connect re-sends 0x83 on a timer. Leave ≥ 1 s between writes and re-send the current look now and then.

Sources: ll-control `galahad2-lcdv2.md` §SetPumpLighting / §GetPumpLightingInfo (live); lian-li-linux
`hydroshift_lcd/rgb.rs` (`set_pump_light`), `lianli-shared/src/rgb.rs` (mode and direction bytes, brightness ≤ 4).

## 0x14 SetLEDColors, screen path (one colour per ring LED)

B packet(s) (report 0x02), command 0x14. Payload: byte 0 = 0x00 (screen path; 0x01 is the fan path), bytes 1–24 =
zero (eight unused colour slots, required), then R,G,B per LED. Length = (LEDs + 8) × 3 + 1. The ring has
**12 LEDs** (lian-li-linux zone "Pump Head", 12). Overrides any 0x83 look until the next 0x83. No reply expected.
**Dev PC (2026-11-27):** works — OpenRGB's Direct mode with 12 LEDs changes the ring through SpaceDeck's plugin.

Sources: ll-control `galahad2-lcdv2.md` §SetLEDColors (live: ring red / green / yellow), from L-Connect's
`Galahad2VisionDevice.cs` size formula; lian-li-linux `rgb.rs` `zones` (12).

## 0x82 GetPumpLightingInfo

A-packet query, no payload. Reply cmd 0x82: mode bytes until `A5 5A`, then max speed, max brightness (4 and 4 on
fw 1.6). An `A5` followed by anything but `5A` drops that byte.

## Not covered (radiator fans)

0x85 SetFanLighting drives fans wired to the cooler's own fan header. The owner's TL wireless fans are not wired to
it; their lighting goes over the L-Wireless dongle (transmitter 0416:8040, missing since ~19–22 Nov).
