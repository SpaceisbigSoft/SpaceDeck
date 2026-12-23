# Changelog

What changed in each SpaceDeck release. The newest version is at the top. Each section is also the text of that
version's [GitHub release](https://github.com/SpaceisbigSoft/SpaceDeck/releases) and what the app shows under
About → Updates.

## [Unreleased]

## [0.3.0] - unreleased

A new look, and your own look stays: updating doesn't switch you to the new one until you choose it (Settings → Display →
Look, any entry without "classic"). A new installation starts with it.

Some things change in every look, also if you keep yours. The one to know: **memory sticks now have temperature limits**.
A hot stick's number gets a color, it can notify you, and it can switch to your alert fan profile, if you use those. If
you don't want that, turn its limits off on the Alerts page. The rest is under "In both looks" below.

Update the app and the background service together; the installer
does both. With an older service everything works except restarting the cooler's USB connection. The FanControl plugin
is the same as in 0.2.3.

### Added
- **The new look, in all skins.** Numbers keep one colour; the bar and a symbol say the state: amber with a triangle is
  a warning, red with an octagon is critical, and deep blue is full load, which is no problem. A bar shows its scale and
  one mark for the limit. The skins as they were are in the same list under "As before 0.3", so you can switch back at
  any time.
- **A shorter menu** (new look): Dashboard, Sensors, History, Alerts, Fan profiles, Stability, Screens and Settings.
  Voltages and fans are tabs of Sensors, Recordings a tab of History, and automation a tab of Fan profiles. The sidebar,
  cooler screen, phone, other monitors and other programs are under Screens; Diagnostics and About are in Settings,
  which has a search.
- **A status line on every page** (new look) says in one sentence that all is well, or what is wrong and since when,
  with a button for it, and "Active now" on the Alerts page lists everything. The sidebar can say it in short in a first
  line of its own (Screens, Sidebar; off at first).
  Memory, drives and single CPU cores past a limit are counted too (all cores of a processor as one), but never notify;
  a full drive is named only when there is nothing else to say. A bar reacts at once, the line only to what lasts 3
  seconds.
- **Undo and redo** while editing dashboards (Ctrl+Z, Ctrl+Y), until you close SpaceDeck. The new look also has buttons
  that name the step, "Discard changes", and editing with the keyboard: arrows move a tile, Shift and arrows resize it,
  Delete removes it.
- **Restore my old layout…** SpaceDeck keeps a copy of your dashboards and settings before its first start as 0.3.0.
  This brings the dashboards and the sidebar back; today's are copied to a folder first.
- **Restart cooler USB** (new look), for a Lian Li GA II LCD that has stopped answering: Windows restarts its USB
  connection, so you may not have to shut the PC down. Only when you press it and confirm, never by itself, and only
  while
  - the cooler hasn't answered for 2 minutes and it is the only one,
  - the motherboard reads the pump at 1,500 RPM or more, steady for 10 seconds,
  - the CPU is below 70 °C,
  - the last restart was over 10 minutes ago, with at most 3 in 24 hours. Setting the PC's clock doesn't change that, and
    after an earlier restart it also waits until the PC has been on for 10 minutes.

  Otherwise it says why not. It watches the pump and tells you if it slows down. So far it is tested only against a
  simulated Windows and cooler. If it doesn't help, shut the PC down fully.
- "Move groups to fill a wide window", for each dashboard (while editing in the new look). Off for the dashboards you
  have, on for new ones made in the new look.
- "Limit…" on every sensor in the new Sensors tables, and a list of dashboard windows with their monitors under Screens
  → Other monitors.

### Changed
In both looks:
- **Memory sticks have temperature limits**: the ones the stick reports, else 55 °C (warning) and 85 °C (critical). They
  count like other temperature alerts, also for notifications and the alert fan profile, if you use those. Change them
  or turn them off on the Alerts page.
