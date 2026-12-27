# SpaceDeck — Phase 12 test plan

## Before a release: 20 steps
The short list for exactly the commit that is released, on Windows, with the MSI that GitHub's build made (its artifact, not a
build of your own). Write the result behind each step. The sections below are the long form, for changes in that part.

**Stop rule, for every step on a real PC:** a coolant, pump or fan reading that was there turns into a dash or "No reading", or
the pump reads 0 RPM, and you didn't stop the service yourself: end every game and stress test at once. Look in FanControl
and at the PC whether the pump and the fans turn. If the pump doesn't, or you can't tell, shut the PC down. Otherwise write
down the time and the step, and put no load on the PC again until the reading is back. Never stop the service, the GPU reader or
FanControl while a load runs.

| # | Step | Expected | Result |
|---|---|---|---|
| 1 | GitHub's Build run of this commit | green: tests, plugin, both installer tests | |
| 2 | `scripts/Test-ReleaseReady.ps1 -Version <v>` (PowerShell 7) | ready, and names the plugin that was tested here | |
| 3 | Copy `%AppData%\SpaceDeck` somewhere safe, install the MSI over the last release | no error; look, tiles, sidebar and history as before. New look: dashboards now fill the width of their window, and the Cooling group shows every fan | |
| 4 | On a PC (or Windows Sandbox) that never had SpaceDeck: install without PawnIO | the last page says that PawnIO is missing; the checklist too | |
| 5 | Real PC only: install PawnIO then | sensors within a minute, no restart; "Looks good" makes a full dashboard | |
| 6 | Restart the PC | the service runs, the app starts as set, no alert at sign-in | |
| 7 | New look: every page once, the window wide and narrow; the same in classic | nothing cut off or overlapping, no error message; a bar with two limits has two marks | |
| 8 | Close the main window | asks once: keep running or end; "keep" leaves sidebar and alerts on, and Settings shows the choice | |
| 9 | Stop the service, start it with the button | dashes after about 5 s, then live again | |
| 10 | Set a CPU limit below the current temperature, put it back | one warning; tile, status line and badge agree; the mark doesn't flicker at the limit; then clear | |
| 11 | History: 1 hour, 24 hours, 30 days, a calculated sensor among them; "Earlier", "Later", zoom and "Zoom out"; export | each loads in seconds; the time before the update is there; the limits' words stand beside the charts | |
| 12 | Edit a dashboard, undo, redo, restart | as you left it | |
| 13 | Backup, change something, restore | the change is gone, the phone still paired | |
| 14 | Phone: pair, watch, close SpaceDeck | live, then "No readings since…" within 10 s | |
| 15 | Two minutes of sleep and one hibernate (a PC that may sleep) | no old number looks live, no alert, windows back in place | |
| 16 | Monitor off and on, with a dashboard window and the sidebar on it | both return at the same size | |
| 17 | Plugin zip of this run in FanControl: controls on, curves chosen | fans and pump turn; coolant and pump show in SpaceDeck | |
| 18 | Cooler screen for an hour with the default settings | still display, readable, coolant reading without gaps; the preview on Screens → Cooler screen shows the same picture | |
| 19 | One day of normal use with `Soak-Monitor.ps1` (section J) | memory and handles flat | |
| 20 | Uninstall on the PC of step 4 | program, service and start-up entry gone, data kept | |

Work through the sections in order; tick each box or note what happened. Use the latest Release build
(`dotnet build SpaceDeck.slnx -c Release`) and the installed collector service (`scripts\Install-Collector.ps1`).
"Expected" is what should happen; anything else is a bug to report (a screenshot helps).

A tick counts for the version being tested only: clear them all when testing a new one. The ticks of October 2026
(0.1.0-dev: B, C and the backup in H) were cleared on 2026-12-23, since no repeat is recorded for 0.2.x or 0.3.0. **Sleep and wake
have not been tried with any of these versions**: the test PC doesn't sleep. That needs a PC that does.

Places are named as in the classic look. In the new look (0.3.0) Voltages and Fans & pump are tabs of Sensors,
Recordings a tab of History, Automation is Fan profiles → Automatic switching, and Diagnostics and About are in Settings
(Troubleshooting, About and updates). The settings for the sidebar, cooler screen and network dashboard are under
Screens; the display settings are Settings → Look.

## A. Automated tests
- [ ] `dotnet test SpaceDeck.slnx -c Release`: all pass, in all three test projects (Core, Collector, App). Run it on
      Windows: the app's tests and the pipe tests need it. GitHub's Build run does the same and keeps the results
      ("test-results"); it fails when far fewer tests run than `scripts/Invoke-Tests.ps1` expects.

## B. Fresh profile (first run)
1. Exit SpaceDeck. Rename `%AppData%\SpaceDeck` to `SpaceDeck.bak`.
2. Start SpaceDeck.
- [ ] Opens on Diagnostics (since 0.3.0 in the new look: Settings → Troubleshooting) with the welcome box; checks are green/notes except things genuinely missing.
- [ ] "Looks good" → a default dashboard built from your hardware; default alert rules on the Alerts page.
3. Exit, delete the new `%AppData%\SpaceDeck`, rename `SpaceDeck.bak` back. Start again: everything as before.

## C. Collector robustness (app keeps running throughout)
- [ ] Restart the service (elevated: `Restart-Service SpaceDeckCollector`): banner "Connecting…", then live again within ~5 s; history charts continue.
- [ ] Stop the service: banner "collector service is stopped" with **Start service**; clicking it (UAC) brings data back.
- [ ] Sleep the PC for a few minutes and wake it: values resume, no error dialogs, no stuck "Connecting…". Not tried since October (0.1.0-dev).
- [ ] Reboot: service starts by itself; app (if "start with Windows" is on) starts in the tray and is live.
- [ ] GPU reader ([GPU-READER.md](GPU-READER.md)): Task Manager → Details shows `SpaceDeck.GpuHost.exe` (SYSTEM) beside the
      collector; GPU tiles live with the same sensors as before. End `SpaceDeck.GpuHost.exe` (elevated Task Manager): the
      collector keeps running, GPU tiles go blank, the log says "GPU reader crashed (exit code …), restarting in 1 s.",
      and they come back within a few seconds. End it 5 times within 10 minutes: an error line says it isn't started
      again, Diagnostics shows "Sensor source: gpu" (new look: "Graphics card") with the reason; restarting the service brings the GPU back.
- [ ] `"GpuReader": "InCollector"` and `"Off"` in `collector.json` (then restart the service): no `SpaceDeck.GpuHost.exe`;
      GPU sensors read by the collector, or none.
