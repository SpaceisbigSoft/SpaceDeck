<img src="docs/images/icon-256.png" alt="" width="72" align="right">

# SpaceDeck

**Hardware monitoring dashboards for Windows.** SpaceDeck shows your PC's temperatures, voltages, fans, clocks, loads
and power on dashboards you lay out yourself. It is free, keeps recording in the background without a time limit, and
after a crash it shows what the sensors read in the minutes before. Alerts and automatic
[FanControl](https://github.com/Rem0o/FanControl.Releases) profile switching are built in. Sensors are read by the
LibreHardwareMonitor library, which is built in, on top of the signed PawnIO driver. The only thing to install besides
SpaceDeck is PawnIO; you don't need the LibreHardwareMonitor app or HWiNFO.

**[User guide](docs/USER-GUIDE.md)** · [Install](#install) · [What's new](CHANGELOG.md)

![The SpaceDeck dashboard: big numbers with their limits, graphs, voltages and fans](docs/images/dashboard.png)

*The pictures show the new look in Monochrome dark, with example readings. The look from before 0.3.0 is still in the Look list,
as "classic".*

> **Status: early access (0.3).** What to expect:
> - **Tested** on one PC: an Intel desktop with an NVIDIA graphics card and a Lian Li GA II LCD cooler, Windows 11.
>   What has not been tried there yet is said below and in the [changelog](CHANGELOG.md).
> - **Expected to work:** other PCs whose chips LibreHardwareMonitor knows, AMD included. Less common boards may show
>   generic sensor names, which you can rename. [Tell us](#found-a-problem) what your PC shows.
> - **Known gaps:** Intel's newest laptop processors (Panther Lake, Arrow Lake-U) show no temperature, clock or power
>   yet, and GeForce RTX 50 cards have no hot spot reading. The texts are in English only.
>
> **Who makes it:** AI writes the code. One person decides what SpaceDeck does and tests it on their own PC, and
> automated tests run on every build.

## Features

- **Dashboards you design:** a 12-column grid of tiles (big numbers, gauges, bars, sparklines, charts, voltage rails,
  fans, core maps, network and disk throughput, clocks, pictures and animated GIFs, the readings closest to their
  limits, what is wrong now), with an optional picture or GIF behind all tiles. Several dashboards as tabs, or each in
  its own window or overlay. Undo and redo while you edit. Rename, duplicate, export or delete one with the three dots beside
  "Edit layout" or a right-click on its tab (new look).
- **Every device on one page** (new look): the starter "Devices" makes a dashboard with a tile for each part of the PC:
  processor with every core, graphics card, motherboard, cooler, memory, drives. Move, resize or remove each like any other
  tile, and do the same with every single reading on it. Each reading has a graph, its lowest and its peak, and each kind of
  reading has its own color, which you can change. New hardware gets its tile by itself.
- **Ready-made layouts for small screens** (new look): 1920 × 480, 480 × 1920 and 480 × 480, made from the readings your
  PC has, with one group for each part of the PC. For each section you choose the rows, their order, and which have a
  bar, a peak or a big number.
- **Screen-edge sidebar:** dock a compact dashboard to the edge of any monitor, [Sidebar Diagnostics](https://github.com/ArcadeRenegade/SidebarDiagnostics) style. It fits
  itself to the screen height and hides during fullscreen games.
- **All sensors in one place:** search, rename, hide or correct any sensor, and add calculated sensors (e.g. CPU + GPU power).
- **After a new graphics card:** choose it once, and SpaceDeck moves your tiles, limits, fan rules and calculated sensors over to
  it.
- **Alerts:** limits out of the box (coolant 45 °C warning and 50 °C critical, AMD Ryzen by model; change any of them), Windows notifications, sounds, quiet hours, and optional phone alerts via
  [ntfy](https://ntfy.sh).
- **History:** the background collector keeps every reading for 24 hours, minutes for 7 days and hours for a year, even
  while the app is closed. The new look shows any time from a minute to a year, one chart for each unit, with alerts,
  crashes and recordings marked; the classic look goes up to 7 days. CSV export and recording sessions with summaries
  are included.
- **Stability:** the hardware errors Windows logged (WHEA), and a report for every blue screen or sudden restart: the
  stop code in plain words, and the temperatures, voltages, clocks and fans of the minutes before. Made for checking an
  overclock or finding out why a PC restarts.
- **Fan profiles and automation:** switch FanControl configs by hand (window, tray or phone) or with rules, such as
  "while a game runs" or "CPU above 80 °C for 30 s". SpaceDeck never writes to fans itself.
- **Cooler screen:** show a dashboard, a ready-made display, a picture, an animated GIF, a video (whatever Windows plays) or a slideshow on
  the Lian Li GA II LCD's own 480×480 screen, through FanControl
  and SpaceDeck's Lian Li plugin (off until you turn it on). Arrange its dashboard like any other, in a
  square editor with a live preview; the built-in layout fills the screen with large numbers. The plugin also lets
  [OpenRGB](https://openrgb.org) set the cooler's screen ring. Moving pictures are experimental: see
  [Cooler screen: moving pictures](#cooler-screen-moving-pictures).
- **Phone and tablet dashboard:** view your dashboards live in a browser on your home network (phone, tablet, Steam
  Deck), paired with a PIN. The connection isn't encrypted: see [Good to know](#good-to-know).
- **Sensor data for other programs:** optional `/data.json` in LibreHardwareMonitor's web-server format (Home
  Assistant's Libre Hardware Monitor integration, Stream Deck plugins, ESP32 displays) and `/metrics` for Prometheus
  and Grafana. See [below](#sensor-data-for-other-programs).
- **16 skins**, each in the new look and as it was before 0.3 ("classic"), °C/°F, 12/24-hour clock, backup and restore,
  and no telemetry.

![The dashboard "Devices": a tile for the processor, graphics card, motherboard, cooler, memory and drives, with a graph for each reading](docs/images/devices.png)

*The dashboard "Devices", one tile for each part of the PC.*

<p>
  <img src="docs/images/sidebar.png" alt="The screen-edge sidebar" height="420">
  &nbsp;
  <img src="docs/images/history.png" alt="History: temperatures with their peaks and limits, and a table with lowest, average and highest" height="420">
</p>

![All sensors in one list, with a small graph, the lowest and highest reading and the limit](docs/images/sensors.png)

![Ten of the ready-made displays for the cooler's screen](docs/images/cooler-displays.png)

*Ten of the 44 displays for the cooler's screen.*

## Install

1. Install the **PawnIO** driver (official signed edition) from [pawnio.eu](https://pawnio.eu). SpaceDeck needs it to
   read sensors; it is never bundled.
2. Download `SpaceDeck-<version>-x64.msi` from [Releases](../../releases) and run it. It installs the app and the
   background collector service, and includes .NET, so nothing else is needed.
3. Open **SpaceDeck** from the Start menu. The first start opens the setup checklist (Settings → Troubleshooting; in the
   classic look **Diagnostics**), which checks each piece and offers a fix where it can.
4. *(Optional)* Install [FanControl](https://github.com/Rem0o/FanControl.Releases) and save one config per fan
   profile (File → Save as…). SpaceDeck finds it and lists the profiles.
5. *(Optional, Lian Li GA II LCD)* For the cooler screen and screen ring, unzip `FanControl.LianLi-SpaceDeck-<version>.zip`
   from the same release and add `FanControl.LianLi-SpaceDeck.dll` with FanControl's **Install plugin** button.
   - **Update FanControl first: the plugin needs V245 or newer.** An older one then shows no sensors at all.
   - **Close L-Connect** and keep it from starting with Windows: it and the plugin can't run at the same time. The
     [plugin's page](https://github.com/SpaceisbigSoft/SpaceDeck.FanControl.LianLi#using-it-with-l-connect) has the
     steps.
   - FanControl must be in a folder that only administrators can change, such as Program Files. From Downloads, the
     desktop or `C:\Tools` its plugin is turned away, and SpaceDeck gets no cooler readings and can't use the screen.
   - **Check FanControl afterwards:** installing or updating the plugin can leave the Lian Li controls switched off and
     without their curves. Switch them on, choose their curves again, save the profile, and look at the fan and pump speeds.
   - **Radiator fans:** let them follow the higher of coolant and CPU temperature (in FanControl a **Mix** curve with
     **Max**), not the coolant alone. When the cooler's USB connection hangs, the coolant reading is gone, and a curve
     that uses only that no longer controls the fans.
   - On a Galahad II Vision LCD (USB `0416:7391` or `0416:7395`, the GA II LCD among them) this plugin lets the pump follow
     the motherboard's pump header. Give that header (**Pump Fan** in FanControl) a curve with a minimum of 60 %, and
     leave it on a safe value in the BIOS too: a fixed high speed, or a curve that reaches full speed well before the
     CPU's limit. The BIOS is what the pump follows while FanControl isn't running. (The header is the one the cooler's
     pump cable is plugged into.)
   - On a Galahad II Trinity the plugin sets the pump speed itself, and the pump keeps the last speed it was given when
     FanControl stops. Never let its curve go below 60 %.
6. *(Optional, phone or tablet)* Turn on Screens → Phone → **Serve on the home network** (classic look: Settings →
   Network dashboard). On the other device, in the same home network, scan the code shown there or type the address into
   the browser, and enter the PIN once. If the page doesn't open, allow SpaceDeck in Windows' firewall for private networks.
   "Add to Home screen" in the phone's browser menu makes it look like an app.

**Requirements:** Windows 10 (2004 or later) or Windows 11 on a real PC with an Intel or AMD processor (x64). Windows on
Arm isn't supported, and virtual machines expose few or no sensors. AMD processors older than Ryzen (FX, A-series)
show no temperature, clock, power or load, because LibreHardwareMonitor 0.9.6 doesn't list them.

**Closing the window:** the first time, SpaceDeck asks whether to keep running in the tray or to end. Alerts, sidebar, phone page
and cooler screen go on only while it runs. Change it in Settings → Start-up and tray (classic look: Settings → Window & tray).

**How to use it:** the [user guide](docs/USER-GUIDE.md) explains every page, with pictures.

**What's new:** see [CHANGELOG.md](CHANGELOG.md) or the [Releases](../../releases) page.

**Updating:** SpaceDeck can check for new versions (Settings → About and updates, in the classic look About → Updates;
off by default). Installing a new MSI over the old one keeps all settings and history, and your look: the new look of
0.3.0 is an entry in the Look list. The app and the background service belong together; the MSI updates both.
It closes SpaceDeck for everybody who is signed in to the PC; the others start it again themselves. The PC needs no restart; when
you update from 0.3.0 or older, the installer may still say so.

**Going back to an older version:** uninstall SpaceDeck first; your settings stay. Uninstalling ends the start with Windows:
0.2.3 and older need it turned on again, 0.3.0 and newer do that themselves.

### Uninstalling, and removing everything

Windows Settings → Apps → SpaceDeck → Uninstall removes the program, the service and the "start with Windows" entry of
the user who uninstalls. It leaves your data, PawnIO and the FanControl plugin. To remove those too:

1. **Plugin** (only if you installed it): close FanControl and delete the folder `LianLi-SpaceDeck` in its
   `Plugins` folder (or `FanControl.LianLi-SpaceDeck.dll` there, if you copied it by hand). Its log and settings are in `%LocalAppData%\FanControl.LianLi`. FanControl then no longer controls
   the Lian Li fans: check that they and the pump still turn.
2. **Your data:** `%AppData%\SpaceDeck` (settings, dashboards, recordings) and `%ProgramData%\SpaceDeck` (history, crash
   reports, logs).
3. **PawnIO:** Windows Settings → Apps → PawnIO. Keep it if you use FanControl, LibreHardwareMonitor or another program
   that reads sensors through it.

### Cooler screen: moving pictures

> [!WARNING]
> **Known problem:** moving pictures can hang the cooler's USB connection. The screen freezes and the coolant reading is
> gone until the connection is restarted; the pump went on in every hang seen so far. It happened seven times on the test
> PC, always with moving pictures, and it can also happen with GIFs and videos. The cause isn't found yet.

So the ready-made displays stand still at first, and moving ones are marked experimental. If the cooler stops answering:

- **Restart cooler USB** (Screens → Cooler screen; in the classic look "Fix…" in the notice bar while the cooler
  doesn't answer) asks Windows to restart its USB connection. It worked in
  four real hangs. It happens only when you press it, and only while the motherboard header named "Pump" reads at least
  1,500 RPM. The question names that header: go on only if the cooler's pump cable is plugged in there.
- If that doesn't help, shut the PC down. If the pump doesn't turn, shut it down at once.
- If it happens again, plug the cooler's USB cable straight into a USB 2.0 header on the motherboard, without a hub or
  splitter.

### Good to know

> [!WARNING]
> - **Anti-cheat:** keep PawnIO up to date. FACEIT blocked PawnIO 2.0.x, whose driver was signed with a certificate
>   that cheat software also used. Version 2.1 and later have a new signature.
>
>   | Anti-cheat | What is known (December 2026) |
>   |---|---|
>   | FACEIT | [Asks for the latest PawnIO](https://support.faceit.com/hc/en-us/articles/360014237259--Forbidden-driver-error-message-and-blocked-drivers) (October 2026). It ran together with PawnIO 2.2.0 and SpaceDeck on one PC on 3 November 2026. |
>   | All others | Unknown: not tried. |
>
>   An anti-cheat may object to the driver at any time, and SpaceDeck can't work around that.
> - **Not a safety device:** readings can be wrong and alerts can be late. Keep your BIOS fan and thermal protections on.
> - **The phone page isn't encrypted:** it uses plain `http`, so the pairing PIN, the key a paired device then keeps, and
>   the readings travel readable through your home network. Someone on the same network who records the traffic could
>   use that key like your device, also to switch fan profiles if you allowed that. Turn the page on only in a network
>   you trust, not in a café or hotel. If in doubt, remove the device under *Paired devices* and pair it again. The same
>   goes for the tokens of other programs, below.
> - **Unsigned installer:** the installer isn't code-signed yet, so Windows SmartScreen may ask you to confirm
>   ("More info" → "Run anyway").
> - **Smart App Control can block it.** Where Windows 11's Smart App Control is on (Windows Security → App & browser
>   control), an unsigned program that Microsoft doesn't know is blocked, and there is no "Run anyway":
>   [Microsoft allows no exception for a single app](https://support.microsoft.com/windows/smart-app-control-faq-285ea03d-fa88-4d56-882e-6698afdb7003).
>   Please don't switch this protection off just for SpaceDeck; wait for a signed version instead.
> - **How much it uses:** SpaceDeck's own processor and memory use hasn't been measured properly yet, so there are no
>   figures here.

### Sensor data for other programs

Screens → Other programs, in the classic look Settings → Network dashboard → *Sensor data for other programs* (both off
by default, and only while the network dashboard is on):

- **`/data.json`**: the same tree LibreHardwareMonitor's remote web server serves (hardware → "Temperatures", "Fans"…
  → sensors, values like `45.0 °C`, LHM's own sensor ids), so tools written for LHM work unchanged. In Home Assistant,
  add the **Libre Hardware Monitor** integration with this PC's IP address and the port.
- **`/metrics`**: Prometheus text format, one gauge per sensor in base units (°C, volts, watts, hertz, bytes, percentages
  as 0–1 ratios), e.g.
  `spacedeck_sensor_value{id="lhm:/intelcpu/0/temperature/0",hardware="…",name="CPU Package",type="temperature",unit="celsius"} 45`.
  `spacedeck_up` is 1 while readings come in and 0 when they stopped (alert on it), and
  `spacedeck_last_update_timestamp_seconds` says when the last one was taken.
- **Port:** the dashboard's port (8187), and optionally a second port that serves only these two, such as 8085 (the
  port LibreHardwareMonitor and its clients use; pick another if LibreHardwareMonitor itself runs on this PC).
- **Access:** home-network addresses only, like the dashboard. Use this PC's IP address or its name in the URL
  (other host names are refused). By default a program must send a paired device's token. Get one by pairing it like a
  browser, from any PC on the network, with the PIN shown under Screens → Phone (classic: Settings):

  ```powershell
  Invoke-RestMethod -Method Post -ContentType application/json -Body '{"pin":"123456","name":"Home Assistant","for":"data"}' http://192.168.1.20:8187/api/pair
  ```

  It answers with a token that opens only these two addresses (`"for":"data"`; it can't show dashboards or switch fan
  profiles), and the program appears under *Paired devices*, where *Remove* revokes it. Home Assistant: enter the
  token as the **password** (any user name). Prometheus: `authorization: { credentials: <token> }` (bearer), or
  `basic_auth` with the token as the password.
- **Allow without pairing** (classic: *Allow these without pairing*) is for programs that can send neither. Then anyone
  on your home network (and anyone on a café or hotel network you allowed SpaceDeck on) can read every sensor reading.
  It's read-only: nothing can be changed through these endpoints, and the dashboard and fan profile switching still need
  pairing. A restored backup never turns it on.

## SpaceDeck or something else?

- **HWiNFO** knows more hardware and shows more detail about each chip. Take it for looking closely at one part.
- **LibreHardwareMonitor** reads the same sensors as SpaceDeck and shows them in a plain list.
- **SpaceDeck** is for having the readings in view all day, on dashboards, a sidebar, a small screen, the cooler or a
  phone, and for looking back: up to a year of history, and what happened before a crash.

## Found a problem?

[Open an issue](https://github.com/SpaceisbigSoft/SpaceDeck/issues/new/choose); wrong or missing sensors on your PC count
too. What helps most is a **hardware report**: Settings → Troubleshooting → **Save hardware report…** (classic look:
Diagnostics). It lists your hardware and its readings, without serial numbers or personal files. Security problems go
[here](SECURITY.md), not into an issue. [CONTRIBUTING.md](CONTRIBUTING.md) says how to help.

## How it works

```
PawnIO driver (installed separately)
      ▲
LibreHardwareMonitorLib  ── knows the chips and boards
      ▲
SpaceDeck Collector  (Windows service, LocalSystem)  ──named pipe──►  SpaceDeck app (normal user, no admin rights)
```

The collector is the only part that needs administrator rights. It reads sensors, keeps history and serves the app over
`\\.\pipe\SpaceDeck` ([protocol](docs/PROTOCOL.md)). The app is a normal WPF program. The optional network dashboard
is served by the app, on your local network only.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and optionally Visual Studio 2026 (or
2022 17.14+) with the ".NET desktop development" workload.

```powershell
dotnet build SpaceDeck.slnx -c Release
dotnet test SpaceDeck.slnx -c Release
```

Run the pieces during development:

```powershell
# Collector in the foreground (elevated terminal), or install it as a service (elevated):
dotnet run --project src/SpaceDeck.Collector
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Install-Collector.ps1

# The app (normal terminal, with the collector running):
dotnet run --project src/SpaceDeck.App

# Command-line diagnostics:
dotnet run --project src/SpaceDeck.Cli -- list              # every sensor (elevated)
dotnet run --project src/SpaceDeck.Cli -- connect           # live data from the collector
dotnet run --project src/SpaceDeck.Cli -- fancontrol        # find FanControl and its configs
```

Release builds and the installer (Windows, needs nothing beyond the .NET SDK; WiX is restored from NuGet):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Installer.ps1 -Version 0.3.2
# -> artifacts\installer\SpaceDeck-0.3.2-x64.msi and SHA256SUMS.txt
```

GitHub Actions builds, tests and packages every push. A push to `main` publishes the `<Version>` in
`Directory.Build.props` as a release (tag, MSI, FanControl plugin zip and `SHA256SUMS.txt`) when that version has none yet
**and** its section in `CHANGELOG.md` is ready: a date instead of "unreleased", no `<!-- notes -->`, and once the sentence
"The FanControl plugin in this release is 2.0.*n*." with the version that is really built
(`scripts/Test-ReleaseReady.ps1`). Until then a push only builds. The publish job runs in the GitHub environment
`release`: with a required reviewer there, nothing goes out before that person agrees. The other ways to release are
listed at the top of `.github/workflows/build.yml`.

Betas are numbered below the version they lead to (`0.2.90-beta`, then `0.2.91-beta`, before 0.3.0), as Windows doesn't
replace an installed MSI by one with the same number. Nothing is published unless
the installer test passes, and the files of a released version are never replaced: a changed build needs a new version. The installer carries its own .NET runtime, so a .NET security update needs a new SpaceDeck
release: take Dependabot's `dotnet-sdk` update and raise `MinRuntime` in `scripts/Publish-Release.ps1`. The build fails if any NuGet package, direct or
transitive, has a known high or critical vulnerability (lower ones show as a warning).

**Releasing.** The FanControl plugin in a release is built from one exact commit of the fork
[SpaceisbigSoft/SpaceDeck.FanControl.LianLi](https://github.com/SpaceisbigSoft/SpaceDeck.FanControl.LianLi), pinned
in `scripts/FanControlPlugin.commit`, never from whatever its `spacedeck` branch points at. To ship a newer plugin:

1. Get the full SHA of the fork's commit, e.g. the branch head:
   `git ls-remote https://github.com/SpaceisbigSoft/SpaceDeck.FanControl.LianLi refs/heads/spacedeck`
2. Review what changed since the pinned commit (`compare/<old>...<new>` on the fork), then put the new 40-character
   SHA in `scripts/FanControlPlugin.commit` and merge it with a pull request (its CI run builds the plugin from it).
   Name the new version in the changelog's section, with the reminder to check the curves after installing.
3. Optionally build it on a PC first: `.\scripts\Build-FanControlPlugin.ps1 -OutDir artifacts\plugin-test`
   (`-Commit <sha>` builds another commit without changing the file).

The build and plugin jobs have a read-only token; only the `publish` job, which builds nothing and checks the
files against the checksums of the jobs that made them, creates the tag and release. Report security problems as described in
[SECURITY.md](SECURITY.md).

<details>
<summary>Repository layout</summary>

| Path | What |
|---|---|
| `src/SpaceDeck.Core` | Shared model, `ISensorSource`, pipe protocol, formatting |
| `src/SpaceDeck.Sources.Lhm` | LibreHardwareMonitor source, PawnIO and elevation checks |
| `src/SpaceDeck.Sources.LianLi` | Reads a Lian Li Galahad II cooler's status over USB (HID); used by `spacedeck-cli` only |
| `src/SpaceDeck.Integrations.FanControl` | Finds FanControl, lists and switches its configs |
| `src/SpaceDeck.Collector` | Windows service: polls sensors, keeps history, serves the app |
| `src/SpaceDeck.GpuHost` | GPU reader: the collector's child process that reads the GPUs, so a GPU driver library crash can't end the service ([docs/GPU-READER.md](docs/GPU-READER.md)) |
| `src/SpaceDeck.App` | WPF app: dashboards, sidebar, sensors, history, alerts, automation, settings, network dashboard |
| `src/SpaceDeck.Cli` | `spacedeck-cli` diagnostics tool |
| `tests/` | xUnit tests: Core, collector (history, pipes end to end), app logic (Windows only) |
| `installer/` | WiX v5 MSI |
| `scripts/` | Release publish, installer build, test run for CI, development service install |
| `tools/` | For developers, never shipped: `Make-Pictures.ps1` saves pictures of every page with made-up readings |
| `docs/` | User guide, pipe protocols, cooler notes, test plan, LibreHardwareMonitor update routine |

</details>

## License and privacy

SpaceDeck is free software under the [MIT License](LICENSE). Third-party components and their licenses are listed in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt): LibreHardwareMonitorLib and its helpers are MPL-2.0, the PawnIO
modules it embeds are LGPL-2.1, HidSharp is Apache-2.0, the rest are MIT. The PawnIO driver and FanControl are
separate projects, installed by you and never bundled or modified; SpaceDeck isn't affiliated with either.

No telemetry. The network dashboard, phone alerts and update check are opt-in; [PRIVACY.md](PRIVACY.md) says exactly
what each one sends.
