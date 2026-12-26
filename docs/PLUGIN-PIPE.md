# Plugin pipe — readings from FanControl plugins to the collector

The SpaceDeck collector takes sensor readings from SpaceDeck's own FanControl plugin (the Lian Li plugin,
`SpaceisbigSoft/SpaceDeck.FanControl.LianLi`) over a second named pipe. Readings only: nothing on this pipe is ever a command,
and nothing received here makes the collector act by itself. It shows the readings, and uses one of them as a condition: when
the user presses "Restart cooler USB", the plugin must have reported the cooler as `notAnswering` for at least 2 minutes
([PROTOCOL.md](PROTOCOL.md#restarting-the-coolers-usb-connection)). SpaceDeck's app and collector never control fans or
pumps; FanControl, through the plugin, does all fan control.

## Transport

- Pipe `\\.\pipe\SpaceDeck.Plugins`, hosted by the collector (the `SpaceDeckCollector` service, LocalSystem). The
  plugin is the client and may run in FanControl.exe (the user's session) or FanControl.Service.exe (LocalSystem).
- ACL: SYSTEM, Administrators and the collector's own account only (FanControl always runs elevated or as its
  service), so Windows refuses everyone else before the collector looks at them. Network sign-ins (another PC, or
  `\\localhost`) are denied whatever the account. Created with `FirstPipeInstance`
  whenever the collector holds no instance (if another process has the name, the collector tries again every 5 s); at most 2 instances (FanControl's app and service can overlap briefly while
  control moves between them). An instance whose wait for a client fails is kept until the next one listens, and when
  both are connected the collector creates the next listener the moment one closes, so the name is never left free
  for another process to take.
- **The collector checks the client** before reading anything: `GetNamedPipeClientProcessId`, then the process image
  must be `FanControl.exe` or `FanControl.Service.exe` in a folder that passes the same "no untrusted writer" rule as
  FanControl auto-detection (`FanControlLocator`), **and** the client's token (read by impersonating it, or from its
  process) must be SYSTEM (`FanControl.Service.exe`) or an elevated administrator (`FanControl.exe` requires elevation).
  The image path alone doesn't prove the process is FanControl: another program of the user could start the real
  `FanControl.exe` unelevated and get into it. Anything else is disconnected and logged once (per reason; each kind of
  log line — create, connect, rejected, failed — has its own room for 1000 reasons). In the service,
  "this user" in that rule is SYSTEM: the exe and its folder must be owned by SYSTEM, Administrators or
  TrustedInstaller and writable by no one else (e.g. under Program Files), and no one else may move or rename any
  folder above it (a `C:\Tools\FanControl` whose `C:\Tools` inherits "Authenticated Users: Modify" from `C:\` is
  turned away: renaming `C:\Tools` would let another account put its own exe there). A portable FanControl unzipped into a user's
  own folder (Desktop, Downloads) is owned by that user and is turned away.
- **The plugin checks the server**: it connects with the lowest impersonation level (identification) and checks with
  `GetNamedPipeServerProcessId` that the server is the `SpaceDeckCollector` service process.
- The plugin connects from its own background thread, never from FanControl's calls; connect timeout 250 ms, backoff
  1 → 30 s while the collector is absent.

## Framing

UTF-8 JSON, one object per line (`\n`). No BOM. A line is at most 64 KiB; a longer one disconnects the client.

Every object has `"t"` (its type); a line that isn't a JSON object with a string `"t"` disconnects the client. Unknown
types are ignored (even before `hello`); unknown fields are ignored; blank lines are ignored. `catalog` or `values`
before `hello`, and `values` before the first `catalog`, disconnect the client.

### `hello` — first line after connecting

```json
{"t":"hello","v":1,"plugin":"Lian Li Uni (Lighting)","version":"2.0.7","instance":"9f1c…"}
```

| Field | Meaning |
|---|---|
| `v` | Pipe protocol version. This document is version 1. A collector that doesn't know the version disconnects. |
| `plugin` | The plugin's FanControl Name. |
| `version` | The plugin build. |
| `instance` | A new id each time the plugin object is created (FanControl recreates plugins on refresh). |

### `catalog` — after `hello`, and again whenever the set of sensors changes

```json
{"t":"catalog",
 "hardware":[{"id":"LianLi/0","name":"Lian Li Galahad II LCD","kind":"cooler"},
             {"id":"LianLi/wa1b2c3d4e5f6","name":"Lian Li TL Wireless (3 fans)","kind":"fans"}],
 "sensors":[{"id":"LianLi/0/coolant/temp","hardware":"LianLi/0","name":"Coolant","kind":"temperature"},
            {"id":"LianLi/0/ch1/fan","hardware":"LianLi/0","name":"Pump","kind":"fan"},
            {"id":"LianLi/wa1b2c3d4e5f6/f0/fan","hardware":"LianLi/wa1b2c3d4e5f6","name":"Fan 1","kind":"fan"}]}
```

- `id`: the plugin's own sensor id (FanControl's, without the plugin Name), 1–128 characters from
  `A–Z a–z 0–9 / . _ : -`. Stable across restarts; the collector publishes it as `lianli:/<id>`.
- `name`: 1–64 printable characters (counted as Unicode characters, so an emoji counts once), not all blank. Control
  and format characters (bidirectional overrides, zero-width characters), line separators and lone surrogates make
  the name invalid.
- Hardware `kind`: `cooler` or `fans` (anything else → Other).
- Hardware `screen` (optional): `{"width":480,"height":480,"format":"jpeg"}` for a cooler with a screen SpaceDeck can
  draw on (`docs/SCREEN-PIPE.md`). Invalid values mean "no screen", never a disconnect.
- Sensor `kind`: `temperature` (°C), `fan` (rpm) or `control` (%, the duty FanControl is applying). Any other sensor
  kind makes the catalog invalid (the kind decides the unit and the valid range).
- At most 32 hardware entries and 512 sensors. Every sensor's `hardware` must name a listed hardware id; duplicates
  are an error. An invalid catalog disconnects the client.

### `values` — about once a second

```json
{"t":"values","values":[21.6,2910,1180]}
```

- One entry per sensor, in catalog order; `null` = not measured right now.
- Numbers must be finite and in range for the kind: temperature −50…150, fan 0…20000, control 0…100. An
  out-of-range number is stored as `null` (not a disconnect: a cooler's odd reading shouldn't drop every sensor).
- A count that doesn't match the catalog disconnects the client.
- More than 5 lines a second disconnects the client: on average, with bursts of up to 10 lines allowed, because lines
  queue in the pipe while the collector checks a new client (a token bucket: 10 lines, refilled at 5 a second).

### `health` — how the plugin's devices are doing

```json
{"t":"health","devices":[{"id":"LianLi/1","state":"notAnswering","seconds":420,"reason":"write-timeout"}]}
```

Optional; a collector that doesn't know it ignores the line (like any unknown type), and a plugin that doesn't send it
is treated as before. Sent after the catalog, whenever a state changes and every 30 s; each line lists every device the
plugin owns and replaces the line before. It counts towards the 5 lines a second.

| Field | Meaning |
|---|---|
| `id` | The hardware id, as in the catalog. |
| `state` | `ok`; `recovering` (a short outage, such as a normal wake; not shown to the user); `notAnswering` (Windows lists the device, but it hasn't answered for a while); `missing` (Windows doesn't list it: unplugged). |
| `seconds` | How long since the device last worked; for `ok`, how long it has been fine (0–2592000; more is cut, missing or not a number is 0). A duration, not a clock time. |
| `reason` | Optional, for the log. One of `write-timeout`, `read-timeout`, `transfer-failed`, `no-reply`, `open-failed`, `not-found`, `access-denied`, `device-error`. Any other word is ignored (the entry still counts), so no free text reaches the log. |

Nothing in this line disconnects the client: without a `devices` list it is ignored, and an entry with an invalid id, an
unknown `state` or an id already listed is skipped. At most 32 devices are kept.

## Collector behaviour

- Source name `lianli` (`SourceStatus` and Diagnostics show it). Before any plugin has connected: `DeviceNotFound`,
  "FanControl's Lian Li plugin isn't connected". The same once the feeding client disconnects; `Ok` while a client
  that has sent a valid catalog is connected (even if its values have gone stale).
- While a device is `notAnswering`, the status is `Error` with a message for the user ("The cooler stopped answering 7
  minutes ago. Its temperature and screen are off. Check the pump speed in FanControl."), which the app shows in its
  notice bar and in Diagnostics; the age goes on between lines. The screen pipe's status (`lianli-screen`) is then `Error`
  too if that cooler has a screen, and `DeviceNotFound` while it is `missing`. `recovering` shows nothing. Only the
  feeding connection's `health` counts, and it is forgotten when that connection ends or another takes over. A
  problem stays until a newer line says otherwise; the restart button counts no line older than 75 s. Of two connections the one accepted last feeds; an older one that sends a catalog then is closed. The
  collector does nothing by itself about it; a cooler that has been `notAnswering` for 2 minutes is one of the conditions
  for the user's "Restart cooler USB" (`docs/PROTOCOL.md`, Restarting the cooler's USB connection).
- When no `values` line came for 3 s, or one has only `null`, the last good values are shown again, marked as repeated,
  until they are 8 s old; then they go blank. At once on disconnect, and while a device is `notAnswering` or `missing`. The catalog is kept for the collector's
  lifetime (sensors that are gone read blank), so dashboards stay laid out across plugin restarts; a new catalog
  adds sensors. An id keeps its first name, kind and hardware until the collector restarts. Over the collector's
  lifetime at most 128 hardware entries and 2048 sensors are kept; sensors past that aren't shown.
- One client feeds the source at a time: a new connection replaces the old one (the newest is the live FanControl).
  It takes over when its first valid catalog arrives, and the older connection is closed then.
- Read timeout 30 s with no complete line disconnects (the plugin sends `values` every second).
- Nothing received is ever used for anything but display, history, alerts, the app's automation rules and the check above.
