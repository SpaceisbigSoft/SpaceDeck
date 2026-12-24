<img src="docs/images/icon-256.png" alt="" width="72" align="right">

# SpaceDeck

**Hardware monitoring dashboards for Windows.** SpaceDeck shows your PC's temperatures, voltages, fans, clocks, loads
and power on dashboards you lay out yourself, with alerts, history and automatic
[FanControl](https://github.com/Rem0o/FanControl.Releases) profile switching. Sensors are read by the
LibreHardwareMonitor library, which is built in, on top of the signed PawnIO driver. The only thing to install besides
SpaceDeck is PawnIO; you don't need the LibreHardwareMonitor app or HWiNFO.

![The SpaceDeck dashboard in the classic look](docs/images/dashboard.png)

*The pictures here show the classic look. Since 0.3.0 there is also a new one; both are in the Look list.*

> **Status: early access (0.3).** SpaceDeck is developed and used on one PC; what has not been tried there yet is said
> below and in the [changelog](CHANGELOG.md). Hardware support comes from
> LibreHardwareMonitor, so most desktops and laptops work, but less common boards may show generic sensor names that
> you can rename.

## Features

- **Dashboards you design:** a 12-column grid of tiles (big numbers, gauges, bars, sparklines, charts, voltage rails,
  fans, core maps, network and disk throughput, clocks, pictures and animated GIFs, the readings closest to their
  limits, what is wrong now), with an optional picture or GIF behind all tiles. Several dashboards as tabs, or each in
  its own window or overlay. Undo and redo while you edit.
- **Ready-made dashboards** (new look): one group for each part of the PC, two styles of their own (Headroom and Quiet
  Ruler), and layouts for small screens (1920 × 480, 480 × 1920, 480 × 480), made from the readings your PC has. For each
  section you choose the rows, their order, and which have a bar, a peak or a big number.
- **Screen-edge sidebar:** dock a compact dashboard to the edge of any monitor, [Sidebar Diagnostics](https://github.com/ArcadeRenegade/SidebarDiagnostics) style. It fits
  itself to the screen height and hides during fullscreen games.
- **All sensors in one place:** search, rename, hide or correct any sensor, and add calculated sensors (e.g. CPU + GPU power).
- **Alerts:** sensible limits out of the box, Windows notifications, sounds, quiet hours, and optional phone alerts via
  [ntfy](https://ntfy.sh).
- **History:** the background collector keeps every reading for 24 hours, minutes for 7 days and hours for a year, even
  while the app is closed. The new look shows any time from a minute to a year, one chart for each unit, with alerts,
  crashes and recordings marked; the classic look goes up to 7 days. CSV export and recording sessions with summaries
  are included.
- **Fan profiles and automation:** switch FanControl configs by hand (window, tray or phone) or with rules, such as
  "while a game runs" or "CPU above 80 °C for 30 s". SpaceDeck never writes to fans itself.
- **Cooler screen:** show a dashboard, a ready-made display, a picture, an animated GIF, a video (whatever Windows plays) or a slideshow on
  the Lian Li GA II LCD's own 480×480 screen, smooth at up to 30 frames a second (24 by default), through FanControl
  and SpaceDeck's Lian Li plugin (off until you turn it on). Arrange its dashboard like any other, in a
  square editor with a live preview; the built-in layout fills the screen with large numbers. The plugin also lets
  [OpenRGB](https://openrgb.org) set the cooler's screen ring. If the cooler stops answering, "Restart cooler USB" (new
  look) can ask Windows to restart its USB connection: only when you press it, and only while the motherboard's pump
  header reads at least 1,500 RPM. So far this has only been tested in simulation; if it doesn't help, shut the PC down.
- **Phone and tablet dashboard:** view your dashboards live in a browser on your home network (phone, tablet, Steam
  Deck), paired with a PIN. The connection isn't encrypted: see [Good to know](#good-to-know).
- **Sensor data for other programs:** optional `/data.json` in LibreHardwareMonitor's web-server format (Home
  Assistant's Libre Hardware Monitor integration, Stream Deck plugins, ESP32 displays) and `/metrics` for Prometheus
  and Grafana. See [below](#sensor-data-for-other-programs).
- **16 skins**, each in the new look and as it was before 0.3 ("classic"), °C/°F, 12/24-hour clock, backup and restore,
  and no telemetry.

<p>
  <img src="docs/images/sidebar.png" alt="The screen-edge sidebar" height="420">
  &nbsp;
  <img src="docs/images/history.png" alt="24-hour history in the classic look" height="420">
</p>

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
   - FanControl must be in a folder that only administrators can change, such as Program Files. From Downloads, the
     desktop or `C:\Tools` its plugin is turned away, and SpaceDeck gets no cooler readings and can't use the screen.
   - **Check FanControl afterwards:** installing or updating the plugin can leave the Lian Li controls switched off and
     without their curves. Switch them on, choose their curves again, save the profile, and look at the fan and pump speeds.
   - On a Galahad II Vision LCD (USB `0416:7391` or `0416:7395`, the GA II LCD among them) this plugin lets the pump follow
     the motherboard's pump header. Give that header (**Pump Fan** in FanControl) a curve with a minimum of 60 %, and
     leave it on a safe value in the BIOS too: a fixed high speed, or a curve that reaches full speed well before the
     CPU's limit. The BIOS is what the pump follows while FanControl isn't running.

**Requirements:** Windows 10 (2004 or later) or Windows 11, x64, on real hardware. Virtual machines expose few or no
sensors.

**What's new:** see [CHANGELOG.md](CHANGELOG.md) or the [Releases](../../releases) page.

**Updating:** SpaceDeck can check for new versions (Settings → About and updates, in the classic look About → Updates;
off by default). Installing a new MSI over the old one keeps all settings and history, and your look: the new look of
0.3.0 is an entry in the Look list. The app and the background service belong together; the MSI updates both.
**Uninstalling** (Settings → Apps) removes the program and the service and keeps your data in `%AppData%\SpaceDeck` and
`%ProgramData%\SpaceDeck`.

### Good to know

> [!WARNING]
> - **Anti-cheat:** keep PawnIO up to date. FACEIT blocked PawnIO 2.0.x, whose driver was signed with a certificate
>   that cheat software also used. Version 2.1 and later have a new signature, and PawnIO 2.2.0 has been tested with
>   FACEIT's anti-cheat and SpaceDeck running together. Other anti-cheats may still object to the driver; SpaceDeck can't
>   work around that.
> - **Not a safety device:** readings can be wrong and alerts can be late. Keep your BIOS fan and thermal protections on.
> - **The phone page isn't encrypted:** it uses plain `http`, so the pairing PIN, the key a paired device then keeps, and
>   the readings travel readable through your home network. Someone on the same network who records the traffic could
>   use that key like your device, also to switch fan profiles if you allowed that. Turn the page on only in a network
>   you trust, not in a café or hotel. If in doubt, remove the device under *Paired devices* and pair it again. The same
>   goes for the tokens of other programs, below.
> - **Unsigned installer:** the installer isn't code-signed yet, so Windows SmartScreen may ask you to confirm
>   ("More info" → "Run anyway").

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
  Invoke-RestMethod -Method Post -ContentType application/json -Body '{"pin":"123456","name":"Home Assistant"}' http://192.168.1.20:8187/api/pair
  ```

  It answers with a token, and the program appears under *Paired devices*, where *Remove* revokes it. Home Assistant: enter the
  token as the **password** (any user name). Prometheus: `authorization: { credentials: <token> }` (bearer), or
  `basic_auth` with the token as the password.
- **Allow without pairing** (classic: *Allow these without pairing*) is for programs that can send neither. Then anyone
  on your home network (and anyone on a café or hotel network you allowed SpaceDeck on) can read every sensor reading.
  It's read-only: nothing can be changed through these endpoints, and the dashboard and fan profile switching still need
  pairing. A restored backup never turns it on.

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
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Installer.ps1 -Version 0.1.0
# -> artifacts\installer\SpaceDeck-0.1.0-x64.msi and SHA256SUMS.txt
```

GitHub Actions builds, tests and packages every push. Raising `<Version>` in `Directory.Build.props` and pushing to
`main` publishes that version as a release (tag, MSI, FanControl plugin zip and `SHA256SUMS.txt`); the other ways to
release are listed at the top of `.github/workflows/build.yml`. Nothing is published unless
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
3. Optionally build it on a PC first: `.\scripts\Build-FanControlPlugin.ps1 -OutDir artifacts\plugin-test`
   (`-Commit <sha>` builds another commit without changing the file).

The build and plugin jobs have a read-only token; only the `publish` job, which builds nothing and checks the MSI
against the build job's checksum, creates the tag and release. Report security problems as described in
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
| `docs/` | Pipe protocol, test plan, LibreHardwareMonitor update routine |

</details>

## License and privacy

SpaceDeck is free software under the [MIT License](LICENSE). Third-party components and their licenses are listed in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt): LibreHardwareMonitorLib and its helpers are MPL-2.0, the PawnIO
modules it embeds are LGPL-2.1, HidSharp is Apache-2.0, the rest are MIT. The PawnIO driver and FanControl are
separate projects, installed by you and never bundled or modified; SpaceDeck isn't affiliated with either.

No telemetry. The network dashboard, phone alerts and update check are opt-in; [PRIVACY.md](PRIVACY.md) says exactly
what each one sends.