- [ ] Settings → Troubleshooting → **Graphics cards** off: `SpaceDeck.GpuHost.exe` ends, GPU tiles go blank, the checklist names it under
      "Switched off"; on again: both come back. **Memory temperatures** off and on: only the modules' temperatures go blank and come back.
      Both survive a restart of the service.

## D. Every page, every skin
For each of the 16 skins (Settings → Display), in the new look and in classic, visit every page once. Skins: Monochrome, Monochrome dark, Fluent (light and dark),
Dark HUD, Nord, Dracula, Gruvbox, Cyberpunk, Synthwave, Red Team, OLED black, Paper, High contrast, Amber CRT, Frosted glass.
- [ ] Dashboard (view + edit mode: add, move, resize, delete a tile; undo by deleting the test tile, or with Ctrl+Z)
- [ ] All sensors (search, rename a sensor, hide/unhide, scale)
- [ ] Voltages, Fans & pump, History (1 h / 24 h / 7 d ranges, CSV export), Recordings, Alerts, Automation, Settings, Diagnostics, About
- [ ] No text cut off or unreadable (contrast) in any skin; accent colour change applies.
- [ ] Each skin also on the sidebar and a dashboard window (section tiles, fan bars, P/E-core gap).
- [ ] High contrast: bigger text still fits the section tiles and sidebar; nothing overlaps.
- [ ] Frosted glass: sidebar and dashboard windows show the wallpaper blurred through them; main window stays solid;
      switching to another skin makes them solid again with no restart; sidebar/dashboard opacity setting still works.

## E. Display and windows
- [ ] UI size 80 % / 125 % / 150 %: main window, dialogs, dashboard windows and sidebar all scale; nothing clipped.
- [ ] Dashboard window on the second monitor; exit and restart → reopens in the same place.
- [ ] Monitors with different Windows scaling (e.g. 100 % and 150 %): dashboard window and sidebar sharp and correctly sized on both; drag a dashboard window across.
- [ ] Sidebar: left/right, both monitors, reserve on/off, fullscreen game hides it, exiting gives the space back.
- [ ] Click-through overlay + Ctrl+Shift+Alt+C; tray toggle.
- [ ] Content size / fit to height: build a sidebar with every CPU core, GPU, RAM and fans so it runs past the screen bottom. With Size → Fit to height (default) everything fits after a moment, slightly smaller, still full width with values right-aligned at the edge; no scrollbar. Hide/show rows (right-click a row), edit sections, change skin, UI size (Settings → Display), monitor, taskbar position/size and Reserve screen space → it re-fits each time and never flickers back and forth. Add so many rows that 70 % isn't enough → stays at 70 %, scrolls, and shows “Doesn't fit — hide some rows”. Size → Smaller/Larger/100 % turns fit off and steps 5 % (70–150 %); Settings → Sidebar → Size shows the same choice; restart → remembered. Dashboard window: Size menu works the same, off (100 %) by default, remembered per dashboard. Main window and LAN web dashboard unaffected.

## F. Alerts, automation, notifications
- [ ] Temporarily set a low limit (e.g. CPU warning 30 °C): notification + sound; alerts.log entry; clears when raised back.
- [ ] Quiet hours suppress it; ntfy (if used) reaches the phone.
- [ ] An automation rule switches the FanControl profile and switches back after its condition ends.

## G. Network dashboard
- [ ] Phone/Steam Deck pairs with the PIN, shows dashboards live; profile switch works when allowed.
- [ ] Turning the feature off stops the page within a few seconds.
- [ ] Sensor data for other programs: with both boxes off, `http://<ip>:8187/data.json` and `/metrics` answer 404.
      Turn on `/data.json`: without a token → 401 and the browser asks for a login; pair with the README's `Invoke-RestMethod` line, then
      `curl.exe -u x:<token> http://<ip>:8187/data.json` returns the tree (values like `45.0 °C`, `"SensorId":"/intelcpu/0/temperature/0"`);
      °F in Settings shows `°F`. Turn on `/metrics`: `curl.exe -H "Authorization: Bearer <token>" …/metrics` lists
      `spacedeck_sensor_value` lines (temperatures in °C even with °F on, loads as 0–1). "Allow these without pairing":
      both answer without a token; the dashboard's `/api/state` still answers 401.
- [ ] Data port 8085 → Apply: `http://<ip>:8085/data.json` works, `http://<ip>:8085/` is 404, the status names both
      ports. Home Assistant's Libre Hardware Monitor integration (host = PC's IP, port 8085, password = token) adds one
      device per component with values; Remove the paired device → it stops getting data.

## H. Replay, backup, updates (Phase 18)
- [ ] Record a 1-minute replay; open it; loops; separate window/profile; closing leaves no extra SpaceDeck.Collector process.
- [ ] `samples\amd-laptop-report.json` replay: AMD/NVIDIA/battery default dashboard, laptop alert limits.
- [ ] Save backup → change something → restore → restarts with the change undone; phone stays paired.
- [ ] `spacedeck-cli diff` on two hardware reports.

## H2. Cooler screen (Lian Li GA II LCD, FanControl with SpaceDeck's Lian Li plugin with screen support)
- [ ] `spacedeck-cli screen-test --hardware ?` lists `lianli:/LianLi/0  … 480 × 480`; `--hardware lianli:/LianLi/0`
      shows the colour bars and the time on the cooler, the frame number counting up; ~20 s after it ends the
      cooler's screen turns black. Diagnostics → "Cooler screen pipe" counts the frames and shows the frames a second.
- [ ] `screen-test --hardware lianli:/LianLi/0 --fps 30 --seconds 60`: the orange bar sweeps across the colour bars,
      the line printed each second shows the achieved fps and the collector's drops, and `plugin.log` gets one
      "screen frames in the last minute" line (sent, dropped, write ms, size). Fan and pump control stay on their
      curves throughout. At `--fps 24` and `--fps 30` the collector sends on 24 / 30 a second (not ~21) and drops
      next to nothing. `--quality 50` shows in the start line and makes smaller frames; `--fps 0`, `--fps 31`,
      `--quality 29` and `--quality 101` are refused.
- [ ] With the app's cooler screen on, `screen-test` warns once that another sender (SpaceDeck) holds the screen, and
      the cooler shows only the app's frames (no flicker between the two); Diagnostics shows "refused (another
      sender) · from SpaceDeck". With the app's screen off, the test takes the screen 3 s after the app's last frame.
