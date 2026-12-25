# Screen pipe — cooler screen frames from the collector to the FanControl plugin

SpaceDeck can show one of its dashboards, or a ready-made display, on a cooler's own screen (first: the Lian Li GA II LCD, 480×480). The app
draws the frame, the collector passes it on, and SpaceDeck's FanControl plugin
(`SpaceisbigSoft/SpaceDeck.FanControl.LianLi`, branch `spacedeck`) sends it to the cooler, because the plugin is the
only program that opens the cooler (one owner, one lock for status, pump and screen).

```
SpaceDeck.App ──app pipe (ScreenFrame)──► Collector ──\\.\pipe\SpaceDeck.Screen──► FanControl plugin ──HID 0x0E──► cooler
   draws 480×480 JPEG                     one sender per screen,                    validates, sends on the
   every 1–5 s (up to 30 a second)        keeps the latest, forwards new frames     cooler's worker thread
```

**Note (pictures, GIFs, videos):** besides a dashboard, the app can show a still picture, an animated GIF, a video
or a slideshow (Screens → Cooler screen; classic look: Settings → Cooler screen). Those are drawn, scaled and turned in the app and arrive here as the same
ScreenFrame JPEGs, at most 30 a second (the app's own "max frames a second", 24 by default); nothing on this pipe
changes, and every rule below (one sender per screen, never a repeated frame, black after 20 s) applies as it is.

**What a frame can do:** show a picture on the cooler's screen. Nothing on this pipe is a fan, pump or lighting
command, and the plugin builds every USB packet itself; the only bytes from the pipe that reach the cooler are a
JPEG's, as the payload of 0x0E SendJpeg (`docs/registers/lianli-galahad2-screen-and-ring.md`).

**Failsafe:** the cooler keeps the last frame for good (dev PC, 0x7395 fw 1.6, 2026-12-24: five minutes and more), so old
numbers would look current. Every stage only ever passes *new* frames on and never repeats an old one. When the app stops
drawing (closed, crashed, the screen turned off in Settings), the collector sends a black picture 20 s after the last
frame (`ScreenRest`), and once more 20 s later, because the plugin may just be in its 15 s pause after a slow frame; one that
couldn't be written to the plugin stays due. When the collector stops, it sends one at once and closes the pipe about 0.3 s after it was written. Only screens
that got a frame from this collector are turned black. Not covered: FanControl closed or a collector that is killed while
the app is closed too (nothing is left that could send). When the readings
stop while a dashboard or a ready-made display is on, the app (for a dashboard in the new look only; the classic look goes on with dashes) sends one last new frame
with dashes and "No readings since 9:14 PM", then nothing until they are back.

## 1. Which coolers have a screen — plugin pipe catalog

The plugin's `catalog` line (`docs/PLUGIN-PIPE.md`, version 1) gets an optional field on a hardware entry:

```json
{"id":"LianLi/0","name":"Lian Li GA II LCD","kind":"cooler","screen":{"width":480,"height":480,"format":"jpeg"}}
```

- `width`, `height`: 1–1024. `format`: `"jpeg"` (the only one). Anything else → the entry has no screen (not a
  disconnect; older collectors ignore the field, as unknown fields are ignored).
- The plugin lists it only for a cooler it can drive a screen on (product 0x7391, 0x7395).

The collector shows it to the app as part of the hardware info (hardware id `lianli:/LianLi/0`, screen size), so
the app can list the cooler screens.

## 2. App → collector

A new app-pipe request `ScreenFrame { HardwareId, Jpeg }` (protocol version bump, `docs/PROTOCOL.md`):

- `HardwareId`: a hardware id the collector has from the plugin with a `screen` (e.g. `lianli:/LianLi/0`).
- `Jpeg`: 1 byte – 256 KiB, starts `FF D8`, ends `FF D9`, and up to its first scan is what the cooler decodes: exactly
  one frame header, baseline (SOF0) or progressive (SOF2), with 1 or 3 components and the screen's size, then a scan
  (SOS). Lossless, hierarchical, extended and arithmetic-coded JPEGs are refused. The collector checks the markers and
  these segment headers only; it does not decode.
- **Frame size the app aims for** (`ScreenFrameBudget`, app side only; the collector still allows 256 KiB): moving
  pictures (GIF, video, slideshow, a dashboard with a GIF) share 72 KiB × 30 = 2,160 KiB a second, i.e. 72 KiB per
  frame at 30 a second, 90 KiB at 24, the full 256 KiB at 8 or fewer. The GA II LCD flashed with 128 KB frames at 30 a
  second and was clean with ~23 KB ones. The app lowers the JPEG quality in steps of 5 while a frame is too large,
  starts the next frame where the last fitted, and steps back up after 30 frames well under the budget
  (`JpegQualityPicker`). Still pictures and plain dashboards may use the whole 256 KiB.
- All JPEGs are 4:2:0 (the app's WPF encoder and `spacedeck-cli`'s `BaselineJpegEncoder`): the GA II LCD drew a
  one-pixel coloured row at sharp colour edges from 4:4:4 pictures.
- **One sender per screen.** The app-pipe client whose frame was last accepted for a screen owns it; frames for that
  screen from any other client are refused (counted apart, as "refused (another sender)", not as dropped) until the
  owner has sent nothing for 3 s or disconnects, and then the next sender takes over. So the app's dashboard and a
  `screen-test` never interleave on one screen (the one that was there first keeps it).
- At most 30 frames a second per hardware id on average, as a token bucket: 6 tokens, refilled at 30 a second. A frame
  with a token passes at once, so a stream of up to 30 a second passes whole however its frames jitter (a timer tick
  early or late); a frame without one is dropped (counted in Diagnostics), not queued. 30 is enough for smooth motion
  and what the plugin sends to a cooler at most.
- The collector writes to the screen pipe at most 30 messages a second in all on average, with the same kind of bucket
  (6, refilled at 30 a second), and never sleeps to pace: a frame is written the moment it arrives while a token is
  there. Without a token the frame waits in its slot (newest only) and the writer wakes when the next token is due;
  the system timer may round that wake up (15.6 ms on Windows), but no frame of a stream of up to 30 a second is lost
  to it. (A fixed 33.3 ms gap slept on that timer is 46.8 ms: 21 frames a second.)
- Diagnostics shows the pipe's status line, e.g. `Screen pipe connected · 1200 frames sent · 4 dropped · 29.8 frames/s
  · 40 refused (another sender) · from SpaceDeck`: frames written to the plugin and dropped since the collector started,
  frames a second written over the last 5 s, then (when there are any) frames refused because another client held the
  screen and the programs sending now. A program's name is its exe's file name, which any program can choose, so it is
  shown bare only when the exe is in a folder that only administrators can change (an installed copy); any other is
  shown as e.g. `spacedeck-cli (unverified)`, and a name that isn't plain printable text is shown as `client N`.
  `spacedeck-cli screen-test --hardware <id> --fps <1–30> --quality <30–100>` reads
  it back to measure what the path carries, and warns once when its frames are refused because another sender (the
  app) holds the screen.
- The collector keeps only the newest frame per screen and forwards each frame once. It never forwards a frame older
  than 5 s (so a frame that waited for the plugin to reconnect is dropped, not shown late).
- Who may send: only an app-pipe client that may change machine-wide state (`docs/PROTOCOL.md`, Permissions): SYSTEM, an
  elevated administrator, the collector's own account, or the user signed in at the PC's screen (active console
  session). Decided once when the client connects. Frames from anyone else (another signed-in user, a Remote Desktop
  session) are dropped and counted as dropped, never reach the "one sender per screen" rule, so they can't hold a
  screen either; the app knows up front (`ChangesRefused` in its collector status) and shows the reason for a screen
  that is on instead of sending, and `spacedeck-cli screen-test` prints it and stops.

## 3. Collector → plugin: `\\.\pipe\SpaceDeck.Screen`

### Transport

- Hosted by the collector (the `SpaceDeckCollector` service). ACL and instance rules as `SpaceDeck.Plugins`
  (SYSTEM, Administrators and the collector's own account only; `FirstPipeInstance` whenever the collector holds no
  instance; at most 2 instances; a failed or closed instance is replaced without leaving the name free).
- The plugin connects from its own background thread (as `SpaceDeckPublisher` does: 250 ms connect timeout, backoff
  1 → 30 s while the collector is away), **read-only** at the identification impersonation level, and checks that
  the server is the `SpaceDeckCollector` service process before reading anything.
- The collector checks the client exactly as on the plugin pipe (`FanControl.exe` / `FanControl.Service.exe` in a
  folder no untrusted account can write to, running as SYSTEM or elevated); anything else is disconnected and logged
  once.
- One client at a time: a new connection replaces the old one (the newest is the live FanControl).

### Framing (binary, collector → plugin only)

All integers little-endian.

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | Magic `53 44 53 46` ("SDSF") |
| 4 | 1 | Version, 1 |
| 5 | 1 | Kind: 1 = JPEG frame |
| 6 | 2 | Id length N, 1–128 |
| 8 | N | Plugin hardware id, ASCII, the plugin's own id (`LianLi/0`, without `lianli:/`), same character rule as catalog ids |
| 8+N | 4 | Payload length L, 1 – 262144 |
| 12+N | L | JPEG bytes |

The plugin disconnects (and logs once per run) on: wrong magic or version, unknown kind, an id or payload length
out of range, a payload that doesn't start `FF D8` and end `FF D9`, or more than 30 messages a second on average
(token bucket: 60, refilled at 30 a second, so a collector catching up after a stall isn't taken for a flood). An id
it has no screen for is ignored (logged once).

### What the plugin does with a frame

- Keeps only the newest frame per cooler (a slot, replaced, never queued) and drops a frame it has held for more than
  5 s without sending.
- Sends it on that cooler's worker thread, between the status polls, as 0x0E in 1013-byte B packets, at most
  30 frames a second per cooler on average and at most one per worker tick: a token bucket of 3, refilled at 30 a
  second, so jittered frames at up to 30 a second need not wait for a token; a frame without one waits for a later
  tick, replaced by any newer one. The status poll
  stays at most every 500 ms however often frames wake the worker. A failed write costs the frame and is logged; fan
  and pump control never wait on a screen frame for more than one transfer and, since 2.0.183, the wait below.
- **Waits for the cooler between frames (since plugin 2.0.183):** it sends a status request (0x81) behind each frame and
  waits up to 100 ms for the answer before the next frame; one missing answer pauses frames for 1 s. A frame that
  arrives meanwhile stays in the slot, replaced by any newer one. The cooler sends nothing back for 0x0E itself (dev PC,
  0x7395 fw 1.6, 2026-12-24). Measured there: answers 32 ms after the frame on average at 1 frame a second, 27 ms (49 ms
  at most) at 28.6.
  Why: that day the cooler's USB side hung four times within 18 hours of moving pictures at 24–30 frames a second, and
  only a restart of the USB device by Windows brought it back. The cause is not proven, and whether the wait prevents it
  is open (24-hour test since 2026-12-24 20:10). Details: `docs/registers/lianli-galahad2-screen-and-ring.md`, 0x0E.
- Once a minute while frames are sent, `plugin.log` has one line per cooler: frames sent, frames dropped before
  sending (replaced or expired), the average and longest time to write one frame, and the average frame size.
- Never repeats a frame, never sends anything to the screen without a frame, and sends nothing to the screen when
  no SpaceDeck collector is installed.
