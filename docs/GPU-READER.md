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
  (Diagnostics shows "Sensor source: gpu"); `HardwareInfo.Source`/`SensorInfo.Source` stay `lhm`.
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
  - Restart delays grow with the crashes in the last 10 minutes: 1 s, 5 s, 15 s, 30 s (`ChildRestartPolicy`). The 5th
    crash within 10 minutes stops the restarts with an error in the log and the status: GPU sensors read blank until the
    collector restarts.
  - While no reader runs, the GPU sensors stay in the catalog and read blank (`GpuHostFeed` keeps the catalog across
    restarts, and min/max with it); the `gpu` status is `Error` with the reason, which the app shows as a banner.
  - Changing the sensor groups (Settings) reopens every source, which restarts the reader; that isn't counted as a crash.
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

If `SpaceDeck.GpuHost.exe` isn't next to the collector (a `dotnet run` of the collector project alone, or a damaged
install), the collector logs a warning and reads the GPUs itself, as with `InCollector`.

## Not done

- No job object: if the collector itself is ended while the reader is stuck inside a driver call, that reader can stay
  until the call returns (a reader that isn't stuck exits as soon as its input closes).
- Only GPUs are isolated. Other vendor libraries LHM loads (Intel's `ControlLib.dll` is part of the GPU group, so it is
  covered; FTDI's `Ftd2xx.dll` belongs to the controller group, off by default) stay in the collector.