- **Windows return to their monitor.** The main window, dashboard windows and the sidebar come back after their monitor
  was off or unplugged, and after a restart or sleep (sleep hasn't been tried on a real PC yet), unless you moved them
  meanwhile. They keep their size between
  monitors with different scaling, and the sidebar no longer moves when Windows numbers the monitors differently.
- **A graphics card or processor that is gone** is "Not found" with a button to choose another one, instead of showing a
  different card's readings under its name.
- The cooler screen shows no buttons that nobody can press there.
- The Look list has every skin twice; the ones as before end in "classic".
- Times say the date when it wasn't today.

In the new look only:
- **CPU and GPU load, power and fans at full speed turn blue instead of amber and red**: after 10 seconds at 90 % or
  more, until they were below 85 % for 10 seconds. Clocks stay plain. Used memory and drive space still warn at 80 % and
  are critical at 90 %, unless you changed that.
- Temperatures all use the same scale, 0 to 100 °C, and small graphs a fixed one, so they can be compared. Without a
  limit it says "no limit set".
- When the readings stop, the cooler screen says since when, then goes back to its own picture after about 20 seconds.
- "Show graph" shows a sensor in History without changing the sensors you chose there.
- The sidebar fits itself to the height without text smaller than 12 pixels. If that isn't enough, it scrolls.
- The phone page follows the look you chose on the PC.

### Fixed
- A recording's details are a table again; each sensor was one long line of program text.

## [0.2.3] - 2026-12-23

Steadier readings and sensors that come back by themselves. To get the plugin fixes, also install the new plugin zip in
FanControl. After installing a plugin, look at the Lian Li controls in FanControl: the active profile can come back with
them switched off and without their curve.

### Added
- **"Restart sensors"** on the Diagnostics page (and on a GPU row with a problem) reopens the hardware sensors without
  restarting the service.
- PawnIO installed after SpaceDeck started is noticed within about half a minute, and readings start by themselves.
  Diagnostics also offers "Restart sensors" to start them at once.
- The collector keeps the lowest, average and highest of every sensor per hour for a year (about 100 KB per sensor),
  so a later version can show a year of history. Set the length with `DiskHourDays` in `collector.json`. At the first
  start it fills this in from the minute history already there, which can log a few slow polls for some minutes.
- **The hardware report lists the PC's hardware** under "Detected": the PC and BIOS version, CPU, graphics cards, drives,
  monitors (from their EDID) and USB devices, with cooler, pump, fan-hub and lighting makers (Corsair, NZXT, Lian Li,
  DeepCool, Thermaltake, Cooler Master, ASUS, MSI and others) first. It reads Windows' device list without opening any
  device, and leaves out serial numbers and names you gave your devices. AIOs with no USB cable can't be seen this way.
- `/metrics` has `spacedeck_up` (0 when readings stop) and `spacedeck_last_update_timestamp_seconds`.
- The collector's log names a hardware read that is stuck for over 2 seconds, with its thread's state, and says when it
  goes on.

### Changed
- A slow CPU or motherboard read no longer pauses the GPU, cooler, alerts and history: those keep updating, and the
  CPU, board and other values from the slow read go blank if it takes over 3 seconds.
- **Only temperature, fan and pump alerts switch to the alert fan profile.** A low CMOS battery or an off voltage no
  longer loads the loud profile.
- Reminders say how to stop them, and reach the phone at high priority; only the first message of an alert is urgent
  (breaks through Do Not Disturb).
- A laptop battery's low charge is told once, like voltages, and no longer repeats.
- Within the history size limit, the hourly history has its own share, so new data can't push it out.
- Text that was hard to read is easier to read in 14 skins (including Monochrome's warning colour).
- Clicking a notification opens its page (the update notice opens About).
- Plugin: the log lists every control and reading FanControl was given, and a cooler screen frame that takes over a
  second is cut short so it can't hold up the pump and fan commands; frames then pause for 15 seconds.

### Fixed
- Fan and pump speeds no longer show single misreadings: a header that now and then reads one sample far too high
  (often exactly double) or far too low (seen on a Lian Li TL wireless fans' header, ~50 times an hour) now shows the
  steady speed, in the live value, min/max, charts, history and alerts. A large real change in speed shows one
  reading later. The collector log counts the misreadings it left out, once an hour.
- GPU sensors no longer stay blank until a reboot after repeated GPU reader crashes, a graphics driver that wasn't
  ready at start, or sleep. When a busy GPU's values stop changing for a minute, the GPU reader is started again;
  if they freeze again soon after, they go blank instead of showing a calm false number.
- A collector that kept failing at start was restarted by Windows every 10–20 seconds without end. After four
  unexpected stops in 10 minutes it now stays on, tries again every 2 minutes and shows the problem in the app.
  A clean stop, a Windows shutdown or an update reboot doesn't count.
- Motherboard sensors no longer vanish without a message when finding the Super I/O chip again fails.
- **AMD Ryzen CPU temperature alerts** by default start at 100 °C (warning) and 105 °C (critical), up from 96 and
  100 °C. Zen 4 and Zen 5 chips run at 95 °C under full load by design and briefly go a few degrees over it, so every
  stress test warned.
- A load that can't be real (below 0 %, or a graphics engine "D3D …" load far above 100 %) is replaced by the last good
  reading, in the live value, min/max, charts and history. Seen on an RTX 4080 as a minimum of -252,158 %. The collector
  log counts them, once an hour.
- Sensors of one kind with the same name on one device are numbered ("D3D Copy #1", "#2" …), so they can be told apart.
- CPU thread loads reported as "CPU Core #1 … #32" on a 16-core CPU are named "CPU Core #n Thread #1/#2", so the
  per-core tiles show 16 cores.
- An unplugged Lian Li cooler is shown as a problem, not as normal.
- A critical phone alert that couldn't be sent is tried again every 15 minutes while it lasts, still as urgent. One
  that started in quiet hours reaches the phone as a new alert, not as a reminder.
- Warnings stay visible in the notice bar next to a lasting sensor error.
- The phone page uses each skin's fonts.
- Voltage bars turn red when a rail is critical.
- Four texts that said the wrong thing: on the fan profile picker, the tile editor's limits, the sidebar settings and the
  History page's CSV export.
- Plugin: saved controller numbers could rarely be lost at start; a collector that refuses the plugin no longer fills
  the plugin log; fewer repeated wireless log lines.

## [0.2.2] - 2026-12-20

A release about trust: numbers that stopped no longer look live, settings are never lost to a bad read, and warnings
reach you. Nothing about the look changes, except larger labels on the cooler screen. To get the cooler fixes, also
install the new plugin zip in FanControl. If the cooler's readings are gone after the update, install that plugin or
restart FanControl: the older plugin can give up on SpaceDeck while it is being updated.
After installing a plugin, look at the Lian Li controls in FanControl: the active profile can come back with them switched
off and without their curve.

### Added
- **Pump and CPU fan alert from a cold start**: a pump or CPU fan that has run on this PC before and doesn't start now
  raises an alert.
- **"Monitoring stopped" alert** when readings stop for over a minute.
- Critical alerts repeat while they last, less and less often: after 15 minutes, after another hour, then every 4 hours
  (change the first wait or turn it off on the Alerts page). Voltages notify once. One that quiet hours held back is
  told when they end, if it still lasts.
- "Silence until it clears" on the Alerts page stops the notifications of one critical alert.
- The Alerts page shows whether the last phone alert was sent, or why not.
- A message when settings, sensor names or a dashboard couldn't be read or saved. The last good copy of each is kept
  next to the file as `.bak`.
- History shows each point's lowest and highest as a faint band on long ranges (with one or two sensors).
- SpaceDeck says when the cooler stops answering and what to check (needs the new plugin).
- The collector's log names the device behind slow or stuck readings, and `"MemoryTemperaturesEnabled": false` in
  `collector.json` leaves out the memory modules' temperatures.

### Changed
- Phone alerts no longer depend on the Windows notifications switch, and failed ones are tried again. Nothing that was
  off is switched on.
- Cooler screen: titles and units on big numbers are much larger.
- Other PCs can no longer connect to the collector.
- After Remote Desktop or a user switch, SpaceDeck's permissions follow without reconnecting.
- Restoring a backup no longer turns on fan-profile control from phones; this PC's own choice stays.
- Settings a newer version added are kept when you run an older one (from 0.2.2 on).
- The main window says "No data" when the collector is connected but silent.
- The installer includes .NET 10.0.16 with Microsoft's December security fixes, and says so when Windows is too old
  (older than Windows 10 version 2004).

### Fixed
- When readings stop, SpaceDeck shows a dash instead of the last numbers in the sidebar, dashboards, tray and phone page,
  with "No data since 9:14 PM". `/metrics` leaves the values out; `/data.json` sends "-".
- A settings or sensor-names file that was locked or damaged at start could be replaced by defaults, and a power cut
  during a save could leave it empty.
- One failing device no longer freezes the readings of the others.
- Waking from sleep no longer records false zeros or raises false 0 V alerts.
- Fans with a jumpy speed sensor no longer learn a wrong full speed, and wrong ones correct themselves.
- History no longer draws a line through time the PC was off.
- Voltages no longer says all rails are fine when some have no reading.
- PCs without the Lian Li plugin no longer get a permanent notice, and such notices no longer hide active alerts.
- Recordings survive a PC crash and are marked as cut off. Sleep during a recording no longer counts as time past a
  limit, and SpaceDeck says when the end of a CSV couldn't be saved.
- Crash reports and recordings no longer name a fixed limit or "Distance to TjMax" as the hottest temperature, and two
  crashes close together no longer get the same report.
- Updating the sidebar keeps your order and sections whose hardware is missing. Editing charts, text tiles or
  calculated sensors keeps missing sensors in place.
- A short reconnect no longer blanks dashboards or restarts calculated sensors' history.
- An error during startup left SpaceDeck running without a window.
- Applying shortcuts could erase a saved one that another app was using.
- A profile picked in FanControl could go unnoticed by automation, and after a failed switch the picker showed the wrong
  profile.
- A backup this version can't read is refused instead of restoring as defaults, and a damaged dashboard no longer makes
  a backup unusable.
- A cancelled or failed CSV export no longer overwrites the old file. A stalled update download stops after a minute and
  can be tried again.
- A critical alert shows in the notice bar even when some sensors can't be read or settings couldn't be saved.
- The Stability page names stop code 0xB8 correctly, and no longer says that a hardware error (0x124) is rarely a failing
  part.
- A line that Windows' event log refuses no longer ends the service.
- The service restarts after an unexpected error. History and log write failures are no longer silent.
- Phone page: charts follow °F, and retries no longer pile up.
- Dashboard windows could reopen off-screen with monitors of different sizes. Dashboard tabs wrap in a narrow window.
- The privacy note now says that a backup includes the pictures and videos you use, your folder paths and your ntfy
  topic.

## [0.2.1] - 2026-12-05

### Added
- Hardware sections (sidebar): **any row can show as a bar**, one wide bar from the row's name to the right edge,
  optionally with the number after it (numbers line up in one column down the section). Edit the section: under Rows,
  tick **Bar** for each row you want as a bar and **Number** for its number after the bar (a newly ticked bar starts
  with its number; rows with more than one value, like a core's clock and temperature, show numbers). Bar style
  (segments of 10 %, 5 % or 2 %, solid, or accent colour with an end mark) and Fan numbers as (RPM or percent of
  maximum) apply to the whole section. What a full bar means: load, fan duty and other percentages 100 %; a temperature 100 °C; a fan its
  maximum (FanControl's calibration, its speed at 100 % duty, or its highest held speed); memory used its total (VRAM, or all of the RAM); power,
  clocks, voltages and everything else the highest level it has held for a few seconds (remembered across restarts). The
  tile's Color applies to its bars; numbers keep the skin's ink. The GPU section lists load, VRAM, power and fan last.
  Sections that showed fans as a bar or as a small bar beside the number keep that look as bars (5 % segments, the
  solid and accent styles kept); the small bar is gone.
- Hardware sections: **bars change colour near their maximum.** Edit the section → **Near maximum**: the whole bar
  turns amber and then red (from 80 % and 90 % by default, adjustable per section), only the bar's top end past those
  points is coloured, or off. This applies to load, fan duty, percentages, memory used, temperatures (out of 100 °C),
  power (against its recorded peak) and fans with a FanControl calibration. Alert limits still colour any row.
- Hardware sections: **Number colour**: the skin's ink (default), the same colour as the row's bar, or a colour of its
  own. The tile's Color is called **Bar colour** for sections.
- Hardware sections: **Marker with low–high band** bar style (like the Voltages page): a line, a band from the lowest
  to the highest reading since the collector started or min/max was last reset, and a marker at the current reading.
- Hardware sections: right-click → **Reset learned maximums** to learn the fans', power's and other bars' 100 % again
  (FanControl calibrations stay).
- **Stability page**: crash reports (what the sensors showed in the minutes before an unexpected restart, with the
  Windows stop code) and a WHEA log of hardware errors Windows recorded.
- **Notice bar** across the app for a stopped collector, active alerts and paused automation; a count on Alerts.
- Network dashboard: optional **/data.json** (LibreHardwareMonitor-compatible) and **/metrics** (Prometheus)
  endpoints. They need a paired device's token unless you allow them without pairing (Settings); that choice isn't
  restored from backups.
- The sidebar's CPU section can show the liquid cooler's coolant temperature.
- The main window opens where it was left: position, size and maximized (only onto a monitor that is there).

### Changed
- GPUs are read in a separate helper process that restarts itself if the graphics driver hangs or crashes, so a GPU
  problem no longer takes the collector with it.
- A bar's learned 100 % counts only a level held for about 5 seconds, so one misread can't stick as the maximum (fan
  maximums learned the old way are learned again once). Fans without a FanControl calibration take their 100 % from
  their speed while FanControl holds them at 100 % duty, and a fan within 3 % of its 100 % shows full.
- Look: buttons and boxes use the skin's accent, not the Windows one; warnings are amber with a symbol; stalled fans
  and sensors that stopped updating get a small symbol instead of being dimmed; calmer sparklines; tidier settings.
- Security: the collector takes machine-wide changes only from the signed-in console user or an elevated program;
  FanControl's pipes have their own permissions and check who connects; DLLs load only from safe folders; paired
  devices' tokens are stored as hashes and one device can no longer lock pairing for the others; updates download
  only from SpaceDeck's own releases; FanControl's path is checked again right before it is run; backups and dashboard
  files only bring back pictures and videos on local drives.
- SpaceDeck's FanControl plugin: security fixes (L-Connect's files read only when owned by SYSTEM or an
  administrator, stricter cooler commands, OpenRGB server hardening) and upstream FanControl.LianLi 1.1.47.

### Fixed
- The collector looks for the motherboard's Super I/O chip again (10 s, 30 s and 2 minutes after starting) when it
  started without it, so fan, voltage and board temperature readings come back without a restart.
- Recordings: sensors that never changed are left out of "Peaks".
- Cooler screen: still slides get the still-picture quality; large videos decode faster; broken, missing or oversized
  pictures and GIFs are skipped; settings changes no longer wait for the video; backups include the pictures and
  videos your dashboards and cooler screen use.
- The Sidebar builder kept each section's rows but dropped its Color; an accent-style bar now turns amber or red past
  its alert limits.
- A drawing error no longer opens a new error box at every repaint.

## [0.2.0] - 2026-11-27

### Added
- **Cooler screen** for the Lian Li GA II LCD (Galahad II Vision): show a dashboard, a picture, an animated GIF, a
  video or a slideshow of a folder on the cooler's own 480×480 screen, smooth at up to 30 frames a second. Settings →
  Cooler screen: content, fit or fill, background colour, rotation (for a cooler mounted upside down), picture quality
  and frame rate. Moving pictures are kept small enough for the cooler to show them without flicker.
- **Screen-shaped dashboards:** a square editor with a live preview, a built-in "Cooler screen" layout with large
  numbers ("Reset to default layout…"), a new **Picture or GIF** tile, and a picture or GIF as any
  dashboard's background.
- **Lian Li cooler readings** (coolant temperature, pump and fan speed) in SpaceDeck, from FanControl.
- **Screen ring lighting through OpenRGB:** OpenRGB can set the GA II LCD's ring (Direct, Off, Static, Breathing,
  Rainbow, Rainbow Morph, Runway, Meteor). "Save to device" keeps the look across restarts, and the **L-Connect** mode
  gives the ring back to the look saved in L-Connect. In OpenRGB: Settings → SDK Client, add `127.0.0.1` port `6743`.
- Diagnostics shows the cooler screen's frames a second and which program is sending them.

**The cooler screen, the cooler readings and the ring need SpaceDeck's FanControl plugin**, attached to this release as
`FanControl.LianLi-SpaceDeck-<version>.zip` (the MSI doesn't install it; FanControl loads its own plugins). Unzip it and
add `FanControl.LianLi-SpaceDeck.dll` with FanControl's **Install plugin** button. If you used the upstream Lian Li
plugin before, this one takes over its devices; check that your fan curves still point at the Lian Li fans and pump.

### Changed
- Fan and pump sparklines no longer draw a small speed wobble (a pump moving between 3,000 and 3,060 rpm) as drops
  to zero.

## [0.1.2] - 2026-11-03

### Changed
- New app icon: an orange gauge on a dark tile, for the program, tray, taskbar, Start menu and Settings → Apps. The
  tray uses a version drawn for small sizes, so it stays sharp.

## [0.1.1] - 2026-11-03

### Fixed
- Motherboard sensors (voltages, fans and temperatures from the board's Super I/O chip) could stay missing after the
  collector started, when FanControl was reading the board at the same moment. They now appear within a few seconds.
- Uninstalling, upgrading or repairing while SpaceDeck was open left it running without its files. The installer now
  closes SpaceDeck first.

## [0.1.0] - 2026-11-03

First public release.

### Added
- **Dashboards you design:** a 12-column grid of tiles (big numbers, gauges, bars, sparklines, charts, voltage rails,
  fans, core maps, network and disk throughput, clocks), as tabs, in their own windows or as overlays.
- **Screen-edge sidebar** that fits itself to the screen height and hides during fullscreen games.
- **All sensors** in one searchable table; rename, hide or correct sensors, and add calculated sensors.
- **Alerts** with sensible default limits, Windows notifications, sounds, quiet hours and optional phone alerts (ntfy).
- **History:** 24 hours at full rate and 7 days per minute, kept by the collector even while the app is closed; CSV
  export and recording sessions.
- **FanControl profile switching** by hand (window, tray, phone) or with automation rules.
- **Phone and tablet dashboard** in a browser on your home network, paired with a PIN.
- 16 skins, °C/°F, 12/24-hour clock, backup and restore.
- **Installer** with everything included (no separate .NET install), and **auto-update** from About → Updates.
