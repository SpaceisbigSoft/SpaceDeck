# Changelog

What changed in each SpaceDeck release. The newest version is at the top. Each section is also the text of that
version's [GitHub release](https://github.com/SpaceisbigSoft/SpaceDeck/releases) and what the app shows under
About → Updates.

## [Unreleased]

### Added
- Hardware sections (sidebar): **any row can show as a bar**, one wide bar from the row's name to the right edge,
  optionally with the number after it (numbers line up in one column down the section). Edit the section: under Rows,
  tick **Bar** for each row you want as a bar and **Number** for its number after the bar (a newly ticked bar starts
  with its number; rows with more than one value, like a core's clock and temperature, show numbers). Bar style
  (segments of 10 %, 5 % or 2 %, solid, or accent colour with an end mark) and Fan numbers as (RPM or percent of
  maximum) apply to the whole section. What a full bar means: load, fan duty and other percentages 100 %; a temperature 100 °C; a fan its
  maximum (FanControl's calibration, or the highest speed seen); memory used its total (VRAM, or all of the RAM); power,
  clocks, voltages and everything else the highest reading seen for that sensor (remembered across restarts). The
  tile's Color applies to its bars; numbers keep the skin's ink. The GPU section lists load, VRAM, power and fan last.
  Sections that showed fans as a bar or as a small bar beside the number keep that look as bars (5 % segments, the
  solid and accent styles kept); the small bar is gone.
- Hardware sections: **bars change colour near their maximum.** Edit the section → **Near maximum**: the whole bar
  turns amber from 85 % and red from 95 % (the default), only the bar's top end past 85 % and 95 % is coloured, or
  off. This applies to bars with a real 100 % (load, fan duty, percentages, memory used, temperatures out of 100 °C, and
  fans with a FanControl calibration), not to power, clocks, voltages or uncalibrated fans, whose 100 % is the highest
  reading seen. Alert limits still colour any row.
- Hardware sections: **Number colour**: the skin's ink (default), the same colour as the row's bar, or a colour of its
  own. The tile's Color is called **Bar colour** for sections.
- The sidebar's CPU section can show the liquid cooler's coolant temperature.
- The main window opens where it was left: position, size and maximized.

- Section bars: **Marker with low–high band** style (like the Voltages page): a line, a band from the lowest to the
  highest reading since the collector started or min/max was last reset, and a marker at the current reading.
- Section bars: right-click a section → **Reset learned maximums** to learn its fans', power's and other bars' 100 %
  again (FanControl calibrations stay).

### Changed
- Power bars in sections now turn amber and red near their recorded peak, like load.
- A bar's learned 100 % (fans without a FanControl calibration, power, clocks…) counts only a level held for about
  5 seconds, so one misread can no longer stick as the maximum; fan maximums learned the old way are learned again once.
- Fans without a FanControl calibration take their 100 % from their speed while FanControl holds them at 100 % duty, and
  a fan within 3 % of its 100 % shows full (fans at full speed read 96–98 % before).

### Fixed
- Rebuilding the sidebar (Sidebar builder) kept each section's rows and bars but dropped its Color; it now keeps the bar
  colour and the new colour settings.
- An accent-style bar now turns amber or red past its alert limits like the other bar styles.
- The collector looks for the motherboard's Super I/O chip again (10 s, 30 s and 2 minutes after starting) when it
  started without it, so fan, voltage and board temperature readings come back without a restart.
- SpaceDeck's FanControl plugin includes upstream FanControl.LianLi 1.1.47 (L-Connect looks read by product id,
  coolant check).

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
