# Changelog

What changed in each SpaceDeck release. The newest version is at the top. Each section is also the text of that
version's [GitHub release](https://github.com/SpaceisbigSoft/SpaceDeck/releases) and what the app shows under
Settings → About and updates (in the classic look About → Updates).

## [Unreleased]

## [0.3.2] - unreleased

SpaceDeck no longer freezes when the same dashboard is open twice, dashboards are easier to delete, and the installer no longer
asks for a restart that isn't needed.

Good to know before you update:
- **The FanControl plugin in this release is 2.0.242.** It is the one that came with 0.3.0 and 0.3.1: if you have it, there
  is nothing to install.
- Updating from 0.3.0 or older, the installer may still say that a restart is required. It isn't.

### Added
- **Rename, duplicate, export or delete a dashboard without editing it** (new look): the button with three dots beside "Edit
  layout", or a right-click on the dashboard's tab. "Undo" below the tiles brings a deleted one back.

### Changed
- While you edit a dashboard (new look), every button above the tiles has an outline, and "Delete dashboard…" is red.

### Fixed
- SpaceDeck could freeze when a dashboard with the tile "Closest to limit" or "Warnings" was open twice, on the Dashboard page
  and in a window of its own, and one of them had less room for the tile.
- The installer no longer says that a restart is required. Windows couldn't close SpaceDeck's graphics card reader by itself and
  asked for one. The installer now stops the reader, and closes SpaceDeck itself without asking.

## [0.3.1] - 2026-12-27

Steadier readings and a tidier new look. Numbers no longer drop out for a few seconds while the PC is busy, marks and colors
no longer flicker at a limit, and dashboards use the whole width of their window. PCs with AMD processors, Radeon cards and
AMD boards show the right readings under the right names. A new dashboard shows every device of the PC on one page. After a new
graphics card, SpaceDeck helps you put everything that used the old one in order. Your dashboards, limits and choice of look
stay.

Good to know before you update:
- **The FanControl plugin in this release is 2.0.242.** It is the one that came with 0.3.0: if you have it, there is
  nothing to install.
- **AMD PCs were checked with example PCs** made from the sensor library's own code and one tester's report, not with every
  processor, card and board. If something looks wrong on yours, please send a hardware report
  (Settings → Troubleshooting).
- The installer can say once or twice that a restart is required. In our test of 0.3.0 no restart was needed.
- Update the app and the background service together; the installer does both. With the service of 0.3.0 the new
  switches are missing, and calculated sensors aren't recorded.
- The known problem of 0.3.0 is still there: moving pictures can hang the cooler's USB connection (Lian Li GA II LCD).
- Going back to 0.3.0 keeps your dashboards, limits and history. Switch memory temperatures on again before you do: 0.3.0
  has no switch for them. Graphics cards that you switched off are read again there.
  A "Devices" dashboard looks empty in 0.3.0, but it isn't lost.
- Coming from 0.2.x? Read the notes of 0.3.0 too: it brought new limits and the new look.

### Added
- **All devices on one dashboard** (new look; New dashboard → Devices): a tile for every part of the PC with its
  readings, graphs, lows and peaks, and every processor core on its own. Move, resize and remove each like any other tile,
  or put one on another dashboard with "Add tile…". In "Edit layout" every single reading can be moved and resized too: on
  its tile, to another tile, or out onto the dashboard as a tile of its own. Each kind of reading has its own color, which
  you can change, or everything gets one color. Choose the rows of each tile, and click a reading for a larger graph. New
  hardware gets its tile by itself.
- **After a new graphics card**, replace one missing sensor or choose the new card for all tiles: SpaceDeck then lists
  everything else that used the old card and replaces it in one go, on every dashboard, in alert limits, switching rules,
  calculated sensors and History. Undo brings back the tiles only.
- **A warning when limits watch the wrong reading.** A new card of the same maker can number its sensors differently, so your
  alert limits and switching rules could end up on another reading. SpaceDeck now says so and offers to move them all
  together. The same goes for two different drives or graphics cards that change places. The warning stays until each limit
  and rule is moved, changed or kept.
