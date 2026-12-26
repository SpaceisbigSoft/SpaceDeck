# GPU reader (`SpaceDeck.GpuHost.exe`)

The collector reads GPUs in a child process, so a crash inside a GPU vendor library ends that process and not the
collector service.

## Why

LibreHardwareMonitor reads NVIDIA GPUs through NVIDIA's own libraries (NvAPI and `nvml.dll`). An access violation inside
NVML can't be caught in .NET: it ended the whole collector (seen 2026-11-27, at logon), Windows restarted the service
5 s later, and every client lost its connection, history samples and (on that restart) the motherboard's Super I/O chip.
Other monitoring tools hit the same NVML crashes; their usual advice is to turn NVML off. Moving the GPU group into its own
process keeps the rest of the collector running through such a crash, and costs one small extra process.

## How

- `SpaceDeck.GpuHost.exe` sits next to `SpaceDeck.Collector.exe` (same publish folder, same self-contained runtime; the
  MSI and `Install-Collector.ps1` include it). It opens `LhmSource` with `LhmOptions.GpusOnly`: the GPU group (NVIDIA,
  AMD and Intel together: LHM has one switch for all three), plus the CPU group only because LHM adds Intel's integrated
  GPU only when that group is open. It reads and lists the GPUs only. The collector opens its own LHM with the GPU group
  **off**, so `nvml.dll` is never loaded into the service.
- **Same ids.** The reader builds its catalog with the same `LhmSource`, so sensor ids are unchanged
  (`lhm:/gpu-nvidia/0/temperature/0`) and dashboards, alerts and history carry on. The status entry is named `gpu`
  (Diagnostics, in the new look Settings → Troubleshooting, shows "Sensor source: gpu", in the new look "Graphics card"); `HardwareInfo.Source`/`SensorInfo.Source` stay `lhm`.
- **Protocol.** Standard input/output pipes, nothing else. Once per poll the collector writes one byte (`1`) to the
  reader's input; the reader updates its GPUs and answers on its output with `FrameCodec` frames (4-byte length +
  MessagePack, the app protocol's own messages): `SourceStatusMessage` and `CatalogMessage` after opening and whenever
  they change, then one `ValuesMessage` per request. Only one request is ever outstanding, and the collector waits up to
  250 ms for its answer, so values are as fresh as when it read the GPUs itself (a slower answer is used on the next
  poll). Standard error is logged by the collector (at most 60 lines per start: enough for a .NET stack trace). The end
  of standard input (the collector closed it, or ended) makes the reader close LHM and exit.
- **Supervision** (`GpuHostSource`, on the poll thread; pure parts in `SpaceDeck.Core.GpuHost`, unit-tested):
  - The reader exited, couldn't be started, sent something unreadable, didn't open its GPUs within 60 s, or didn't
    answer a request within 10 s (hung in a driver call): the collector ends it if needed and logs
    `GPU reader crashed (exit code 0xC0000005, access violation), restarting in 1 s.`
  - While a request has had no answer for 3 s the GPU values read blank, as another source's old values do.
  - The reader is in a Windows job of the collector's (`ChildJob`), so Windows ends it with the collector, also when that is
    killed while the reader hangs in a driver.
  - An ended reader that is still there (its thread hangs inside the driver) is remembered (`StuckReaders`). With 3 of them no
    other is started until one is gone, and the `gpu` status says so.
  - Restart delays grow with the crashes in the last 10 minutes: 1 s, 5 s, 15 s, 30 s (`ChildRestartPolicy`). From the 5th
    crash within 10 minutes it is started only every 5 minutes, with an error in the log and the status, never given up
    for good (a driver install can take minutes). **Restart sensors** (Diagnostics, or Settings → Troubleshooting) tries at once.
  - Started again, not counted as a crash:
    - when it found no GPU (a reader started before the display driver was ready never finds one: LHM lists GPUs only
      when it opens): at 10 s, 30 s and 2 min if no GPU was ever seen (then the `gpu` status says "No GPU found"), every
      2 minutes if one was seen before (status `Error`);
    - when it lists a GPU but not every one seen before (`MissingGpuWatch`): 10 s, 30 s and 2 min after that, then left
      alone; the `gpu` status is `DeviceNotFound` and names the missing one. With only a processor's built-in graphics found, once
      after 30 s: the graphics card's driver may have been late;
    - after the PC resumed (at the first poll after the 5 s settle time);
    - when every temperature, clock, power and load value of a GPU (one with a power sensor) stayed bit-identical for
      60 s (`FrozenGpuWatch`): a driver that stops answering mostly leaves LHM's last values in place, and the reader
      keeps sending them. That GPU's values read blank from then on until one of them differs, also from a new reader; it is
      started again every 10 minutes meanwhile, and the status is `Error`. A live card's power changes by milliwatts every read; an idle card can hold one
      temperature, clock and load for minutes, so a GPU without a power sensor is never flagged.
  - While no reader runs, the GPU sensors stay in the catalog and read blank (`GpuHostFeed` keeps the catalog across
    restarts, and min/max with it); the `gpu` status is `Error` with the reason, which the app shows as a banner.
  - Changing the sensor groups (Settings, in the new look under Troubleshooting) or **Restart sensors** reopens every source, which starts a new reader with a
    fresh restart count; that isn't counted as a crash.
- **Starting it safely.** The collector runs as LocalSystem, and so does the reader. It is started by its full path in
  the collector's own folder (`AppContext.BaseDirectory`, under Program Files when installed), never by name, with
  `UseShellExecute = false` and that folder as its working directory. Its first statement restricts its own DLL search
  to the program folder and System32 (`DllSearch.RestrictToProgramAndSystemFolders`), as the collector and CLI do,
  before LHM can load `nvml.dll` by bare name. Nothing on its command line or input chooses a file.

## Setting

`collector.json` → `Collector:GpuReader` (see [PROTOCOL.md](PROTOCOL.md#collector-settings)):

| Value | GPUs are read |
|---|---|
| `SeparateProcess` (default) | in the GPU reader, as above |
| `InCollector` | in the collector itself, as before: a crash in a GPU library ends the collector |
| `Off` | not at all (no GPU sensors; no GPU library is loaded) |

The app's switch "Graphics cards" is a separate key, `Collector:GpuEnabled` (default `true`); `false` acts like `Off` and
leaves `GpuReader` as it is. Switching on in the app replaces a `"GpuReader": "Off"` with `SeparateProcess`.

If `SpaceDeck.GpuHost.exe` isn't next to the collector (a `dotnet run` of the collector project alone, or a damaged
install), the collector logs a warning and reads the GPUs itself, as with `InCollector`.

## Not done

- No job object: if the collector itself is ended while the reader is stuck inside a driver call, that reader can stay
  until the call returns (a reader that isn't stuck exits as soon as its input closes).
- Only GPUs are isolated. Other vendor libraries LHM loads (Intel's `ControlLib.dll` is part of the GPU group, so it is
  covered; FTDI's `Ftd2xx.dll` belongs to the controller group, off by default) stay in the collector.
