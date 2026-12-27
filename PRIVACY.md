# SpaceDeck privacy note

**Short version: SpaceDeck has no telemetry, no accounts and no ads. Your sensor data stays on your PC unless you
turn on one of the optional features below, and each of those only talks to the place you chose.**

## What stays on your PC

- Sensor readings, history and recordings: `%ProgramData%\SpaceDeck` (collector: settings, logs, history, crash reports,
  the times of cooler restarts) and
  `%AppData%\SpaceDeck` (app: settings, dashboards, alert rules, sensor names, recordings, replay profiles, the
  alerts of the last year, switches of the fan profile, logs).
- **Other people with an account on this PC can read** the history, crash reports and logs in `%ProgramData%\SpaceDeck`
  (not change them), and the live readings. `%AppData%\SpaceDeck` belongs to your own account.
- **When reading the hardware gets stuck,** the collector's log names the three programs that used the processor most
  in those seconds.
- **Crash reports:** after a blue screen or a sudden restart SpaceDeck saves the readings of the minutes before, the stop
  code and the name of Windows' own memory dump, if there is one. It doesn't copy that dump. Hardware errors come from
  Windows' System log.
- **Your ntfy topic and access token**, if you use them, and the phone page's PIN are in
  `%AppData%\SpaceDeck\settings.json` as plain text. Programs you run can read them.
- **The FanControl plugin**, if you installed it, keeps its logs, the list of Lian Li controllers it has seen and the
  screen ring's colors in `%LocalAppData%\FanControl.LianLi`.
- Hardware reports, diagnostics text, recordings (`.sdrec`) and backups (`.zip`) are only created when you ask, and
  saved where you choose. Nothing is uploaded. Hardware reports, diagnostics text and recordings contain sensor names
  and readings and your hardware model names, and no personal files. A hardware report also lists the hardware Windows
  knows about (PC and BIOS version, CPU, graphics cards, drives, monitors and the names of connected USB devices).
  Serial numbers and names you gave your USB devices are left out; the names makers gave them appear as reported.
- **A backup can contain personal files:** copies of the pictures, GIFs and videos used on your dashboards and the
  cooler screen (up to 64 MB each, 256 MB together). It also holds all your settings, with your PC's name, your
  monitors' names (so that windows find their monitor again; no serial numbers), folder paths (which often include your
  Windows user name) and the address of your ntfy server. Look at what is in it before you send one to someone.
- Backups leave out paired network-dashboard devices, the pairing PIN, the ntfy topic and access token, recordings, past
  alerts, stored history and slideshow folders. Restoring one from another PC doesn't turn on the network dashboard or the
  update check here, nor phone alerts to a server this PC doesn't use yet. Backups made with 0.2.3 or older still contain the ntfy topic: anyone who knows it can read your
  phone alerts on a public server.

## Optional features that use the network (all off by default)

| Feature | Where it connects | What is sent |
|---|---|---|
| **Network dashboard** (Screens → Phone; classic look: Settings) | Only browsers on your own home network (private addresses); requests from the internet are refused. The connection isn't encrypted, so use it only in your home network | Your dashboards and live readings, to devices you paired with the PIN |
| **Sensor data for other programs** (Screens → Other programs; classic look: Settings → Network dashboard) | Same as the network dashboard | Hardware names and every sensor's live reading (`/data.json`, `/metrics`), to programs with a paired token; with "Allow without pairing" (classic: "Allow these without pairing"), to any device on your home network |
| **Phone alerts via ntfy** (Screens → Phone; classic look: Settings) | The ntfy server you set (ntfy.sh by default) | The alert's title and text (sensor name, value, limit) to your topic. On the public server anyone who knows the topic name can read it, so the default topic is long and random. With an `http://` server address, all of it and the access token travel unencrypted |
| **Update check** (Settings → About and updates; classic look: About) | The release page (GitHub) | A plain request for the latest version, with "SpaceDeck/version" as the user agent; nothing about you or your PC |
| **Download and install** (in the same place, only when you click it) | GitHub release downloads | Plain requests for the installer and its checksum file, with the same user agent; nothing about you or your PC |

## Local programs SpaceDeck talks to

- **The SpaceDeck collector** (a Windows service on the same PC), through a local named pipe.
- **FanControl**, if installed: SpaceDeck only asks it to load one of your saved configs.
- **SpaceDeck's FanControl plugin**, if installed: sends the Lian Li readings to the collector and gets the cooler
  screen's pictures from it, through local named pipes.
- **OpenRGB:** when a cooler has a screen ring, the plugin listens on `127.0.0.1`, port 6743, so that OpenRGB can set the
  ring's lighting. Only programs on this PC can reach it, and it changes nothing but the lighting. There is no switch for
  it yet.

## Deleting everything

Uninstalling keeps your data. To delete it, remove the folders `%AppData%\SpaceDeck`, `%ProgramData%\SpaceDeck` and, if
you used the plugin, `%LocalAppData%\FanControl.LianLi`. Files you saved elsewhere (backups, reports, exports) stay where
you put them. On a phone, delete the page's site data in the browser. Alerts already sent are on the ntfy server and in
its app.

## Safety

SpaceDeck shows what the sensors report and can warn you about limits, but it is **not a safety device**. Readings
can be wrong or missing, and alerts can be late or not appear. Don't rely on it to protect hardware, people or
property; your hardware's own protections (thermal throttling, shutdown) remain what keeps it safe. The software is
provided "as is", without warranty (see LICENSE).