- **Switches for memory temperatures and graphics cards** in Settings, to find out whether reading them causes stutter. The
  setup checklist now says which kinds of sensors are switched off; drives are at first.
- **Calculated sensors are recorded with the history**, so their older values, lows and peaks are real ones. History from
  before this version is still worked out from averages, and says so.
- In the new look, History also starts with the watts of processor and graphics card, unless you have chosen sensors
  yourself.
- In the new look, critical alerts on the Alerts page have "Show graph" too.

### Changed
In both looks:
- **Readings no longer disappear for a few seconds when another program keeps the processor busy.** The last values stay for
  up to 8 seconds (a graphics card's for 3). They can raise an alert, but never end one. History doesn't record them and shows a gap when it lasts longer
  than about 3 seconds. "No readings" appears after 8 seconds of silence instead of 5.
- Graphics cards, drives, network adapters and memory temperatures that you switched off are called "Switched off", on the
  phone page too, and no longer ask for a replacement.
- Times are shown in hours and minutes, such as a laptop battery's "1 h 54 min" left, instead of seconds.
- Voltage alerts end sooner once the voltage is clearly back.
- Deleting a calculated sensor also deletes its limits.
- The Stability page says what it counts, for example "74 hours (3 days) since the last hardware error", instead of "clean".
- "Restart cooler USB" checks everything once more right before the restart.
- On the cooler display "Color ring" the coolant's bar ends at 60 °C (higher if your limit is close to that or above), so its
  red part goes to the end.
- When reading the hardware gets stuck, the service's log names the three programs that used the processor most.

In the new look only:
- **Two limits, two marks.** A reading with a warning and a critical limit has a mark for each on its bar, and the same words
  before and after it gets hot: "warns at 85, critical from 95". The sensor table has them too.
- **Dashboards use the whole width of their window**, except layouts made for a small screen. The Cooling group grows until
  every fan fits. The default dashboard's first row is lower, so the times of the bottom chart fit; to get that on a dashboard
  you already have, use "Reset to default layout…".
- **History:** the limits' words stand beside the chart instead of on it, so they never hide the curve; point at them to see
  whose limit it is. "Previous", "Next" and "Back" are now "Earlier", "Later" and "Zoom out".
- **Sidebar:** the bars of all groups line up and are equally long, the warning sign no longer touches the name, and a longer
  number no longer pushes the others aside.
- **Tiles:** a graph shows its limit's number, graphs side by side start at the same height, a long name keeps its end,
  and a big number keeps its size when the reading gets a digit longer.
- **A graphics card that isn't found** is a warning in the status line, with "Choose card…" (if the PC has another one) and
  "Remove its tiles…" for all its tiles at once. The tiles themselves are quiet, and alerts still come first.
- **Cooler screen:** the page shows one group of ready-made displays at a time, with the preview in view beside or above
  them. The preview shows only pictures that were really sent, dimmed with the time once sending stops.
- **Names and units:** limits, lowest and highest readings and alert sentences have their unit. A pump is "Board pump" (the
  motherboard's header) or "Cooler pump" everywhere. Sensors that share a name say what they measure. In lists and
  History a graphics card's watts are "GPU power" (was "GPU Package") and its percentage is "GPU power load".
- Lower limits are labeled "Warns at or below" and "Critical at or below", which is how alerts have always counted them.
- Fan profiles say that switching by hand pauses automatic switching, and for how long.
- While you edit a dashboard, the buttons stand in three fixed rows, at the same place on every dashboard.
- Sensor tables: "Sensor / Type" is one heading, and only "Sensor" on "Fans and pump" and on "Voltages".

### Fixed for AMD PCs
**Processors**
- Without a working PawnIO driver the readings are blank instead of 0 °C and 0 W, and SpaceDeck says what is missing.
- An old temperature no longer passes as a new one while another program uses the same lock, and there is no invented 1.55 V.
- Cooler displays, crash reports, recordings and the cooler restart go by the real temperature and the cores' clock, not by the
  memory's clock or a reading that stands too high.
- Limits: Ryzen 9 9950X3D2, Ryzen 8000G and 8000F and Ryzen AI 400G warn at 94 °C, critical at 100 °C; before, they didn't
  warn in time. Ryzen 1600X, 1700X, 1800X and 2700X and the first Threadrippers no longer warn 10 to 27 °C too early.
  Their higher-standing "Core (Tctl)" is no longer colored as too hot either.
- Clearer names and hints: "CPU power" instead of "Package", and a core voltage on PCs whose board doesn't report one.
- With more than 64 threads, loads aren't listed twice and small charts no longer show another sensor's past.

**Radeon cards and graphics in the processor**
- With a card and graphics in the processor, the card is the main one everywhere: sidebar, tray, cooler screen and new
  dashboards too. Both keep their own names when the driver numbers them anew.
- Graphics in the processor no longer warn that their small share of memory is full, and warn at 100 °C instead of 80 °C.
- Radeon cards warn later, because their hottest points reach 90 to 102 °C in normal games: hot spot at 105 °C (critical 109),
  memory at 100 °C (critical 105); both warned at 95 °C before.
- "GPU memory activity" and "GPU core power" have names of their own. Replacing an NVIDIA card with a Radeon, or back, no
  longer mixes up how busy the memory is with how full it is.

**Motherboards**
- No false "CMOS battery" alert on Gigabyte X570 AORUS MASTER and ULTRA.
- No "Coolant: No reading" on ASUS boards without a coolant probe, and no "Pump 0 RPM" for an empty pump header in the tray
  and on new dashboards.
- A header that takes a fan or a pump ("System Fan #5 / Pump") counts as a fan, so a case fan that stops there raises no pump
  alert. **If your pump is on such a header, rename it to something with "pump"** to get its alert back.
- The board's temperature, pump duty, chipset and VRM readings are found on more boards, and boards with two sensor chips
  tell their fans apart.

### Fixed
- Clocks and other timed updates could stop while a tooltip was open.
- **Things that flickered or jumped:** marks and colors of a reading right at its limit; "Full load" beside the peak;
  the order in "Closest to limit"; cores' clocks and power in lists; the Warnings tile with a short and a long message;
  units of transfer rates; small trend lines at a one-second spike; fan bars at the edge of a step; History's scale when a
  peak wavers around its top; the limit boxes on the Alerts page while you type.
- The setup checklist no longer warns about FanControl's Lian Li plugin on PCs that never had such a cooler.
- An alert on a calculated sensor ends when a graphics card or drive it needs is switched off.
- Impossible temperatures and watts of processors and graphics cards are left out.
- A graphics card found before its driver was ready gets its full name once the driver has it.
- The Alerts pages say when a limit can't work because its sensor is missing, instead of "Nothing needs attention".
- An alert with an upper and a lower limit close together now ends once the reading is back between them.
- Changing one limit no longer rounds the sensor's other limits.
- Classic History shows calculated sensors in ranges over an hour.
- History: a gap says why it is empty wherever the words fit.
- Small trend lines: a sensor that stopped no longer keeps its bright dot.

## [0.3.0] - 2026-12-25

A new look, a much better History, and displays for the cooler screen. **Updating doesn't change your look or your dashboards.**
To get the new look, choose any entry without "classic" under Settings → Display → Look. A new installation starts
with it.

Good to know before you update:
- **Coolant now has limits from the start, in every look: warning at 45 °C, critical at 50 °C.** If your loop runs warmer, you
  will see a warning after the update, and your alert fan profile switches on, if you use one. Your own limits stay. Change
  them on the Alerts page.
- **The first time you close the window, SpaceDeck asks once** whether to keep running in the tray, for alerts, sidebar and phone, or
  to end. You can change that in Settings.
- **Memory sticks now have temperature limits too:** those the stick reports, else warning at 55 °C and critical at
  85 °C. You can turn them off for each stick on the Alerts page.
- **Hard disks warn earlier, and many AMD Ryzen processors too:** hard disks at 55 °C instead of 60, critical at 60 °C;
  Ryzen 3000, 5000 and X3D desktop processors near the temperature where they slow down (see "Changed"). After the update
  SpaceDeck says once which limits are new on your PC.
- **Updating closes SpaceDeck for everybody who is signed in to the PC.** The others start it again themselves.
- **If you go back to 0.2.3:** it can't restore backups made by 0.3.0, and "start with Windows" has to be turned on again.
- Update the app and the background service together; the installer does both. With an older service, History goes back
  only 7 days and the cooler's USB connection can't be restarted.
- **Known problem: moving pictures can hang the cooler's USB connection** (Lian Li GA II LCD). The screen freezes and the
  coolant reading is gone; the pump went on in every hang so far. It can also happen with the GIFs and videos of 0.2.x.
  There is no cure yet, so the new displays stand still at first, and moving ones are marked experimental. "Restart
  cooler USB" brought the cooler back in four real hangs. If it doesn't, shut the PC down.
- **The FanControl plugin in this release is 2.0.242.** New since 0.2.3:
  - It doesn't cure the hanging USB connection. Plug the cooler's USB cable straight into a USB 2.0 header on the
    motherboard, not into a hub or splitter.
  - If the cooler refuses pictures, the plugin stops sending them for a while, and the coolant, pump and fan readings go on.
  - Fan curves stay with the right fans however long the PC was off, and when a hub moves to another USB port.
  - A leftover pump control of the GA II LCD, which did nothing, is gone from FanControl. The pump's speed is still shown.
    FanControl then says that the sensor "…/ch1/ctl" is missing, for each profile that still has it: click Cancel, look
    whether the pump's real control (the motherboard's pump header) is on, and save the profile.
  - A wireless receiver that has failed is reset, and wireless fans get their speed before their lighting.
  - A wireless receiver that sends a broken list is asked again at once, so the log no longer fills with "list failed".
  - Saved ring colors are no longer lost while their file is in use or when FanControl is closed abruptly, and a failing
    device no longer fills the log.
  - The cooler's screen recovers when SpaceDeck's service stalls in the middle of a picture, and FanControl closes faster
    when an OpenRGB program hangs.
- **Before you install the plugin, update FanControl to V245 or newer** (an older one then shows no sensors at all) and close
  L-Connect. **Afterwards look at the Lian Li controls in FanControl:** they can come back switched off and without
  their curves. Switch them on, choose the curves again, save the profile, and look at the fan and pump speeds. The
  motherboard's pump header needs a curve with a minimum of 60 %.
- Let radiator fans follow the higher of coolant and CPU temperature (a Mix curve with Max in FanControl). When the cooler
  hangs, the coolant reading is gone, and a curve that uses only that no longer controls the fans.
- The installer can say once or twice that a restart is required, because SpaceDeck's background service is still running then.
  Carry on: in our test no restart was needed.
- Smart App Control in Windows 11 can block the installer, as it isn't code-signed yet, and has no "Run anyway".
- Not tried on a real PC yet: windows returning after sleep.

### Added
In the new look:
- **The look itself, in all skins.** Numbers keep one color; the bar and a symbol say the state: amber with a triangle
  is a warning, red with an octagon is critical, and blue or slate is full load, which is no problem. The skins as they
  were stay in the list under "As before 0.3".
- **History for any time from a minute to a year**, with a chart for each unit. Drag across a chart to zoom in, or choose
  last night or a time of your own. Alerts, crashes and recordings are marked, and a table gives each sensor's lowest,
  average and highest, and when it was highest. The recordings list says which sensors went past their limits.
- **Ready-made layouts for small screens.** "New dashboard" offers 1920 × 480, 480 × 1920 and the cooler's 480 × 480,
  filled with what your PC has, or an empty dashboard. Under Screens → Other monitors it opens on that screen at once.
- **Groups for one part of the PC**: up to three big numbers, the cores, and rows with peak and limit. Cooling and
  Voltages can be groups too.
- **Choose rows…** picks a section's rows, their order and names, and which have a bar, a number or a peak. The tile
  changes while you choose.
- **A shorter menu.** Voltages and fans are tabs of Sensors, Recordings a tab of History, automation a tab of Fan
  profiles. Sidebar, cooler screen, phone and other monitors are under Screens. Settings has a search.
- **A status line on every page** says that all is well, or what is wrong, since when, and has a button for it. The
  sidebar can show a short one (Screens → Sidebar; off at first).
- Dashboards say since when their lows and peaks count, with a Reset button.
- "Limit…" on every sensor in the Sensors tables, and "Move groups to fill a wide window" for each dashboard.
- Alerts page: a switch for each sound, and "Replace sensor…" for limits of a missing sensor.

In both looks:
- **Restart cooler USB**, for a Lian Li GA II LCD that has stopped answering: under Screens, Cooler screen, in the classic
  look with "Fix…" in the notice bar. It happens only when you press it and confirm, and only while the motherboard's
  pump header reads at least 1,500 RPM and the CPU is below 70 °C, at most once in 10 minutes and 10 times in 24 hours;
  otherwise it says why not. It names the header it reads: go on only if the cooler's pump is connected there. If it
  doesn't help, shut the PC down.
- **44 displays for the cooler screen**, sorted by what they show. They stand still unless you turn on "Motion", which is
  experimental (see the known problem above). Pick one under Cooler screen and adjust its colors there; each display
  keeps its own.
  - 32 show readings, most of them CPU and GPU, many also coolant and pump, from racing gauges to seventies ribbons.
    They say when a limit is passed, the readings stop, or the cooler gives no coolant or pump reading.
  - 12 have no text at all: stars, a jellyfish, a volcano, northern lights and others that grow and get wilder with load.
    "Grows with" picks what drives them. A sign on the picture shows a warning or a missing cooler reading, and a critical
    reading is written over it.
  - "Motion" is Off at first, or Light or Smooth (up to 30 frames a second). Moving displays take at most about a quarter
    of one processor core.
- **Two new tiles.** "Closest to limit" shows which readings are nearest to their warning. "Warnings" shows what is
  wrong now, with buttons for the graph, the limit and silencing.
- **Undo and redo** while you edit dashboards (Ctrl+Z, Ctrl+Y). The new look also has buttons for it.
- **Restore my old layout…** brings back the dashboards and the sidebar from before the first start of 0.3.0. Today's
  are copied to a folder first.
- **Phone page:** a QR code of the address on the Phone tab, and what to check if the page doesn't open.
- **Other programs can pair for sensor data only.** Their key opens no dashboards and no fan profiles.
- **Diagnostics says more:** when the processor temperature, the motherboard's sensors or memory temperatures are missing,
  when the PawnIO driver is outdated, and which fans send odd signals.
- The cooler's screen and, in the new look, the sidebar can be set up before you turn them on.
- **Easier on eyes and ears:** screen readers hear warnings, errors and results such as "Saved". With a Windows contrast theme
  on, SpaceDeck shows its High contrast look and your own again afterwards; classic looks do so only with a dark contrast
  theme. Switch it under Settings, Look.
- Sensor names such as PCH, CPU Socket and GPU Hot Spot have an explanation as tooltip.

### Changed
In both looks:
- **A voltage's bar runs from its lowest to its highest reading** instead of from 0, so a Vcore bar moves. Every
  reading counts, so the bar ends at the peak.
- **AMD Ryzen limits follow the model.** Ryzen 3000, 5000 and X3D desktop processors warn near the temperature where they slow
  down (a 7800X3D at 88 °C). All others keep 100 and 105 °C.
- Hard disks warn at 55 °C instead of 60, and are critical at 60 °C.
- **Windows return to their monitor** after it was off or unplugged, and after a restart, unless you moved them
  meanwhile. They keep their size between monitors with different scaling.
- **A graphics card or processor that is gone** says "Not found" and lets you choose another one, instead of showing a
  different card's readings under its name.
- **Backups leave out the topic of your phone alerts.** On a new PC, subscribe to the new topic.
- **A backup from another PC no longer turns on by itself** the network dashboard, automatic fan profiles, the update check, or
  phone alerts to another server. SpaceDeck lists what stayed off.
- Saving a backup names what could not be included, and an incomplete one never replaces an earlier one.
- A calculated total (A + B) shows no value while one of its sensors has no reading, instead of a lower total. Its window names
  the missing ones, with "Replace…" and "Remove". Limits and fan rules on it can't work meanwhile, and say so.
- The hardware report leaves out the addresses of wireless fans.
- Replacing a missing sensor suggests only the same kind of reading on the same kind of hardware. Alert limits move only
  between those. The list to choose from has core 2 before core 10.
- **Fan rules that lose their sensor:** one that cools more stays on, one that quiets the fans ends. The rule says so
  and offers "Replace sensor…".
- GIFs on dashboards rest while their window is hidden or minimized, and when animations are off in Windows.
- Removing a paired phone asks first and works at once. The Phone page says that the connection isn't encrypted, and points
  it out when Windows calls the network public.
- Uninstalling also removes the "start with Windows" entry; installed again, SpaceDeck puts it back. The installer no longer asks for a restart when PawnIO is
  missing, and refuses PCs with an Arm processor, whose sensors SpaceDeck can't read.
- The privacy note is complete now, and says how to delete everything.
- The plugin's zip has the full list of what to check after installing it, its license and the name of its original author.
- The setup checklist (Diagnostics, or Settings → Troubleshooting in the new look) says that readings have
  stopped, since when, and what to do. It says "Everything is set up" only when the processor temperature and the motherboard are
  really read, lists all versions, and offers a daily check for new ones.
- A new installation starts light or dark, as Windows is set, and takes over Windows' text size (up to 125 %).
- The fan profile choice "Keep the previous profile" is now "Go back to the previous profile", which is what it does.
- Dates read the same everywhere, in the order Windows uses: "Dec 17" in the US, "17 Dec" in Britain.
- Past alerts are kept for a year. The CSV export says on every row whether it is a reading or an average.

In the new look only:
- **Full load is no longer amber or red**: CPU and GPU load, power and fans change color after 10 seconds at 90 % or more.
  The sidebar shows it in blue. Dashboards do too, but in muted slate in Monochrome light and dark. Used memory and drive
  space still warn at 80 % and are critical at 90 %.
- Section bars move calmly instead of following every wobble, and keep their steps at full load. The numbers are still the
  readings themselves.
- A fan or pump driven at 100 % shows a full bar even if it runs a little slower than its fastest, and one that slows
  down loses its full-load color after a few seconds.
- Temperature bars all run from 0 to 100 °C, or further if a limit is higher, so they can be compared.
- Coolant is shown only from a sensor named for it, and "Load per core" shows each core's busiest thread.
- When readings stop, their graphs turn faint.
- A changed shortcut applies when you leave its box.
- Quiet hours and time rules follow your 12- or 24-hour clock.
- The phone page follows the look you chose on the PC.

### Fixed
- **The cooler's screen no longer keeps old numbers.** It used to freeze on the last picture when SpaceDeck was closed or
  stopped. Now it turns black: after about 20 seconds, or at once when SpaceDeck's background service stops.
- **Motherboard fans, pump, voltages and temperatures no longer repeat old numbers** while another program, such as
  FanControl, keeps the sensor chip busy. They are blank for a moment instead.
- A device that hangs no longer stops the graphics card, cooler, history and alerts. After 10 seconds SpaceDeck names it.
- **Peak and Low** no longer keep odd fan speeds, or the zeros and jumps right after sleep, and they go on through "Restart
  sensors".
- Graphics readings go blank after 3 seconds without an answer, not 12. A graphics card that is missing beside built-in
  graphics is looked for again.
- **Stability no longer counts harmless Windows notes as hardware errors.** Crash reports of the last 30 days that counted
  them are corrected. While Windows' log can't be read, it no longer counts "hours clean".
- Crash reports are not lost when a file is in use or a save fails, and keep the minutes before the crash.
- **Switching a fan profile no longer freezes SpaceDeck** while Windows asks for permission. If FanControl doesn't answer
  within 30 seconds, SpaceDeck says so.
- SpaceDeck's own profile switch no longer pauses the rules as if you had made it.
- Setting the PC's clock no longer stretches the pauses of rules or makes the processor's watts stand still.
- A fan's full speed comes from the FanControl profile in use.
- A dashboard, picture or video on the cooler comes back by itself after an error, and a video no longer races after sleep.
- Dashboards and long lists scroll with the keyboard: Tab to them, then arrow keys, Page Up and Page Down.
- Tile editor: limits stay right in °F when you change the sensor, a wrong number in a box you can't see no longer stops
  Save, and it fits small screens and large text.
- Charts of several voltages show every line, and voltage scales mark the 5 % limit.
- Two pumps are called "Cooler pump" and "Motherboard pump", and in the classic look a cooler's other temperature is no
  longer called "Coolant".
- The phone page follows changes to dashboards and the fan profile at once, uses the PC's decimal sign and works better
  with screen readers. It no longer puts its key in an address or receives the paths of your pictures.
- One program can no longer use up every connection to the background service, and Windows restarts the service if a part
  of it fails.
- History keeps a sensor's last hour when the sensor goes away, for example after a crash. Hours that lost one in the
  past week are filled in.
- **A wrong date on the PC no longer makes SpaceDeck delete stored history.** After a longer break, old files go a few days
  later.
- **Recordings no longer miss readings** while the window is busy, and a slow disk no longer makes the window stutter. One that
  couldn't be written to the end says so, and a replay file cut off by a crash opens up to there.
- If SpaceDeck started before PawnIO was installed, the first dashboard adds the missing readings by itself, unless you
  changed it.
- If Windows stops drawing SpaceDeck, it saves and restarts itself. Its window never opens larger than the screen.
- If a restore is cut off and then fails, your own files are put back.
- A dashboard file you copied by hand is kept as it is.
- A new graphics card no longer continues the old one's graphs, and "Reset peaks" also resets a processor core's load.
- Classic CSV exports include calculated sensors.
- Frosted glass is readable over white windows, and lists, tabs and tables show clearly where the arrow keys are.
- In High contrast, yellow readings no longer stand beside orange warnings: readings are white.
- Long release notes are no longer cut off in the classic look.
- Charts just past 24 hours no longer start empty, and they leave a gap where the PC was off.
- Critical alerts no longer come late after a warning.
- After waking up, or when the hardware can't be read, old values no longer look new.
- One tile SpaceDeck can't read no longer hides the whole dashboard.
- A settings file that is locked or damaged together with its copy no longer counts as a first start.
- Going back to 0.2.3 and forward again keeps new tiles and small-screen layouts.
- Two recordings started in the same second no longer overwrite each other.
- A recording's details are a table again.
- The sensor list for a calculated sensor is readable in dark looks, and its first row no longer looks chosen.
- A dashboard on the cooler screen takes on a new skin at once, background included.
- When the disk is full, a rule that records no longer starts a new recording every second. It tries again after 10 minutes.
- A minimized dashboard window comes back when you open it again or press its hotkey, and undoing "delete dashboard" brings
  back its window too.
- AMD processors: while another program blocks the reading, the temperature is blank instead of an old value.
- If the hardware can't be opened at the start, SpaceDeck tries again by itself. A graphics card whose driver stopped answering
  stays blank until it answers.
- "Restart sensors" no longer holds up all readings for half a minute when a device hangs.
- The fan profile list at the top turns on when FanControl is started or chosen after SpaceDeck.
- Settings no longer say "Saved" for an update interval that the background service refused, and a failed CSV export no longer
  blocks the next one.
- Removing a paired device ends its live view at once, and the phone page no longer makes SpaceDeck stall when it loads long
  graphs.
- A program that sends garbage to the background service can no longer fill the log.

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