- [ ] Settings → Cooler screen: the cooler is listed, Off. Turning it on makes the "Cooler screen" dashboard and the
      preview and the cooler show it within the interval; rotation, interval and quality apply to the next frame.
- [ ] Turning it off, closing SpaceDeck and stopping the collector service each turn the cooler's screen black
      (within ~25 s, the collector at once); fan and pump control in FanControl are unaffected throughout.
- [ ] Switch skins while it runs: the next frame uses the new skin. The main window stays responsive.

## H3. Cooler screen pictures, GIFs, videos, picture tiles, square editor
Rotation "Upside down" for the owner's cooler; every check also on "Upright" once. The status line under the screen
reads "On · N fps · X KB" while frames go out at a frame rate, else "On · … · X KB, sent hh:mm:ss".
- [ ] **Picture:** Show → "A picture", Choose… a JPEG photo taken on a phone (portrait): it shows upright on the cooler
      (EXIF orientation applied), Fill crops top and bottom, Fit shows it whole with bars in the chosen background
      colour (try White). The preview in Settings shows it upright. The status says a still picture is sent again every
      5 s; Diagnostics' frames-a-second stays near 0.2. Rename or delete the original file: nothing changes (SpaceDeck
      keeps its copy in `%AppData%\SpaceDeck\screens`).
