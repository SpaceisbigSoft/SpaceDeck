# SpaceDeck collector protocol

How the UI (or any client) talks to the collector service. Implementation: `src/SpaceDeck.Core/Protocol`, server in `src/SpaceDeck.Collector/Pipe`.

## Transport

- Named pipe **`\\.\pipe\SpaceDeck`**, duplex, byte mode, local machine only.
- Access: any authenticated (signed-in) user can connect, read and write. Only SYSTEM, administrators and the account running the collector can create pipe instances. The first instance uses `FirstPipeInstance`, so the collector never joins a pipe another process created: if the name is taken, it logs that once and tries again every 5 s. Network sign-ins are denied (the `NETWORK` group, on all three collector pipes): another PC can't connect through file sharing, nor can a program using `\\localhost\pipe\SpaceDeck`. Programs and services on this PC are not affected, but `spacedeck-cli` inside an SSH or remote PowerShell session is refused, and a collector started from one can't serve its own pipe.
- **What a client may change** is decided when it connects and again at each change it asks for (see [Permissions](#permissions)): every client may read (sensors, history, status), but settings changes, min/max resets, cooler screen pictures, sensor restarts and restarts of the cooler's USB connection are taken only from SYSTEM, an elevated administrator, the account the collector runs as, or the user signed in at the PC's screen (the active console session).
- **Clients check the server** (`SpaceDeck.Core.Protocol.PipeServerIdentity`, used by the app and `spacedeck-cli connect`). While the service is stopped any local program could create the pipe name and feed forged readings (which drive alerts, ntfy pushes and automation), so right after connecting the client gets the server's process id (`GetNamedPipeServerProcessId`) and accepts it only if:
  - **Normal pipe, service has a process** (running, starting or stopping): the pid equals the `SpaceDeckCollector` service's process id (`QueryServiceStatusEx`, `SERVICE_QUERY_STATUS` only). Nothing else is accepted then.
  - **Normal pipe, service stopped or not installed** (developer running `dotnet run --project src/SpaceDeck.Collector` from an elevated terminal): the server's image (`QueryFullProcessImageName`) is `SpaceDeck.Collector.exe` under `%ProgramFiles%`, `%ProgramFiles(x86)%`, or `<root>\src\SpaceDeck.Collector\bin\` — the last only when the client itself runs from `<root>\src\<its project>\bin\` — **and** the process is elevated: `TokenElevation` if its token can be opened for query, or, when opening the token is refused with access denied (normal for an elevated process seen from an unelevated client), it runs in the client's own Windows session (another user's processes never do, and an unelevated process of this user always has a readable, non-elevated token). Network paths and `.`/`..` segments are never trusted.
  - **Replay pipe** (`SpaceDeck-replay-<pid>`): the pid equals the replay collector the app itself started. Any other pipe name is refused.
  - Anything that can't be checked counts as a mismatch. On a mismatch the client disconnects without reading a frame, shows "Another program is answering on SpaceDeck's connection — not the SpaceDeck collector service. Data is not shown." (banner or status line, and Diagnostics → Connection; new look: Settings → Troubleshooting), logs it once to `%AppData%\SpaceDeck\app-errors.log`, and retries on the normal 2 s schedule, so the real service is picked up once it starts. `spacedeck-cli connect --no-verify` skips the check (e.g. to look at a replay pipe).
- Up to 32 clients at once, at most 12 of one Windows account, and the last 4 places are for clients that may change things; a further client is disconnected right after connecting until a place frees up. Of a status, only the newest waits for a client that reads slowly.
- Clients are untrusted. The collector drops a client that sends a frame over 1 MiB (a cooler screen frame is at most 256 KiB of JPEG) or doesn't read a frame within 30 s (it stopped reading, and its answers would pile up). At most 8 history requests per client are answered at a time; while 8 answers are outstanding the collector stops reading that client's requests until one is sent (the client's writes wait; it isn't dropped). Across all clients at most 16 answers are being prepared or waiting to be sent; further requests wait their turn (they are not dropped).

## Framing

Each message is one frame:

```
[ 4-byte little-endian payload length ][ MessagePack payload ]
```

- The payload is an `IProtocolMessage` serialized as a MessagePack **union** (`[union key, object]`), with `MessagePackSecurity.UntrustedData`.
- Maximum payload: 16 MiB (server → client). Client → server frames are limited to 1 MiB. A larger length is a protocol error and the connection is dropped.
- A clean end of stream between frames means the peer disconnected.

## Messages

Union keys and field keys are wire format: **append only, never renumber.** Bump `ProtocolInfo.Version` on incompatible changes.

| Key | Message | Direction | When |
|---|---|---|---|
| 0 | `HelloMessage(ProtocolVersion, ServerVersion, PollIntervalMs)` | server → client | Always the first frame. |
| 1 | `CatalogMessage(Catalog)` | server → client | After Hello, and whenever hardware is added or removed. |
| 2 | `ValuesMessage(CatalogVersion, Sequence, TimestampUnixMs, Values[], Min[], Max[], Held[]?)` | server → client | Every poll. Arrays are in catalog order. `Held` (key 6) has the last number of each sensor whose hardware read is late, null elsewhere, and is null when no read is ([below](#slow-stuck-and-interrupted-polls)). *(`Held` appended after 0.3.0 within v4)* |
| 3 | `HistoryRequest(RequestId, SensorIds[], WindowSeconds, FromUnixMs?, ToUnixMs?, MaxPoints)` | client → server | Any time. Up to 512 ids. Without From/To/MaxPoints (v1/v2): the last `WindowSeconds` (≤ 86,400) from memory. With them (v3): any range — memory if it reaches back that far, else disk: every sample, per-minute or hourly rows, no finer than the points need and chosen by what still exists at `FromUnixMs`; `MaxPoints` > 0 averages into ≤ that many points (max 5000), one kind of row for the whole range, with a point without readings where the PC was off. `MaxPoints` 0 gives hourly rows where nothing finer exists, then minute rows, then every sample, one kind per answer (follow `NextFromUnixMs`). A range covers at most 366 days (an earlier `FromUnixMs` is raised); chart requests read at most 32 million values from disk before averaging (per-minute or hourly rows are used when it would be more). |
| 4 | `HistoryResponse(RequestId, TimestampsUnixMs[], SensorIds[], Values[][], Min[][]?, Max[][]?, NextFromUnixMs?, RowMs?, RowMinutes[][]?)` | server → client | Reply to a HistoryRequest. `Values[i]` is parallel to `TimestampsUnixMs`; unknown ids get all-null series. Min/Max are set when points summarize several samples. Answers are capped at 1,000,000 values; `NextFromUnixMs` then says where to ask again. Since 0.3.0: `RowMs` is what one row stands for (0 = a sample, 60,000, 3,600,000; null = stored rows were combined), and `RowMinutes`, with hourly rows, parallel to `Values`, in how many minutes of each hour the sensor had readings (0 = not known). |
| 5 | `SetConfigRequest(PollIntervalMs?, StorageEnabled?, NetworkEnabled?, ControllersEnabled?, Persist, MemoryTemperaturesEnabled?, GpuEnabled?)` | client → server | Null fields are left unchanged. Interval clamped to 250–5000 ms. Toggling a sensor group (storage, network, controllers, memory temperatures, GPUs) reopens the sources and produces a new catalog (at most once every 5 s; later changes wait for the next slot). `Persist = true` also writes the values into the `Collector` section of `collector.json` (other keys kept) so they survive a restart. *(`MemoryTemperaturesEnabled`, `GpuEnabled` appended after 0.3.0 within v4)* |
| 6 | `SourceStatusMessage(Sources[])` | server → client | After Hello, and whenever a source's status or message changes. |
| 7 | `CollectorStatusMessage(PollIntervalMs, StorageEnabled, NetworkEnabled, ControllersEnabled, HistorySeconds, IsService, IsElevated, ConfigPath, ConfigError?, StartedUnixMs, MinMaxResetUnixMs?, DiskHistory, ChangesRefused?, CanRestartSensors, HourlyHistory, MemoryTemperaturesEnabled?, GpuEnabled?, CalculatedHistory)` | server → client | After Hello, after every applied `SetConfigRequest` and after a min/max reset. `ConfigError` is set when saving `collector.json` failed, and in the answer to a refused request (see [Permissions](#permissions)). `ChangesRefused` (key 12) is per client: null when this client may change settings, reset min/max, send cooler screen pictures and restart the sensors, otherwise why not, in words for the user. `CanRestartSensors` (key 13) is true from a collector that takes `RestartSensorsRequest`. `HourlyHistory` (key 14) is true from a collector that also answers history requests from its hourly files (up to a year). `MemoryTemperaturesEnabled` (key 15) and `GpuEnabled` (key 16) are null from a collector that can't switch them. `CalculatedHistory` (key 17) is true from a collector that takes `SetCalculatedRequest`. *(v2; `StartedUnixMs`, `MinMaxResetUnixMs`, `DiskHistory` v3; `ChangesRefused` appended in 0.2, `CanRestartSensors` in 0.2.3, `HourlyHistory` in 0.3.0, `MemoryTemperaturesEnabled`, `GpuEnabled` and `CalculatedHistory` after it, within v4)* |
| 8 | `ResetMinMaxRequest(SensorIds[]?)` | client → server | Restart min/max for these sensors (null = all; that also sets `MinMaxResetUnixMs`). Requests arriving between two polls are merged (at most 10,000 ids). *(v3)* |
| 9 | `ScreenFrameRequest(HardwareId, Jpeg)` | client → server | One picture for a cooler screen (`docs/SCREEN-PIPE.md`). `HardwareId` is a catalog hardware id with a `Screen` (from SpaceDeck's FanControl plugin, e.g. `lianli:/LianLi/0`); `Jpeg` is 1 byte – 256 KiB, starts `FF D8`, ends `FF D9`, has exactly one frame header before its first scan, baseline (SOF0) or progressive (SOF2) with 1 or 3 components and the screen's width and height, and then a scan (SOS) (the collector checks only those, it never decodes). Only from a client that may change things ([Permissions](#permissions)); others' frames are dropped and counted. At most 30 frames a second per screen; the collector keeps only the newest per screen, passes each on once to `\\.\pipe\SpaceDeck.Screen`, and drops one it couldn't pass on within 5 s. Frames that don't qualify are dropped and counted, never answered. *(v4)* |
| 10 | `StabilityMessage(BootUnixMs, LogbookFromUnixMs, WheaThisBoot, WheaInLogbook, LastWheaUnixMs?, LastUnexpectedShutdownUnixMs?, WheaPerDay[], RecentWhea[], CrashReports[], Problem?, Scanning)` | server → client | The stability logbook and crash reports ([below](#stability-logbook-and-crash-reports)). After the catalog when the collector has one (first with `Scanning = true` while it reads the System log), then whenever it changes, at most every 5 s. Never sent by a replay collector. *(appended in 0.2 within v4)* |
| 11 | `RestartSensorsRequest()` | client → server | "Restart sensors": the collector closes and reopens its hardware sources (LibreHardwareMonitor, the GPU reader with a fresh restart count, the plugin bridge keeps its feed), as after a sensor-group change, without restarting the service. Requests arriving before the reopen count once; reopens happen at most every 5 s. Only from a client that may change things ([Permissions](#permissions)); a refused one is answered like a refused `SetConfigRequest`, an accepted one isn't answered (the new catalog and status follow). Send it only when `CollectorStatusMessage.CanRestartSensors` is true. *(appended in 0.2.3 within v4)* |
| 12 | `RestartCoolerUsbRequest(SentUnixMs?)` | client → server | The user pressed "Restart cooler USB" ([below](#restarting-the-coolers-usb-connection)). It names no device: the collector finds the cooler itself. `SentUnixMs` is when the user pressed: without it, or more than 3 s from the collector's time, the press is refused. Only on a press, never automatically; only to a collector that has sent key 13; only from a client that may change things ([Permissions](#permissions)), and a refused one is answered like a refused `SetConfigRequest`. Otherwise the answer is a fresh key 13. *(appended in 0.3.0 within v4)* |
| 13 | `CoolerRestartMessage(Block, Stage, SilentSinceUnixMs?, PumpRpm?, CpuCelsius?, AvailableAtUnixMs?, PumpAlarm, CoolantCelsius?, LastRun?, PumpHeader?, PumpElsewhere?)` | server → client | Whether the cooler's USB connection may be restarted now (`Block`: 0 = yes, else the reason) and how the last restart went (`Stage`: 0 none, 1 working, 2 the cooler answers again, 3 still no answer, 4 Windows refused). `LastRun` is `CoolerRestartRun(StartedUnixMs, Attempts, ExitCode?, PumpBeforeRpm?, PumpLowestRpm?, StoppedBy, PumpHeader?)` (`StoppedBy`: the check that kept the collector from another try after Windows refused, as a `Block` value; 0 = none). `PumpHeader` names the header `PumpRpm` is from, `PumpElsewhere` another one that turns while that one has read 0 rpm all along or there is none. After Hello, before the statuses, and when it changes (changed numbers alone at most every 5 s, and none while the cooler answers). Never sent by a replay collector. *(appended in 0.3.0 within v4)* |
| 14 | `SetCalculatedRequest(Columns[])` | client → server | What the collector works out at every reading and keeps with its history ([below](#disk-history-v3)), instead of what was asked for before; at most 32 are taken, and invalid ones are dropped. A column is `CalculatedColumn(Operation, Inputs[], Scales[], Offsets[])`: `Operation` 0 sum, 1 average, 2 min, 3 max, 4 first minus the others, on the inputs after each one's `× Scale + Offset`. Not answered, and a refusal isn't either. Send it only to a collector whose status has `CalculatedHistory`. *(appended after 0.3.0 within v4)* |

**Versions:** v1 = keys 0–6. v2 adds key 7 and the `ControllersEnabled`/`Persist` fields on key 5. v3 adds key 8 and the long-history fields. v4 adds key 9 and `HardwareInfo.Screen`. `CollectorStatusMessage.ChangesRefused` (key 12) was appended later without a version bump, as it changes nothing for either side: older clients skip the extra field, and an older collector never sends it (null, as when allowed) and takes changes from everyone. `StabilityMessage` (key 10) was likewise added without a bump: it only goes from the collector to clients and asks nothing of them, an older client reads it as `UnknownMessage` and skips it, and an older collector simply never sends it (the app's Stability page then says the collector hasn't sent a logbook). A bump would only make the app warn about an older collector that is otherwise fully compatible. `RestartSensorsRequest` (key 11, client → server) and `CollectorStatusMessage.CanRestartSensors` (key 13) were added the same way in 0.2.3: an older collector never sends the flag (false), so the app hides "Restart sensors" and never sends the request to it (one that got it anyway reads it as `UnknownMessage` and skips it); an older app skips the flag and never sends the request. Keys 12 and 13 (0.3.0) likewise: an older collector never sends `CoolerRestartMessage`, so the app shows the button unavailable ("Update SpaceDeck's background service first.") and never sends the request; an older app skips the message. `CollectorStatusMessage.HourlyHistory` (key 14, 0.3.0) likewise: collectors wrote the hourly files since 0.2.3 but answered from them only later, also after the first builds called 0.3.0, so the version doesn't tell; without the flag the app asks for no more than 7 days and says so. `MemoryTemperaturesEnabled` and `GpuEnabled` (after 0.3.0; keys 5 and 6 of `SetConfigRequest`, 15 and 16 of `CollectorStatusMessage`) likewise: an older collector doesn't send them (null), so the app shows no switch and says to update the service, and it would skip them in a request; an older app doesn't send them (null, unchanged) and skips them in the status. `SetCalculatedRequest` (key 14) and `CollectorStatusMessage.CalculatedHistory` (key 17) likewise, after 0.3.0: without the flag the app sends nothing and works calculated sensors out from their inputs' averages, as before. `ValuesMessage.Held` (key 6) likewise, after 0.3.0: an older app skips it and shows `Values`, and an older collector never sends it, so nothing counts as a repeat. An enum value a client doesn't know (a newer collector's reason) means "not possible now". The app compares `HelloMessage.ProtocolVersion` with its own and warns on the Diagnostics page. Since v3, `FrameCodec.ReadAsync` returns `UnknownMessage` for a frame it can't decode (unknown union key from a newer peer) and readers skip it, so mismatched versions no longer drop the connection. (A v2 app still can't read v3-only messages, but the server never sends key 8.)

**How far back a collector answers** (0.3.0): `CollectorStatusMessage.HourlyHistory` says it. When true, history requests
also read the hourly files, so a range may start 366 days ago. A collector without it answers such a range with minute rows
only (7 days), without an error; the app then asks for what the collector has and says so (`HistoryReach`). The version in
`HelloMessage` doesn't tell: the first development builds called 0.3.0 had no hourly answers.

## Disk history (v3)

`%ProgramData%\SpaceDeck\history\`:
- `raw-yyyyMMdd-HH-<hash>.sdh` — every sample, one file per UTC hour, kept `DiskRawHours` (24).
- `min-yyyyMMdd-<hash>.sdh` — min/avg/max per minute, one file per UTC day, kept `DiskMinuteDays` (7).
- `hour-yyyyMM-<hash>.sdh` — min/avg/max per hour, one file per UTC month, kept `DiskHourDays` (366). Built from the minute rows when an hour ends (also, at the first start, from minute files already there); the average is the mean of the minutes' averages. Tier number 2 in the header. Collectors before 0.2.3 don't read or delete these files (they only count their size). Holds every sensor that has minute rows in that hour. Since 0.3.0 a column with the id `spacedeck:minutes-of-hour` says in how many minutes of the hour there were readings, and `spacedeck:minutes-of-hour/<sensor id>` the same for a sensor that had fewer. A `-fix` before `.sdh` marks values added later to hours an older collector saved without some sensors; rows for the same hour belong together. Minute files are kept past their days until they are in here.
- Calculated sensors (after 0.3.0), in all three: two columns each after the catalog's sensors. `spacedeck:calculated/<hash>` has the results, NaN when inputs were missing (a sum and a difference need all of them, the others at least one); `spacedeck:calculated/<hash>/recorded` is 1 or 0 in every reading, so its average is the share of readings with a result, and NaN means nothing was recorded then. The hash is of the operation, the inputs and their corrections: after a change to those, new columns start. The sensor's own factor, offset and correction are applied by the app. Where nothing was recorded, or only a part of an hour, the app works the value out from the inputs' averages and says so. `calculated.json` beside the files has the columns asked for last. Older collectors skip both.
- Format: `"SDH1"`, Int32 tier (0 raw, 1 minute, 2 hour), Int32 sensor count, the sensor ids (.NET BinaryWriter strings), then fixed-size little-endian records: Int64 Unix ms + Float32 per sensor (raw) or 3 × Float32 per sensor, min/avg/max (minute, hour); NaN = no reading. `<hash>` = FNV-1a of the id list; a catalog change starts a new file.
- Size cap `DiskHistoryMaxMB` (1024): oldest raw files are deleted first, then minute files. Hourly files keep a reserve of an eighth of the cap (at most 128 MB) that the other tiers can't take; past their reserve, the oldest hourly files go first. About 90 MB per day of raw data, 4.7 MB per day of minute data and 28 MB per year of hourly data for ~270 sensors at 1 s.

### Permissions

Any signed-in user may connect and read, but requests that change machine-wide state — `SetConfigRequest` (with `Persist` the service, as SYSTEM, writes `%ProgramData%\SpaceDeck\collector.json`; reopening sources can wake disks or touch USB controllers FanControl owns), `ResetMinMaxRequest` (for every client), `ScreenFrameRequest` (what the cooler shows), `RestartSensorsRequest` (reopening the hardware, as a sensor-group change does), `RestartCoolerUsbRequest` (Windows restarts a USB device) and `SetCalculatedRequest` (what goes into the history files) — are taken only from a client that is:

- **SYSTEM**, or **elevated** ("Run as administrator": `TokenElevation` says so, or, with UAC off, the Administrators group is enabled in the token; an administrator's normal, UAC-filtered token doesn't count), or
- the **account the collector runs as** (a replay or development collector started by this user; for the service that is SYSTEM), or
- a user in the **active console session**: the client's token session id equals `WTSGetActiveConsoleSessionId()`, i.e. whoever is signed in at the PC's own screen. Not over Remote Desktop, and not another user signed in in the background (fast user switching).

The collector decides when a client connects, from its token: it impersonates the client (`ImpersonateNamedPipeClient`, through `RunAsClient`; the identification level SpaceDeck's clients connect with is enough to read a token) and reads the thread token as itself. If Windows doesn't allow that yet (it may refuse before the client has written anything), it reads the token of the client's process (`GetNamedPipeClientProcessId`, `OpenProcessToken`); that is only what the client is *told*. Before the first change such a client asks for is applied, the collector reads the token of the connection itself, which works once a request has been read, and that one counts. A token it can't read counts as refused. The rule is applied again at every change request and once a poll, with the console session of that moment: an app that was refused over Remote Desktop may change things as soon as its user is back at the PC's screen, and one whose user was switched to the background no longer may. Each time the answer changes the client gets a fresh `CollectorStatusMessage`. The log says who connected and whether it may change things ("Client 3 connected (session 1 (console); may change …)").

A client that may not change things learns it without asking: every `CollectorStatusMessage` it gets carries `ChangesRefused` (the reason, for the user). The app then disables the sensor-group switches and the poll interval, shows the reason in Settings, under the min/max reset and for a cooler screen that is on, and doesn't send. If it sends anyway, a refused `SetConfigRequest`, `ResetMinMaxRequest`, `RestartSensorsRequest` or `RestartCoolerUsbRequest` is not applied and is answered with the current `CollectorStatusMessage` whose `ConfigError` is the reason (at most one such answer waits to be written per client; the first refusal per connection is logged); a refused `ScreenFrameRequest` is dropped and counted, never answered. A restored backup's collector settings are sent only when the collector takes changes from the app; otherwise the app says why and drops them.

**Data folder:** `%ProgramData%` lets every user create files, so at start the service (and `Install-Collector.ps1`) gives `%ProgramData%\SpaceDeck` a protected ACL — SYSTEM and Administrators full control, Users read — and takes out of use anything inside that is a link (junction, symlink) or not owned by SYSTEM, Administrators or TrustedInstaller (links are deleted — only the link, never its target; files and folders are renamed to `*.untrusted`, never deleted; a `collector.json` written by a normal user ends up as `collector.json.untrusted`). Entries owned by SYSTEM, Administrators or TrustedInstaller are never touched, and every change is logged as a warning. A folder set aside as `*.untrusted` is locked at every start (its owner can still read it but no longer write to it or change its ACL, and the data folder's ACL no longer propagates into it), and links inside it are removed too, so re-applying the ACL can never reach a hard link's target. `Install-Collector.ps1` first makes Administrators the owner of entries owned by the admin running it (e.g. history from an elevated test run), so they aren't set aside. If the folder itself is a link or owned by someone else, the service doesn't use it: no `collector.json`, no logs, no disk history, and `Persist` reports a `ConfigError`. Run `Install-Collector.ps1` again (it makes Administrators the owner) and restart the service; don't delete the folder, it holds the history.

### Restarting the cooler's USB connection

A Lian Li Galahad II LCD can stop answering on USB while its pump goes on. What helps is Windows stopping and starting the
USB device. The collector does that when the user presses the button, and only then (`CoolerUsbRestarter`; rules, words and
their tests in `src/SpaceDeck.Core/Cooling`). It never opens the cooler and sends nothing to it: it runs
`%SystemRoot%\System32\pnputil.exe /restart-device <instance id>`, with an id from Windows' own list of present USB devices.

Every check must hold at the moment of the press, and once more after the restart was written down (6.), right before Windows
is asked; a missing reading counts as a failed check:

1. The FanControl plugin reports exactly one cooler, with a screen (it lists one for products 0416:7391 and 0416:7395 only), and
   Windows lists exactly one such USB device (`USB\VID_0416&PID_7395\…` or `…7391\…`, the whole device, not an interface).
2. The plugin's `health` line has said `notAnswering` for at least 2 minutes (and isn't older than 75 s).
3. The motherboard's pump header (a fan sensor of the board with "Pump" in its name; the lowest if there are several) reads at
   least 1,500 rpm now and did for the last 10 s, without a gap. Never the cooler's own pump reading. When every value of that
   header's chip has stayed the same to the last bit for 5 s and three readings (`FrozenBoardWatch`; another program holding the
   chip causes that), the speed is an old one and counts as missing, here and for the watch below. A speed that just jumped
   and waits for a second reading to confirm it (`SpeedGlitchFilter`) counts as missing here, and a reading counts from when
   the hardware was read, not from when it is published.
   Only the header's name says "pump": the cooler's pump may be connected to another header, and a case fan to this one. So all
   words name the header, and the question before a restart asks the user to go on only if the cooler's pump is on it.
4. The hottest CPU temperature is below 70 °C.
5. The client may change things ([Permissions](#permissions)).
6. No restart is under way, the last one was at least 10 minutes ago, and there were at most nine in the last 24 hours. Restarts
   are written to `%ProgramData%\SpaceDeck\cooler-usb-restarts.txt` before they start (in one step, so a full disk can't
   empty the file), so this holds across service and PC restarts. When that can't be written, or the file holds anything but
   those times, there is no restart (a failed write is tried again after a minute; to allow it again, delete the file and restart the service; the log and the app name it).
   A press that fails the second look counts as a restart all the same.
   A file that can't be opened at the moment is tried again every 10 s; until then `Block` is `CannotReadTimes`.

   The limits don't follow the PC's clock (`CoolerRestartTimes`). While the PC runs, a restart's age grows by the time since
   the PC started, and a clock that is set only moves the times shown. The file's last line, `looked <clock> <time since the
   start>`, tells the next service how far the clock was moved meanwhile. After a start of the PC only the clock can say how
   long it was off, so after any earlier restart 10 minutes must also have passed since the start (`PcJustStarted`), and a
   recorded time the clock contradicts (it is later than now) counts as the moment the PC started. If that is why ten count
   within 24 hours, `Block` is `ClockUnsure` instead of `TooManyToday`; it ends at the latest after a day of the PC being on.
   A clock put forward while the PC is off can't be noticed: then the limit per day may end early, the 10 minutes still hold.

A press that can't be honoured is refused, never kept for later; also one that is more than 3 s old when the collector gets to
it. Presses less than 1 s apart count as one, and the same refusal is logged at most every 10 minutes. The pipe knows accounts,
not programs: any program of the user at the PC's screen can send this request, and then meets the same checks and limits.

If Windows refuses (exit code other than 0, usually a program holding the cooler open), the collector tries at most twice more,
5 s apart. Right before each further try all six checks must hold again (in the sixth, the press's own entry doesn't count), for
the same device and the same client. If the cooler answers by then, there is no further try and the restart ends as "answers
again" once a coolant reading arrives; if any other check fails, it ends as "Windows refused" with the check in `StoppedBy`. Windows gets 30 s;
after that the collector stops waiting but doesn't end `pnputil`, which could leave the cooler stopped. Its answer is still
taken when it comes within 10 minutes, but a refusal then leads to no further try. The cooler then has 60 s to
answer (plugin state `ok` and a coolant reading). The pump header is watched on every poll from the press until 60 s after
Windows is done, also when that is late: two readings below 1,000 rpm, or none for 10 s, set `PumpAlarm` and end further tries. The log has each step
and the lowest speed, without the device's serial number.

If the service ends during a restart, `pnputil` goes on by itself. A service that starts less than 2 minutes after a recorded
restart shows it as under way and watches the pump and the cooler again (30 s to open the hardware, then the usual 60 s; the
pump's 60 s count from its first reading). A missing pump speed counts once 30 s have passed and the service reads the CPU, or
after 2 minutes at the latest; that alarm ends if the pump then reads 1,000 rpm or more twice in a row. The
same holds when the sensors are opened again or the PC sleeps while the pump is watched: the time without readings is no alarm
by itself, the 60 s start over at its next reading, and it counts as missing once the CPU has been read again for 10 s, or 10 s
after the limit (2 minutes since its last reading; 30 s after a sleep). An alarm from before the interruption stays. The service
never asks Windows again after its start, and what Windows answered is unknown. Between the two there is no pump watch.

### Stability logbook and crash reports

The collector (not a replay) reads Windows' System log on its own thread pool work, never on the poll thread
(`src/SpaceDeck.Collector/Stability`; decoding in `src/SpaceDeck.Core/Stability`, unit-tested with sample events):

- **WHEA logbook.** `Microsoft-Windows-WHEA-Logger` events of the last 30 days at start (newest first, at most 2,000;
  more and `LogbookFromUnixMs` starts at the oldest one read), then live through an `EventLogWatcher`. An event seen both
  ways counts once (by record id and time). Windows also logs harmless notes under this provider (event 3, a boot record,
  at every start of some PCs): events of level 0, 4 or 5 are left out and only named in the log, unless their id is one
  that always reports an error (17–20, 46, 47). Each becomes a `WheaEventInfo(TimeUnixMs, EventId, IsFatal, Component, ErrorSource,
  ErrorType?, Details?, RecordId)`: level 1–2 is fatal, 3 corrected; component, error source and error type come from the
  event's message where Windows gives them in English ("Reported by component: Processor Core", "Error Type: Cache
  Hierarchy Error"), else from the event id and the numeric `ErrorSource` (`WHEA_ERROR_SOURCE_TYPE`). `Details` is the
  PCIe device ("Primary Device Name") or the processor's APIC id and MCA bank. Counts: `WheaThisBoot` (since Windows
  started), `WheaInLogbook`, `WheaPerDay` (`WheaDayCount(Day "yyyy-MM-dd" local, Corrected, Fatal)`, newest first, days
  without events left out); `RecentWhea` holds the newest 200. `LogbookFromUnixMs` is 30 days back, or the oldest event
  still in the System log when that's younger. "N hours since the last hardware error" (the app) is the time since the newest of
  `LastWheaUnixMs`, `LastUnexpectedShutdownUnixMs` and `LogbookFromUnixMs`.
- **Crash reports.** For every Kernel-Power 41 of the last 30 days without a full report, the collector matches the
  BugCheck 1001 (`Microsoft-Windows-WER-SystemErrorReporting`) and EventLog 6008 logged around the same start (up to
  30 min after the 41, or 10 min before it; each record belongs to one crash only) and writes a `CrashReport` to
  `%ProgramData%\SpaceDeck\crash-reports\crash-<yyyyMMdd-HHmmss>-<record id>.json` (UTC time of the 41; indented JSON,
  enums by name). The stop code and its four parameters come from the 41 (`BugcheckCode` is decimal there), or from 1001
  when the 41 has none; known codes get a name, a plain-English meaning and notes per parameter (`BugChecks`). A
  non-zero `PowerButtonTimestamp` (or `LongPowerButtonPressDetected`) means the power button was held; code 0 without it
  means power loss or a hard reset. The dump is the file 1001 names, else a `%SystemRoot%\Minidump\*.dmp` or
  `MEMORY.DMP` written between the last reading and 30 min after the start (only for a blue screen, and never reaching
  into the crash before or after); `DumpWritten` stays null while Windows may
  still log 1001 (the report of this start is looked at again every minute for 15 minutes after the collector starts).
  `WheaNearby` counts WHEA events from an hour before the crash to 10 min after the start (a fatal one is logged then);
  a finished report whose count differs from the logbook's for that time (older versions counted the notes) is corrected.
  `StabilityMessage.CrashReports` carries the newest 20; older files stay on disk.
- **Crash recorder.** `Sensors` in a report come from `%ProgramData%\SpaceDeck\crash-reports\ring`: a fixed-size ring
  (`current.sdr`, 720 slots, at most one sample a second, temperatures, power, voltages, currents, clocks, loads, fans,
  flow and controls only) that a timer writes through to the disk (`FileOptions.WriteThrough`, unbuffered) every 2 s, so it
  survives a blue screen or power cut, which the disk history (written into the Windows file cache) doesn't. Format:
  `"SDR1"`, Int32 slots, Int32 sensors, per sensor id/name/hardware (BinaryWriter strings) and Int32 kind, then slots of
  Int64 ms + Float32 per sensor + the same Int64 again (a slot whose two times differ was cut off and is skipped). A
  catalog change that alters the recorded sensors, or a write error, moves it to `previous.sdr` (one with fewer than 30
  samples doesn't replace a file already there); at start both are moved to `last-run.sdr` / `last-run-previous.sdr`, and the
  two runs before that are kept as `…-2.sdr` and `…-3.sdr`, so a collector that restarts before the report is written
  doesn't lose them. A report takes the newest run that fits the crash and summarizes the 5 minutes before the last reading (last, min, max with its
  time, average per sensor, at most 400) — only when that reading is before the 41, at most 24 h before it, with no
  clean stop (EventLog 6006) and no other 41 in between; otherwise `SensorNote` says why there are none. A report written once keeps its
  readings when the collector restarts.
- **Problems.** A log that can't be read (access, a missing channel) is logged once per kind and sent as `Problem` until it
  can be read again; the collector carries on and looks again 1, 5 and 15 minutes after its start. Recorder write errors are logged once per distinct message; the recorder retries with a new file.

### Ordering guarantees

1. `Hello` is first, followed by `SourceStatus` and `Catalog`.
2. A `Values` frame is only sent after the `Catalog` with the same version. **Clients must ignore `Values` whose `CatalogVersion` doesn't match their current catalog.**
3. Control messages (Hello, Catalog, SourceStatus, HistoryResponse) are never dropped. If a client reads slowly, older `Values` frames are dropped and only the newest is sent.

### Hardware screens (v4)

`HardwareInfo` has a sixth field, `Screen` (key 5): `ScreenInfo(Width, Height)` in pixels, or null. The collector sets it for
hardware SpaceDeck's FanControl plugin lists with a `screen` (`docs/SCREEN-PIPE.md` §1; 1–1024 per side). Older clients
skip the extra field. A replay never has screens.

The collector reports the screen pipe as one more `SourceStatusEntry`, `lianli-screen` (only once a screen is known):
`Ok` with "Screen pipe connected · N frames sent · M dropped · F frames/s" (and, when there are any, "· R refused (another
sender) · from <programs>"; `docs/SCREEN-PIPE.md` §2) while the plugin is connected, `DeviceNotFound` otherwise.
It isn't a sensor source; the app shows it in Diagnostics, not as a banner.

### Sensor identity

- `SensorInfo.Id` is stable across restarts on the same hardware, prefixed by source: `lhm:/lpc/nct6687d/0/fan/1`.
- Layouts, renames and thresholds in the UI key on this id.
- `NominalValue` is set for recognized voltage rails (+12V, +5V, +3.3V, standby rails, CMOS battery).

### Units

Values arrive in canonical units per `SensorKind`: V, A, W, MHz, °C, %, RPM, L/h, GB, MB, B/s, s, mWh, dBA. `Timing` (memory SPD) has no fixed unit. Conversion (e.g. °F) is the client's job; see `UnitFormatter`.

## Collector settings

Optional file `%ProgramData%\SpaceDeck\collector.json`:

```json
{
  "Collector": {
    "PollIntervalMs": 1000,
    "HistorySeconds": 3600,
    "StorageEnabled": false,
    "NetworkEnabled": false,
    "ControllersEnabled": false,
    "GpuEnabled": true,
    "GpuReader": "SeparateProcess",
    "MemoryTemperaturesEnabled": true,
    "DiskHistoryEnabled": true,
    "DiskRawHours": 24,
    "DiskMinuteDays": 7,
    "DiskHourDays": 366,
    "DiskHistoryMaxMB": 1024,
    "CrashRecorderEnabled": true
  },
  "Logging": {
    "LogLevel": { "Default": "Information" }
  }
}
```

- `CrashRecorderEnabled` keeps the last minutes of readings for crash reports (a few hundred bytes written through to the disk every 2 s); off, reports still show what Windows logged, without readings.
- `ControllersEnabled` stays **false** on machines where FanControl (or its plugins) owns USB fan/AIO controllers.
- `GpuEnabled`: `false` reads no GPUs. The app's switch; `GpuReader` keeps how they are read when they are on. Switching on in the app also replaces a `"GpuReader": "Off"`.
- `GpuReader` says where GPUs are read: `SeparateProcess` (default) in the GPU reader child process, which the collector restarts after a crash in a GPU driver library such as NVIDIA's NVML; `InCollector` in the collector itself (such a crash then ends the collector); `Off` not at all. Set in the file, and read when the collector starts. The app only ever replaces `Off`, with `SeparateProcess`, when graphics cards are switched on there; that works at once. Restoring a backup doesn't: with `Off` in the backup's file or in this PC's, its `"GpuEnabled": true` is left out. See [GPU-READER.md](GPU-READER.md).
- `MemoryTemperaturesEnabled`: `false` leaves the memory modules' temperatures blank and off the memory bus (SMBus), which other programs (FanControl, RGB tools) use too and whose lock LibreHardwareMonitor waits for without a limit. For PCs whose log shows slow or stuck polls at a DIMM. The modules' other values stay. The app has a switch for it.
- The app's Settings page edits `PollIntervalMs` and the sensor groups (drives, network, USB controllers, memory temperatures, GPUs) through `SetConfigRequest(Persist: true)`; the collector rewrites the file atomically.
- A file the collector can't read or bind (a syntax error, a duplicate key, `"PollIntervalMs": "fast"`) is ignored: the service starts on its defaults and logs the error. (A bad `Logging:LogLevel` value still stops it.)
- Logs: `%ProgramData%\SpaceDeck\logs\collector-yyyyMMdd.log`, kept 7 days, at most 20 MB per day and 100 MB in total.

### Command line

| Switch | Setting | Notes |
|---|---|---|
| `--pipe <name>` | `Collector:PipeName` | Serve on another pipe (a second collector side by side). |
| `--replay <file>` | `Collector:ReplayFile` (command line only) | Demo/replay mode: play back an `.sdrec` recording or a hardware report (looping) instead of reading hardware. No admin rights needed; disk history is off, `Persist` is ignored (status reports a `ConfigError`), and logs go to `%TEMP%\SpaceDeck-replay\<app process id>\logs` (one folder per replay window). |
| `--parent-pid <pid>` | `Collector:ParentProcessId` (command line only) | Exit when that process exits (the app starts replay collectors this way). |

The command line overrides `collector.json`. `ReplayFile` and `ParentProcessId` are read from the command line only;
the same keys in `collector.json` are ignored, so the file can't put the service into replay mode. The app's Diagnostics (new look: Settings → Troubleshooting) → *Open replay…* starts
`SpaceDeck.exe --replay <file>`, which runs its own collector with `--replay <file> --pipe SpaceDeck-replay-<pid> --parent-pid <pid>`
and keeps its settings in `%AppData%\SpaceDeck\replay-profiles\<file name>` (another recording of the same name gets a folder with a mark of its own).

## Slow, stuck and interrupted polls

LibreHardwareMonitor (`lhm`) is read on its own thread, one device after another, so one slow device holds up the
other `lhm` devices but not the poll: the GPU reader, the cooler, history and clients go on every interval. A poll waits
up to 1 s for an `lhm` read it started itself; while a read an earlier poll started is still running, a poll doesn't
wait for it and goes on with the last values (which the pump check of `RestartCoolerUsbRequest` doesn't count). A read still
running after 8 s makes the `lhm` values null until it returns, and no new one starts before then. Until then the last
numbers are sent in `ValuesMessage.Held`. A place with a number there is a repeat, whatever `Values` says: the app shows
the held number. It may raise an alert or turn on a cooling rule for a fan profile, but ends none, nothing is learned by it,
and the history has no reading there. `Values` is for apps from before `Held` and stays what it was for them: the last number again during the first
2 s of the read, then null. A message that takes the place of one not yet delivered keeps that one's readings as readings
(`ValuesMailbox`, in the collector's client session and in the app). The poll that follows at once on one that waited its
whole interval sends no message when it only has repeats. After 10 s the `lhm`
status is `Error` with the device's name. Opening is waited for 30 s; then the poll goes on without the `lhm` sensors, and
they are added once it returns. The hardware thread runs at a raised priority, so a busy core doesn't hold it up. A restart of the sensors (a group change, "Restart sensors") waits while
an `lhm` read runs, up to 60 s; closing then waits at most 5 s more and leaves a hung read to finish on its own. The
collector's log says which device:

- `Slow poll: 6843 ms. lhm.update 6790 [DIMM #1 3388, DIMM #3 3394], gpu.read 41. Wait before it: 1004 of 1000 ms. …` after a poll
  over 2 s (or twice the interval), or when the wait before it ran over by 2 s (the whole PC stood still). Steps under
  20 ms and devices under 200 ms are left out. At most 20 lines an hour, then one with the number left out.
- `Poll stuck for 30 s in lhm.update (DIMM #1).` while a poll step hasn't returned (at 5 s, 30 s, then every 10 min), and
  `Poll running again after …` when it has.
- `Hardware read stuck for 2 s in lhm.update (Intel Core i9-14900K); … Thread: Ready, CPU 812 ms, priority 10, cores 0x20
  (group 0).` when an `lhm` read runs over 2 s (then every 10 min), with Windows' state of the reading thread (`Ready`:
  waiting for a core; `Wait (…)`: a driver or lock) and the cores it may run on; `Hardware read returned after …` when it has,
  with the processors the read was seen tied to (looked at once a second from 1 s on) and the three programs that used the
  most processor time since the first line, with their base priority. "No program" points to a driver.
- `The poll waited 6.5 s for the hardware read instead of 1.0 s …` when the poll thread itself didn't get to run.

A motherboard chip is read while the collector holds the lock other programs take for it
(`Global\Access_ISABUS.HTP.Method`, for embedded controllers `Global\Access_EC`), waiting up to 250 ms for it. When
another program (FanControl, setting several fans) keeps it longer, the chip's values are null for that poll, never the old
ones; ten times in a row and the `lhm` status says so. The log has the first such miss, and once an hour how many reads
waited over 10 ms and how many gave up.

With status `Ok` the `lhm` message can say what this PC's sensors lack: no processor temperature, no motherboard chip, memory
modules that an earlier start still had (kept in `memory-modules.txt` in the data folder), a PawnIO older than 2.1.

A device whose read fails is blank until it works again, is logged once, and is named in the `lhm` status after three
failures in a row; the others are read as usual. After sleep or hibernation nothing is read for 5 s and `Values` are
all null, so a chip that still reads 0 isn't recorded; for 30 s a fixed voltage (+12V, +5V, +3.3V) that still reads exactly 0
and the first power reading are left out too. The lowest and highest reading of every sensor are the collector's own, taken from
the values it publishes; a fan or pump speed counts once three readings in a row agree on it. Odd fan speeds left out in the last
hour are reported as a source status `fans` (`Ok`, with a message). After an unexpected error the collector opens its sources again;
a second one within 10 minutes ends the process with exit code 1, so Windows restarts the service; so does a pipe or watcher that fails unexpectedly. Disk history that
can't be written for a minute is reported as a source status `history` (`Error`).

A run that ends without a clean stop (crash, exit code 1, power cut) is counted at the next start (`collector.running`
and `unexpected-ends.txt` in the data folder). After 4 in 10 minutes the collector is in a restart loop: it stays up
instead of ending again, waits 2 minutes before it opens the hardware and between tries, and reports a source status
`collector` (`Error`) until it has read for 10 minutes without a failure. A start after a clean stop (the marker is
removed as soon as stopping starts) or after the PC restarted is never a loop.

## Recordings (`.sdrec`)

Gzip-compressed UTF-8 JSON lines (`SpaceDeck.Core.Replay.SensorRecording`):

```text
{"format":"spacedeck-recording","version":1,"createdUnixMs":…,"intervalMs":1000,"description":"…"}
{"catalog":{"version":3,"hardware":[…],"sensors":[…]}}      ← whenever the sensor list changes
{"t":0,"v":[45.5,null,1.208,…]}                             ← one line per poll, ms since the first, catalog order
```

Enums are written as names. Non-finite values are `null`. Readers ignore unknown properties; a `version` above theirs
is refused with "made by a newer SpaceDeck". Loading is bounded (the file may come from anywhere and gzip expands):
at most 200,000 frames, 1,000 catalogs, 20,000 sensors per catalog and 32 million values in all (longer recordings are
cut there), lines up to 16 M characters, and every sensor must have an id. Hardware reports (the app's *Save hardware report* and `spacedeck-cli
json`) load as a one-frame recording; replay adds a little movement so charts look alive.

## Trying it

```powershell
# Run the collector in the foreground (elevated terminal for full sensors):
dotnet run --project src/SpaceDeck.Collector

# In another (normal) terminal:
dotnet run --project src/SpaceDeck.Cli -- connect
dotnet run --project src/SpaceDeck.Cli -- connect --kind fan,control

# A test picture on a cooler screen (FanControl with SpaceDeck's Lian Li plugin running; "?" lists the screens):
dotnet run --project src/SpaceDeck.Cli -- screen-test --hardware lianli:/LianLi/0 --seconds 30
# How many frames a second the path carries (1–30; prints sent, collector-dropped and achieved fps once a second):
dotnet run --project src/SpaceDeck.Cli -c Release -- screen-test --hardware lianli:/LianLi/0 --seconds 60 --fps 30
```