- [ ] **Colour-bar edge line** (the one-pixel row of the neighbouring bar's colour seen with `screen-test`): show
      `samples/screen-test-colour-bars.png` as a Picture (Fill, Upright, so it matches the unrotated CLI frames). The
      app's JPEGs are WPF's (4:2:0, 16 × 16 blocks), the CLI's are 4:4:4 (8 × 8). If the line is gone here, the cooler's
      decoder mishandles 4:4:4 at the picture's first row; if it is there too, it is the cooler's display. Either way
      the CLI's encoder decodes cleanly elsewhere (row 0 equals row 5 in every bar).
- [ ] **GIF:** "An animated GIF or a video" → an optimized GIF (one from a site like Giphy, with small changing
      rectangles and transparency): no garbage, trails or flicker on the cooler, it loops, and runs at its own speed
      (a 10 fps GIF shows ~10 fps in the status line; one at 30+ fps shows the max frames a second). Max frames a
      second 5: visibly choppier; 24 and 30: smooth, Diagnostics shows next to no drops.
- [ ] **Video:** an MP4 (H.264, 1080p), a MOV from a phone, a WMV and an AVI: each plays smoothly at 24 fps, loops
      without a long pause, no sound. A file Windows can't play (e.g. a .mkv with a codec not installed) gives "Couldn't
      play …" in the status line and nothing on the cooler (its screen turns black after ~20 s). The main window
      stays responsive while a video plays (drag the window, switch pages); Task Manager: CPU use is moderate.
- [ ] **Slideshow:** a folder with a few pictures and a GIF, 5 seconds each: they follow in name order, the GIF
      plays during its turn, and it loops. A broken file in the folder shows "Skipped …" and the background colour for
      its turn.
- [ ] **Stopping:** with a video playing, untick "Use this screen", close SpaceDeck, and stop the collector service, one
      at a time: the frames stop at once (Diagnostics' count stops rising) and the cooler's screen turns black
      after ~20 s (at once for the collector). `screen-test` while a video plays is refused (another sender), as with a dashboard.
- [ ] **Picture tile:** Add tile → "Picture or GIF" → Choose… a GIF: it animates on the dashboard; Fit inside / 40 %
      opacity apply; it animates on the cooler too when that dashboard is shown there (status at ~the max fps).
- [ ] **Background:** dashboard … menu → "Background picture or GIF…": it fills the page behind all tiles; "Fit the
      background inside" and "Dim the background" apply; on a cooler screen layout it fills the whole cooler screen,
      edges included. "Remove the background" brings the skin back.
- [ ] **Square editor:** Settings → Cooler screen → "Edit layout": the dashboard page opens in edit mode with an
      orange frame of the screen's shape (6 × 11 cells), the caption under it, and beside it the live preview of what the
      cooler shows, upright, updating as tiles move. Tiles inside the frame can't be dragged past its right edge; one
      dragged below it disappears from the cooler. The dashboard … menu's "Square layout for a cooler screen" marks any
      dashboard so it is edited this way (new look: the check box "Square layout" in "Edit layout").
- [ ] **Default layout:** Settings → Cooler screen → "Reset to default layout…" on the existing "Cooler screen"
      dashboard: after the confirmation, CPU temperature large across the top, GPU and coolant side by side (new look: coolant first), pump across
      the bottom, filling the screen, readable at arm's length. Another dashboard, a skin, the background and the name
      stay as they were. A cooler turned on for the first time on a fresh profile gets this layout.

## H4. New in 0.2.1
- [ ] **Stability page:** shows how long the PC has gone without a hardware error, the WHEA log and the crash reports, or
      "None in the logbook." / "No unexpected shutdowns in the last 30 days." After a real crash or a forced power-off (don't
      cause one just for this) the next start adds a report with the readings from the minutes before.
- [ ] **Notice bar:** stop the collector, make an alert fire, and pause automation, one at a time: the bar names each on
      every page and goes away again. The Alerts entry in the menu counts the active alerts.
- [ ] **Section bars:** edit a sidebar section and tick Bar and Number for a load, a temperature, a fan, power and memory
      used. Every bar style draws correctly; the numbers line up in one column; 0 % is empty and 100 % is full. A stopped
      fan lights no segment, a slow one at least one. Fan numbers show as RPM and as percent.
- [ ] **Near maximum:** set to the whole bar: load the CPU; the bar turns amber from 80 % and red from 90 %, and goes back.
      Set to the top end: only the part past those points is coloured. Off: no colour. Number colour: each choice applies.
- [ ] **Learned maximums:** right-click the section → Reset learned maximums… (asks first): bars without a FanControl calibration
      learn again and settle after a level is held for about 5 s (a voltage at once: its bar ends at its highest reading). Restart SpaceDeck: the maximums are kept.
      A Vcore bar runs from its lowest to its highest: one step when idle, full under load; its tooltip names both.
- [ ] **Window position:** the main window opens where it was, also maximized; after unplugging that monitor it opens on one
      that is there.

## H5. New in 0.2.2
Do the collector and cooler checks while the PC is idle, with FanControl running. First check in FanControl that the
Lian Li controls are switched on and have their curves, and that the pump and the fans turn (installing the plugin can
switch the controls off): then FanControl keeps them going whatever SpaceDeck does. Never unplug a pump to test an alert.
- [ ] **Stopped readings:** with the sidebar, a dashboard window, the cooler screen and the phone page showing, stop the
      collector (elevated: `Stop-Service SpaceDeckCollector`). Within about 5 s (longer at a slow poll interval) no place
      still shows an old number as if it were live: readings show "-", and the tray text, `/data.json` and `/metrics` give
      no old numbers either. The Voltages summary doesn't call rails without a reading good. Start the service: all come back
      without restarting the app.
- [ ] **One device stops:** end `SpaceDeck.GpuHost.exe` a few times (see C): only the GPU's readings go "-", the rest stay live.
- [ ] **Monitoring stopped:** leave the collector stopped for a few minutes: SpaceDeck says so once (and on the phone, when phone
      alerts are on), not again and again. Closing SpaceDeck or updating it causes no such alert.
- [ ] **Pump alert from a cold start:** use a fan header with nothing on it, or a small case fan that may stand still for a
      minute, never the pump. Let SpaceDeck see the fan turn, give it a "critical at or below 200 RPM" limit, shut the PC
      down, unplug that fan and start again: the alert comes within about a minute of sign-in. Headers that never had a fan
      raise none. Plug the fan back in with the PC off.
- [ ] **Normal start:** three cold starts with everything connected: no fan, pump or "monitoring stopped" alert.
- [ ] **Phone alerts:** with Windows notifications off and phone alerts on, a fired alert still reaches the phone. Enter a
      wrong ntfy server or disconnect the network and fire one: SpaceDeck shows that sending failed. Put it right: the next
      one arrives and the failure goes away.
- [ ] **Critical alerts again:** set the repeat on the Alerts page to 1 minute and give a temperature a critical limit it
      is past: after the first notification it repeats after about 1, then 4, then 16 minutes (with the standard 15: 15
      minutes, 1 hour, then every 4 hours). It stops when the reading is back to normal, and starts over the next time.
      Quiet hours are respected; an alert they held back is told once afterwards. A critical voltage notifies once.
- [ ] **Silence until it clears:** press it for a critical alert on the Alerts page: no more notifications, while the
      badge and the notice bar still show it. Let it clear and fire again: it notifies as usual. The row looks right at
      the smallest window width, with a long sensor name.
- [ ] **Sleep and wake:** sleep the PC for 10 minutes with the sidebar and the cooler screen on, and wake it. Readings are
      "-" until fresh ones arrive, no alert fires because of the sleep, the cooler screen comes back within about a minute,
      and History shows a gap. Repeat with hibernate, and once with a recording running.
- [ ] **Settings file recovery:** exit SpaceDeck and copy `%AppData%\SpaceDeck` somewhere safe first. Then, one at a time,
      with SpaceDeck closed: empty `settings.json`, cut it in half, and do the same with `sensors.json` and one file in
      `dashboards`. Each time SpaceDeck starts, says what happened, uses the last good copy when there is one, and leaves
      the damaged file beside it. Open `settings.json` in a program that locks it and start SpaceDeck: after the lock is gone
      and SpaceDeck is restarted, every setting is still there. Put your copy back at the end.
- [ ] **Backup and restore:** save a backup and open the .zip: no paired devices, PIN, ntfy topic or token in `settings.json`.
      Rename a sensor and delete a dashboard, then restore it: both are as they were, the pictures too, and the phone is
      still paired.
- [ ] **History peaks:** make a short peak (a 20-second CPU load), then look at 24 hours and 7 days: the peak is visible at
      its real height in both.
- [ ] **History gaps:** after the PC was off or asleep, the line breaks there in the 1-hour, 24-hour and 7-day views. A
      normal running hour has no breaks, also at a 5 s poll interval.
- [ ] **Cooler not answering** (only when it happens by itself; don't provoke it): the notice bar says since when the cooler
      hasn't answered, its readings show "-" and not the last number, and the fans and the pump keep their speed. When it
      answers again the notice goes away. A normal wake from sleep doesn't show it.
- [ ] **Cooler label sizes:** the built-in cooler layout and one of your own: labels and units are readable from your chair,
      nothing is cut off or overlaps, with a long sensor name, "100 %" and a 4-digit RPM, in the light and the dark look.
- [ ] **Updating from 0.2.1:** install the 0.2.2 MSI over it: dashboards, limits, sensor names and history are kept and the
      collector runs. Also run the new app for a minute with the 0.2.1 collector, and the other way round.
- [ ] **Installer:** on Windows 10 older than version 2004 (a virtual machine is fine) the MSI stops with a clear message; on
      a supported Windows it installs, upgrades and uninstalls as before.

## H6. New in 0.3.0
Safest first: 1 and 2 don't touch the installed SpaceDeck. From 3 on, first exit SpaceDeck and copy
`%AppData%\SpaceDeck` somewhere safe: a build from source uses the same settings as the installed app. The cooler
restart (8) comes last, and only with the owner at the PC.

### The new parts in under an hour
For one person at the PC, in this order; stop at the first surprise. First: exit SpaceDeck, copy `%AppData%\SpaceDeck`,
build, and install the new service (`scripts\Install-Collector.ps1`, elevated). New look unless it says otherwise. The
longer sections below are for what this list only touches.
- [ ] **Service (5 min):** the script ends with the service "Running". The app says it is connected within half a minute.
      After about 10 minutes the collector's log may say "Hour history: added … sensors missing …", once per day it
      repaired. History → 24 hours still shows the time before the update.
- [ ] **Nothing changed by itself (5 min):** with the look you had, dashboards, sidebar and cooler screen are as before.
      Then the new look, and back once.
- [ ] **History (10 min):** 1 hour, 24 hours, 7 days, 30 days, 1 year: each loads within a few seconds, with clock times
      or dates below, gaps where the PC was off, and no gap or jump about 7 days ago. The first weeks of the year may be
      empty: hours are kept since 0.2.3. Drag across a chart to zoom, "Zoom out" and Esc leave the zoom. "Last night" and "Pick a
      time…" (also a wrong time: refused in words). A mark of an alert or a crash: its tooltip says what it was, a click
      goes there. Move over one chart: the readout is at the same time in all. Six sensors, a calculated one among them.
      "Export…" for a year: the "Row" column says "1 h average" for the oldest rows.
- [ ] **New dashboard (10 min):** the dialog fits the screen at your scaling; the name follows the choice until you type
      one. "Empty" is chosen at first and opens for editing. Make a "Wide small screen" and a "Square cooler screen". No
      box is empty, no text is cut off, what this PC lacks is named in the dialog. Your other dashboards are untouched.
      Undo takes a new one back.
- [ ] **A dashboard from a test build (2 min):** one made as "Headroom" or "Quiet Ruler" opens with all its tiles, in the
      look of the rest of SpaceDeck.
- [ ] **Choose rows… (5 min):** on the CPU group and on a sidebar section: move a row up (also with the keyboard: the
      focus stays on the row), rename, hide, pick three big numbers, switch a peak on. The tile follows at once. Cancel
      puts it back; Done is one step for Undo. Restart SpaceDeck: it is as you left it.
- [ ] **Load (5 min):** only while coolant, pump and fans show readings; the stop rule at the top of this page applies. A
      stress test for a minute: bars change color after 10 seconds (slate on Monochrome dashboards, blue in the sidebar) and nothing moves. A core past
      its limit has a symbol. "Closest to limit" and "Warnings" (Add tile…) agree with the status line.
- [ ] **Stopped (3 min):** stop the service: dashes everywhere, graphs turn faint and a chart says a clock time instead of
      "now", the phone's curves turn faint too. Start it: all come back.
- [ ] **Small screens (5 min):** the square one on the cooler, readable from your chair. If there is a 1920 × 480 or
      480 × 1920 monitor: "Open in own window" fills it. Without one, the layout sits in the middle of the window.
- [ ] **Backup (3 min):** save one. Then change two things you can see: rename a dashboard and switch °C to °F. Restore the
      backup: SpaceDeck restarts, both changes are gone, the new dashboards with their rows are there, and the phone is
      still paired. In the zip, `settings.json` has no ntfy topic or token.
- [ ] **Sleep and wake (5 min), if this PC may sleep:** two minutes of sleep. No old number looks live after waking, no
      alert comes, windows are on their monitors, History has a gap.

### 1. Build and tests
- [ ] `dotnet build SpaceDeck.slnx -c Release`: no warnings or errors. `dotnet test SpaceDeck.slnx -c Release`: all
      pass. The App tests load the pages, tiles and tables in both looks and fail on binding errors; these tests
      run on Windows only.

### 2. Pictures of every page
Made-up readings, no window, nothing real touched (`tools\Make-Pictures.ps1`; its head says what it does and where the
files are).
- [ ] `powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Make-Pictures.ps1`, then the same with `-Tag v0.2.3`:
      both end without "FAILED". `artifacts\pictures\<version>\report.txt`: no binding errors, missing resources or
      exceptions.
- [ ] `artifacts\pictures\<version>\classic\compare.txt`: besides clocks, only what the list in 3 explains differs from
      0.2.3.
- [ ] New look, by eye: no text cut off or overlapping, also with long names; menu with icons only below 1080 pixels;
      High contrast and Amber CRT; warnings in the light skins readable.

### 3. Classic beside 0.2.3
- [ ] **Classic is as before:** start 0.3.0 over the 0.2.3 settings. It opens in the look you had, on the last page:
      dashboards, sidebar, edit mode (no undo buttons), dashboard menu, cooler screen and phone page look the same, at
      960 pixels and wide. Stop the collector for a moment: "No data since…", as before; the cooler screen turns
      black at once (the service itself stopped; when only the readings stop, it goes on with dashes). Only these differ, all on purpose:
      1. Look list: every skin twice, "…, classic" under "As before 0.3"; Monochrome is "Monochrome light, classic".
      2. Dashboard menu: "Restore my old layout…" when there is a copy.
      3. Ctrl+Z and Ctrl+Y work while editing (nothing shows it).
      4. A tile or section whose graphics card or processor is gone says "Not found" with "Choose another…", also on the
         phone page, instead of showing another card's numbers.
      5. Memory sticks have limits by default (the stick's own, else 55/85 °C): colored numbers, rows on the Alerts
         page, and alerts if notifications are on.
      6. Windows and the sidebar return to their monitor, also after a wake.
      7. Cooler screen: no repair buttons in the picture.
      8. A section bar without a reading is empty at once.
      9. Editor and builder name a missing card ("RTX 3060 Ti (not found right now)") instead of "Saved hardware".
      10. "Monitoring stopped" and reminders give the date when it wasn't today.
      11. Sidebar builder: "Fan numbers as" starts with the first section's choice, also without a GPU or motherboard
          section.
      12. The cooler restart isn't there while the cooler answers. When it has stopped, the notice bar has "Fix…", which opens
          Settings at the panel in the Cooler screen section; Tab reaches its button.
      13. Settings: the color swatches beside the accents follow a change of the skin at once.
      14. Tile editor: two more kinds, "Closest to limit" and "Warnings".
      15. Limits by default: coolant 45/50 °C, Ryzen by model, hard disks 55/60 °C. The first close asks once about the
          tray. A contrast theme in Windows (a dark one) brings the High contrast look.
      16. Coolant only from a sensor named for it; "load per core" is the core's busiest thread.
      17. Replacing a missing sensor: the best matches are only the same kind of reading on the same kind of hardware.
      18. "Reset peaks" on a dashboard also covers its sections and core maps.
- [ ] **A card that works is found:** after the first start no tile of the graphics card or processor in the PC says
      "Not found".

### 4. The new look
- [ ] **Switching:** Settings → Display → Look → "Monochrome dark", with each page open once, and back to "…, classic":
      the page stays the same, at once and without a restart; classic Voltages isn't sorted by a heading clicked in the
      new look. Restart: look and page are kept.
- [ ] **Window:** 1320, 1080, 960 and 768 pixels wide at 100, 125 and 150 %: icons only below 1080, header buttons wrap
      below the tabs, nothing cut off; the page doesn't jump when the status line needs two lines.
- [ ] **Keyboard:** Tab and arrows reach menu, tabs, tables, switches and buttons, with a visible frame. Icons have a
      tooltip.
- [ ] **Main dashboard** at UI size 80, 100, 125 and 150 %: rulers and marks are sharp; small tiles (pump, hot spot)
      fit; Voltages and Fans have no scrollbar. The same in a window of its own.
- [ ] **Sidebar** at 100, 125 and 150 % and fitted to the height: rows readable (never below 12 pixels), steps even,
      values in one column, "All within limits" and the clock at the top; a section two columns wide.
- [ ] **Sensors:** headings sort; search; the buttons and the three dots in a row; double-click renames and a right
      click opens the menu; scrolling is smooth with all sensors shown. "Limit…": Enter or leaving the box saves, a
      wrong number is refused in words.
- [ ] **Headings of the tables:** All sensors says "Sensor / Type" over the first column, and a click on either word sorts
      by it. Voltages and Fans & pump say only "Sensor".
- [ ] **History:** "Earlier" and "Later" go to the time before and after; "Zoom out" stands apart from them, and is gray
      while nothing is zoomed. "Warns at…" and "Critical from…" stand in a margin at the right of the charts, at their
      line and never on a curve. All charts have the same margin, so the times line up; in a narrow window the words are
      shorter and the tooltip has them in full.
- [ ] **Buttons in Edit layout:** go from Main to the "Cooler screen" dashboard: every button stays in its place, with the
      size ("480 × 480") as a small note beside "Square layout". A tab that can't move further has its "Move tab left" or
      "Move tab right" gray. In a narrow window the rows wrap and nothing is cut off.
- [ ] **Edit layout:** choose a tile in the first row and at the right edge: its buttons can be reached. Arrows, Shift
      and arrows, Enter, Delete. Undo names the step, also a long one, without moving anything. "Discard changes". After
      Done: "Layout saved." with Undo.
- [ ] **Move groups:** off, no tile moves in a wide window. On, whole groups fill the free side, headings with them;
      back when it gets narrow.
- [ ] **Tile editor, sidebar builder, rename window:** in both looks; thresholds, bar and number choices are kept.
- [ ] **Settings:** search "phone", "tray" and "restart"; each result opens its place. With the service stopped, its
      rows are grey and say why. The list of looks has its headings.
- [ ] **Screens:** the sidebar's switches work; the cooler preview is right; Phone shows PIN and address; Other monitors
      lists the windows with their monitor, and "Open" and "Bring to front" work.
- [ ] **Choosing a cooler display** (Screens → Cooler screen): the page opens at the group of the display in use and shows
      one group at a time, without a scroll bar of its own. Looking at another group changes nothing on the cooler; a click
      on a display shows at once there and in the preview beside the list. The preview stays in view.
- [ ] **Cooler preview:** before anything was sent since the start it says "No picture sent yet". When the readings stop, or
      the screen is turned off, it shows the last picture sent, dimmed, with "Last sent" and the time.
- [ ] **Color ring:** the coolant's bar ends at 60 °C ("/ 60 °C", with °F "/ 140 °F") and its red part goes to the end;
      the graphics card's still ends at 100. With a critical limit of 65 °C it ends at 70. Put the limit back.
- [ ] **Cooler screen:** normal, hot and a stopped pump tile readable from your chair. Stop the collector: one picture
      with dashes and "No readings since…", then a black screen after about 20 s (at once, without that picture, when the service itself stops); start it: the dashboard is
      back.
- [ ] **Phone page:** status sentence at the top; numbers white; bars with the limit mark, slate at full load in Monochrome (else blue),
      triangle and octagon; the P-core and E-core temperatures warn like the CPU package. Close SpaceDeck: within 10 s
      "No readings since… SpaceDeck can’t be reached." and dashes.

### 5. Warnings and missing readings
- [ ] **Full load:** load CPU and GPU: after 10 s at 90 % or more the bars turn slate (Monochrome dashboards) or blue (sidebar) and stay so until 10 s below
      85 %. In the sidebar the steps close to one solid bar. No alert, and the status line stays calm. Clocks stay
      plain.
- [ ] **Sidebar status line:** off at first: nothing above the first section. Screens, Sidebar turns it on and off at once.
- [ ] **Past a limit:** set a low limit for the CPU package: bar, triangle or octagon, status line, sidebar header,
      Alerts badge and "Active now" agree within 3 seconds, and the bar goes visibly past its mark. A hot core or RAM
      past 80 % is counted too, but sends no notification. Many hot cores are one row, "Stands for all cores."
- [ ] **Short spikes:** under a changing load (a game), marks that come and go within a second or two don't change the
      status line's color and leave no "It keeps coming back" rows; it then says "… sensors reading." without "none past
      a limit".
- [ ] **Full drive or memory:** with one past 80 %, a recording, a pause of the fan switching and lost coolant still have
      the line ("… Also 1 alert."); header, badge and "Active now" count it, without "Since".
- [ ] **Two problems at once:** "Show all" opens Alerts with every one of them in "Active now", each with its button.
- [ ] **Show graph** (six sensors charted): on an alert, "Show graph" shows its sensor in the sixth one's place. Leave
      History and come back, then restart: your six are there.
- [ ] **Readings stopped:** stop the service: the status line says since when, "Start service" brings them back; the
      sidebar shows dashes.
- [ ] **After a start or wake:** half a minute of "Waiting for…" at most, no warning.
- [ ] **Sleeping drive:** let a hard disk go to sleep, or unplug a USB drive with sensors. The status line says so with
      a ring, not with a triangle; the sidebar's header too.
- [ ] **Not found:** import a dashboard from another PC: the status line names what isn't found, "Show dashboard" opens
      it. "Choose card…", "for all" and "Replace sensor…" each say in the undo button what they did, and undo takes them
      back.
- [ ] **Missing graphics card** (new look, a dashboard with tiles of a card this PC doesn't have): the status line has a
      warning sign and says "Graphics card not found:", its name and how many tiles have no readings. The tiles that show
      only this card say "Not found" in gray, without a button; "Edit layout" can still change a single sensor. "Choose
      card…" is only there when the PC has another card. "Remove its tiles…" asks first; Cancel changes nothing, and Undo
      brings the tiles back.
- [ ] **New graphics card:** after a swap to another maker's card, replace one missing sensor (in "Edit layout", or "Choose
      card…" in the status line for all tiles). A list of everything else that used the old card opens once. "Replace all" changes tiles on every dashboard,
      the sidebar, alert limits, switching rules, calculated sensors and History; one undo brings back the tiles.
- [ ] **New card of the same maker:** set alert limits and a switching rule on the old card's hot spot, then swap. If the new
      card numbers its sensors differently, a warning says so in both looks and from the tray. "Check…" lists what moves;
      "Replace all" puts limits and rules back on the hot spot, "Keep as it is" ends the warning. A limit changed since the
      swap stays where it is. If the new card has no hot spot, the warning stays after "Replace all" until the limit and the
      rule are changed, removed or kept.

### 6. Monitors and windows (both looks)
- [ ] **Back on their monitor:** put a dashboard window and the sidebar on the second monitor. (1) Switch that monitor
      off and on, (2) unplug it and plug it in again, (3) sleep and wake, (4) sign out and in: each time the window can
      be seen meanwhile, and both return to the second monitor at the same size. Repeat full screen (F11). Move the
      window by hand while the monitor is off: it stays where you put it. Drag it back, unplug, exit SpaceDeck, start it
      (the window opens on the main monitor), plug in: it returns.
- [ ] **Mixed scaling:** with 100 % and 150 % monitors, exit and start five times with the window on each: its size
      stays the same. Change the scaling while the window is open: it keeps its place, and text and window grow
      together.
- [ ] **Windows 11's own restore** ("Remember window locations based on monitor connection") on and off: no window jumps
      back and forth.

### 7. Layout copy and restore
- [ ] After the first start `%AppData%\SpaceDeck\layout copy before <version>` (one for each 0.x: `0.3.0`, …) has your dashboards and a `settings.json`
      without paired devices, PIN, ntfy topic and token. A second start doesn't change it.
- [ ] **Restore my old layout…**, in both looks: the question names the version (the newest copy's) and the folder for today's copy, and promises Undo only
      in the new look. Afterwards dashboards and sidebar are as before the update, and
      `%AppData%\SpaceDeck\before-restore\<time>` has today's, also without those three. With one dashboard file locked
      by another program: a message, and nothing changes.
- [ ] **Back to 0.2.3:** start 0.2.3 with settings 0.3.0 has used: classic look, dashboards, window places and sidebar
      are right; then 0.3.0 again. A section "Cooling" or "Voltages" is missing in 0.2.3 and back in 0.3.0. An alert 0.2.3
      logged is in 0.3.0's History. 0.2.3 refuses a backup made by 0.3.0 ("made by a newer SpaceDeck").
- [ ] **New limits, said once:** the first start over 0.2.3 settings names the new limits of this PC (new look: status line;
      classic: notice bar). "Show limits" opens the Alerts page and ends it. It doesn't come back at the next start, and
      never comes on a new installation. Started with Windows into the tray: it is there when the window is first opened.
- [ ] **Start with Windows:** on; uninstall, install the same MSI again, start SpaceDeck: it is on again. Turned off in
      Settings before the uninstall, it stays off.
- [ ] **Old and new together:** the 0.3.0 app with the 0.2.3 service, and the other way round: everything but the cooler
      restart works.

### 8. Restart cooler USB
Needs the 0.3.0 service. With the owner at the PC, idle, FanControl running, the pump audible or the side panel off. In
this order; stop at the first surprise. If the pump stops at any step, shut the PC down.
- [ ] **Look only:** with the new collector and a cooler that answers, no button and no message appear. The collector's
      log says once "Cooler USB devices Windows lists: 1 (USB\VID_0416&PID_7395)." Any other number or product: stop,
      the button would restart nothing or can't tell.
- [ ] **Pump and CPU readings:** All sensors shows the motherboard's "Pump Fan" with a steady speed of 1,500 RPM or
      more, close to what FanControl shows for that header. "Restart sensors" and a minute of waiting: it comes back.
- [ ] **Windows' part alone, on a healthy cooler:** in an elevated PowerShell, `pnputil /enum-devices /connected |
      Select-String 'USB\\VID_0416&PID_7395'` gives the cooler's id (the one without `&MI_`). Then, watching the pump
      header's graph: `pnputil /restart-device "<that id>"`, then `echo $LASTEXITCODE` (0 expected). Note the lowest
      pump speed, how long coolant and screen were gone, and whether it was refused because FanControl was running.
- [ ] **Unplugged cooler:** only with the PC shut down first: start once with the cooler's USB cable unplugged. The
      button is unavailable or absent. Shut down, plug it back in.
- [ ] **The button** can only be tried when the cooler hangs by itself; don't provoke it and don't loosen the checks.
      Check the text, the header's name and its speed, press, read the question, press Cancel; nothing happens. Then press and confirm.
      Expected: "Restarting…", then "The cooler is answering again." within about a minute, and the pump's lowest speed
      in the log. A second press within 10 minutes isn't possible, also after `Restart-Service SpaceDeckCollector`.
      (Restarting the service within 2 minutes of the press shows "Restarting…" again while it watches the pump; the log
      has no second request, and no pump alarm while the pump runs.) After that restart, and with the cooler still silent
      or hanging again: put the clock a day forward and back without pressing; "Available again" never
      comes earlier than 10 minutes after the press. After a
      PC restart the button waits until the PC has been on for 10 minutes.
- [ ] **The limits' file:** with a cooler that answers, stop the service, put the word `x` into
      `%ProgramData%\SpaceDeck\cooler-usb-restarts.txt` and start it: the log says that the file can't be read. Delete
      the file and restart the service.
- [ ] **"Restart sensors" and sleep within the watched minute:** only when the button was pressed anyway. Use "Restart
      sensors", or put the PC to sleep and wake it, within a minute of the press: no pump alarm while the pump runs, and the
      log's line "Pump during the cooler USB restart and the minute after" comes a minute after the readings are back.

### 9. Install-Collector.ps1 (for developers)
On a test PC or a virtual machine, not on the owner's PC. Elevated PowerShell.
- [ ] **Normal use:** run it twice without parameters over an installed SpaceDeck: no warning, the service runs, settings
      and history are kept.
- [ ] **A folder of your own:** `mkdir C:\SdTest`, `icacls C:\SdTest /grant "<a normal user>:(OI)(CI)F"`, then run it with
      `-InstallDir C:\SdTest\Collector2` and once with `-InstallDir C:\SdTest`. "Restricting write access" comes before
      "Publishing". `icacls` on both lists only SYSTEM, Administrators and Users (RX); the service runs.
- [ ] **A planted link:** without `%ProgramData%\SpaceDeck` and `%ProgramData%\SensorDeck`: put a file in `C:\Secret`,
      `mklink /J %ProgramData%\SensorDeck C:\Secret` (in cmd), run it: a warning, and the file isn't in
      `%ProgramData%\SpaceDeck`. With a real SensorDeck folder instead, its files are copied.

## H7. New since 0.3.0
**Done for 0.3.1** (b4844db, Windows 11, i9-14900K, Z790), of the 20 steps above:
- Step 1: GitHub's run 52138330076 of 2026-12-27 is green, both installer tests included. The same 5,433 tests passed on the PC.
- Step 3: that run's MSI installed at 11:49 over an earlier build of 0.3.1; the owner found everything working.
- Step 12: on the "All devices" dashboard, moving and resizing tiles and readings, with the build from source.
- Step 19, two hours instead of a day: no error, warning or dropout in the service's log, the app's memory flat.
- "Busy PC" below: 75 minutes with two games on 2026-12-26, with the earlier build f260f95. Eight stalled reads of 3 to 7 s, all
  within the 8 s that the last values are held. Judged by the log, not by watching the screen.

The other steps weren't repeated for this version, and no real AMD PC was available.

The look and the messages are in H6, 4 and 5; the switches for memory temperatures and graphics cards in C. Besides those:
- [ ] **Busy PC:** only while coolant, pump and fans show readings; the stop rule at the top of this page applies. An hour of a
      game: the numbers don't drop out for a few seconds. When the service's log has "Hardware read stuck for 2 s",
      "Hardware read returned after …" names programs, and History has at most a short gap there and no made-up value.
- [ ] **Calculated sensor:** make one (CPU + GPU power), wait some minutes, look at 1 hour and 24 hours: the time since then has
      real lows and peaks; the time before is there too, and the table says that it is worked out from averages. The same
      after a restart of the service. Delete it: its limits are gone from the Alerts page.
- [ ] **Width:** a dashboard in a narrow, a wide and a full-screen window: no empty strip at the right, no jumping while the size
      changes. A layout for a small screen and the cooler's picture keep their size.
- [ ] **Devices dashboard, made (5 min, new look):** + New dashboard → "All devices": the tab is called "Devices" and has one tile for
      each part of this PC, none twice and none missing (drives and network only when they are switched on). Every core of the
      processor is there (24 on a 14900K). Compare five readings with All sensors: the same number, lowest and peak. In the
      classic look the starter isn't offered.
- [ ] **Devices, every tile by itself (5 min):** Edit layout: a click frames one device only, and the picture is as high as before.
      Drag the memory to the top, make the graphics card wider, remove a drive, undo and redo each. While dragging nothing is
      written through the readings. Done, restart SpaceDeck: all as you left it, and the removed drive doesn't come back.
- [ ] **Devices, every reading by itself (10 min):** Edit layout, on the processor: drag Load in front of Temperature (a label follows the
      pointer, the place is marked, the rest closes up), then "Cores" above it. Drag the coolant onto the processor's tile, and a fan
      out onto the dashboard: it gets a tile of its own, named after the fan with its device beside it. Make Temperature the full
      width and large by its lower right corner; the text says the size meanwhile. Undo and redo each: one step per drop. Esc while
      dragging takes it back. Keyboard: arrows move the chosen reading, Shift and arrows resize it. A tile left empty goes. Done:
      a click opens the graph and nothing moves any more. Restart SpaceDeck: all as you left it.
- [ ] **Devices, readings back in order (2 min):** "Automatic size" on a reading and "Standard order" on its tile bring back the picture
      it started with. "Choose rows…" still lists every reading, also those that live on another tile.
- [ ] **Devices, Add tile (3 min):** Edit layout → "Add tile…" → "Device" starts with one that has no tile here. Add the processor to
      "Main" too: it lies free among the other tiles. "Change…" on it: another device keeps the place and the colors.
- [ ] **Devices, from the first test version (2 min):** a "Devices" dashboard made as one big tile becomes separate tiles by itself
      within a minute of the start: same order, rows, headings and colors, hidden devices stay away.
- [ ] **Devices, new hardware (3 min):** switch on Drives under Settings → Troubleshooting: each drive gets a tile at the end, nothing
      else moves. Remove one, switch the drives off and on again: it stays away. A part that is gone says "Not found" in its tile.
- [ ] **Devices, colors (3 min):** temperature, load, power, voltage, fan speed and clock each have one color on every card, and the
      line at the top right names those that are shown. Numbers and the line over each device stay in the text's color. "Colors…":
      "One color" (the names at the top go), "By kind of reading", then "Custom"; the cards follow while the window is open. Cancel takes
      it back, "Reset colors" brings SpaceDeck's own. A restart keeps what was applied. Look at it in a light skin and in High contrast too.
- [ ] **Devices, choosing (5 min):** "Choose rows…" on the graphics card: switch one reading off and another on; the number beside
      "hidden" fits. In the tile's "…" menu rename its heading, then choose the device's own name again. Restart SpaceDeck: all as you left it.
- [ ] **Devices, one reading (3 min):** click a reading: its large graph opens, for 5 minutes and 1 hour, with the limits. "Limits…" and
      "Open in History" lead to this sensor. The same with the keyboard only: Tab, Enter, Esc.
- [ ] **Devices, a limit (3 min):** set a warning limit just below a reading, then a critical one: triangle, then red octagon, with words
      ("Warns at", "Critical from"), a dashed line at the limit, and number and graph in the warning's color; the same on a core; the status line says the same. Nothing else on the page moves. Put the limit back.
- [ ] **Devices, no reading (2 min):** no load on the PC. Stop the service: no old number looks live, the graphs stop. Start it: they go on.
      With drives switched off (Settings → Troubleshooting) their tiles stay and say "Switched off", not "Not found".
- [ ] **Devices, width and load (5 min):** 960 pixels, full screen, 150 % and an own window: columns fit and end at about the same height, the
      cores stand four in a row, no name or number runs into the next one (arrows stand for "Low" and "Peak" where there is no room). Task Manager for two minutes, once on Main and once on Devices: write both down.
- [ ] **Devices and older versions:** 0.3.0 started with these settings shows the "Devices" tab empty, without an error; back in this
      version the cards are there with your choices. On the phone the tile says "Shown on the PC only."
- [ ] **App and service of different versions:** the new app with the service of 0.3.0: everything works, only the two new
      switches are missing and say why. The app of 0.3.0 with the new service: works as before.

## I. Without admin / without PawnIO (optional, informative)
- [ ] Run the collector from a normal (non-admin) terminal on another pipe:
      `src\SpaceDeck.Collector\bin\Release\net10.0-windows\SpaceDeck.Collector.exe --pipe SpaceDeck-test` and
      `spacedeck-cli connect --pipe SpaceDeck-test`: source status says "not elevated"; fewer sensors; nothing crashes.

## J. 24-hour soak
1. Normal use for a day with a dashboard window or sidebar open and the main window in the tray.
2. In PowerShell (elevated, to include the service):
   `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Soak-Monitor.ps1 -Hours 24`
- [ ] `Desktop\spacedeck-soak.csv`: memory and handles flat (no steady climb); collector CPU < 1 %, app < 2 % on average at a 1 s poll interval (column `cpu_percent`, share of the whole machine; `cpu_one_core_percent` is the same as a share of one core). GDI/USER objects of the app flat. The script warns when it isn't elevated or can't read the collector: no collector rows means the run doesn't count.
- [ ] Disk: `%ProgramData%\SpaceDeck\history` stays under its cap; logs under 100 MB.

## Not testable here (noted for the release notes)
- Other hardware (AMD CPUs/GPUs, ITE/Fintek boards, laptops): covered by replay of hardware reports; real-world reports welcome.
