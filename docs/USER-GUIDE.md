# SpaceDeck user guide

For SpaceDeck 0.3.2.

SpaceDeck shows your PC's temperatures, voltages, fan speeds, clocks, loads and power on dashboards you arrange yourself. It is free, runs on Windows, and keeps a history of your readings.

This guide describes the new look, which a new installation starts with. If you updated from an older version, you still have the look you had. If that is a classic look, your menu is different. To change to the new look, open **Settings**, then **Display**, and choose any entry under **Look** without "classic" in its name.

The pictures show the look "Monochrome dark" with example readings. Your PC will show other sensors.

> **SpaceDeck is not a safety device.** Readings can be wrong and alerts can be late. Keep the fan settings and thermal protections in your BIOS switched on.

## Contents

1. [Install and first start](#1-install-and-first-start)
2. [Find your way around](#2-find-your-way-around)
3. [Dashboards and tiles](#3-dashboards-and-tiles)
4. [Sidebar and other monitors](#4-sidebar-and-other-monitors)
5. [Sensors and their names](#5-sensors-and-their-names)
6. [Limits and alerts](#6-limits-and-alerts)
7. [History and recordings](#7-history-and-recordings)
8. [Fan profiles with FanControl](#8-fan-profiles-with-fancontrol)
9. [Cooler screen](#9-cooler-screen)
10. [Phone page and phone alerts](#10-phone-page-and-phone-alerts)
11. [Backup](#11-backup)
12. [Troubleshooting](#12-troubleshooting)
13. [Updating](#13-updating)
14. [Removing SpaceDeck](#14-removing-spacedeck)

## 1. Install and first start

**You need** Windows 11, or Windows 10 version 2004 or later, on a PC with an Intel or AMD processor. Windows on Arm isn't supported. Virtual machines show few or no sensors.

SpaceDeck has been tested on one PC: an Intel desktop with an NVIDIA graphics card, a Lian Li GA II LCD cooler and Windows 11. Other PCs are expected to work, but some sensors may be missing or have generic names.

1. Install the **PawnIO** driver from [pawnio.eu](https://pawnio.eu). SpaceDeck reads the processor's and motherboard's sensors through it.
2. Download `SpaceDeck-<version>-x64.msi` from the [releases page](https://github.com/SpaceisbigSoft/SpaceDeck/releases) and run it. It installs the app and a small background service.
3. On the installer's last page, leave **Open SpaceDeck** checked. Later you find SpaceDeck in the Start menu.
4. The first start opens a page with a **Setup checklist**. Fix what is marked **Problem**. If there is a button beside it, such as **Get PawnIO**, start there.
5. Choose **Show my dashboard**. SpaceDeck makes a dashboard from the sensors your PC has.

If you install PawnIO after SpaceDeck, wait about a minute. SpaceDeck notices it without a restart.

**If Windows warns you about the installer:** it isn't code-signed yet. SmartScreen may ask you to confirm with **More info**, then **Run anyway**. Smart App Control in Windows 11 can block the installer completely, with no way to allow it. Please don't turn that protection off just for SpaceDeck; wait for a signed version.

**If you play games with anti-cheat:** keep PawnIO up to date. FACEIT blocks versions before 2.1. Other anti-cheat programs haven't been tried and may object to the driver.

**When you close the window for the first time,** SpaceDeck asks whether to keep running in the tray:

- **Keep running**: alerts, the sidebar, the phone page and the cooler screen go on.
- **Close SpaceDeck**: they stop until you start it again. The background service still records history.

You can change this later under **Settings**, **Start-up and tray**, with **Keep running when I close the window**. There you also find **Start with Windows** and **Minimize to the tray**. When SpaceDeck is in the tray, right-click its icon and choose **Open SpaceDeck** or **Exit**.

## 2. Find your way around

![The dashboard page with its menu on the left](images/guide/01-dashboard.png)

The menu is on the left:

| Page | What you do there |
|---|---|
| **Dashboard** | See and arrange your readings |
| **Sensors** | See every sensor, rename it, set its limit |
| **History** | Look back up to a year, and record sessions |
| **Alerts** | Set limits and notifications |
| **Fan profiles** | Switch FanControl profiles by hand or automatically |
| **Stability** | See hardware errors Windows logged, and crash reports |
| **Screens** | Set up the sidebar, cooler screen, phone page and other monitors |
| **Settings** | Change the look, units, start-up, backup and more |

In a narrow window the menu shows only its symbols.

**The status line** near the top of each page says that all is well, or what is wrong. If something can be done, there is a button beside it.

**Colors on the bars:**

- Amber with a triangle: a warning.
- Red with an octagon: critical.
- Blue or slate: full load. This is no problem.

**Marks on the bars:** many readings have two limits, and each has its own mark on the bar. The words say which is which, such as "warns at 85, critical from 95". Where there is little room, they say "limits 85 and 95". A small diamond marks the peak.

![The dashboard with a critical processor temperature: the status line says what is wrong](images/guide/15-problem.png)

**To change the look,** open **Settings**, **Look**. You can also set **Accent color**, **Text and layout size**, **Clock** and **Temperature unit** there. The **Search settings** box finds any setting by name.

## 3. Dashboards and tiles

A dashboard is a page of tiles. You can have several; they are the tabs at the top. A dashboard uses the whole width of its window. Only layouts for a small screen keep their shape.

**To make a new dashboard:**

1. Choose **+ New dashboard**.
2. Type a name and choose what to start with: **Devices**, **Wide small screen**, **Tall small screen**, **Square cooler screen** or **Empty**. All but the last are filled with readings your PC has.
3. Choose **Create**.

**To change a dashboard:**

1. Choose **Edit layout**.
2. Drag a tile to move it. Drag its lower right corner to resize it. Click a tile for its buttons: **Change…**, **Duplicate** and **Remove tile**.
3. Choose **Done**. If you changed something, an **Undo** button appears below the tiles.

![A dashboard while you edit it](images/guide/03-edit-layout.png)

While you edit, **Undo** (Ctrl+Z) takes back one step and **Redo** (Ctrl+Y) brings it back. **Discard changes** goes back to how the dashboards were when you chose **Edit layout**, and ends editing. If that was a mistake, choose **Undo** below the tiles.

**To add a tile:**

1. Choose **Edit layout**, then **Add tile…**.
2. On the left, choose the kind of tile, such as **Big number**, **Gauge**, **Chart**, **Fans and pump** or **Picture or GIF**.
3. In the middle, choose the sensor or sensors.
4. On the right, set the title, scale and color if you like, then choose **Add tile**.

![The window for a new tile](images/guide/04-add-tile.png)

Two tiles are useful when something goes wrong. **Closest to limit** shows the readings nearest to their limits. **Warnings** shows what is past its limit now.

**To show one part of the PC as a group,** add the tile **Hardware section**, choose the hardware, and under **Show as** choose **Group with big numbers**.

**To choose the rows of a group:**

1. Right-click the tile and choose **Choose rows…**. While you edit the layout, click the tile: the button is among its other buttons.
2. Uncheck **Show** to hide a row. The arrows under **Order** move it up or down. Type your own name under **Name**.
3. Check what the row gets: **Big number** (up to three in a group), **Bar**, **Number** or **Peak**. The tile changes as you choose.
4. Choose **Done**. **Reset to default rows** goes back to SpaceDeck's own choice.

![A dashboard made of groups: CPU, graphics card, cooling, memory and voltages](images/guide/02-dashboard-groups.png)

**More buttons while you edit.** They are in the same place on every dashboard:

- **Rename dashboard…**, **Duplicate dashboard** and **Delete dashboard…** are for the whole dashboard. **Move tab left** and **Move tab right** change the order of the tabs.
- **Background…** puts a picture or GIF behind all tiles.
- **Export…** saves the dashboard to a file, and **Import…** adds one from a file.
- **Square layout** or **Screen layout** is for a cooler screen or a small monitor: you edit in a frame of the screen's shape.
- **Move groups to fill a wide window** rearranges the groups when you make the window wider.
- **Reset to default layout…** replaces every tile with SpaceDeck's own layout for your PC. An update never changes your layout, so choose this if you want the newest one. On a "Devices" dashboard you get the ordinary layout, not the device tiles; to start that one afresh, make a new dashboard with **Devices**.
- **Restore my old layout…** brings back your dashboards and sidebar from before the last update, if there is a copy.

**Without editing:** to rename, duplicate, export or delete the dashboard you are looking at, choose the button with three dots beside **Edit layout**, or right-click its tab. After deleting one, **Undo** below the tiles brings it back.

**Lows and peaks:** the dashboard says since when they count. **Reset** starts them again. History keeps its readings.

### Every device on one page

The choice **Devices** makes a dashboard with a tile for each part of your PC: processor, graphics card, motherboard, cooler, memory, drives and so on. New hardware gets its tile by itself. A tile you remove stays away.

![The Devices dashboard with a tile for each part of the PC](images/guide/16-devices.png)

1. Choose **+ New dashboard**, then **Devices**.
2. Choose **Create**. The dashboard is called "Devices" unless you type another name.

Each reading shows its value, a graph of the last 5 minutes, and its lowest and peak value. Where there is little room, arrows stand for low and peak. The processor's tile also shows every core; point at a core for its low and peak. With more than 32 cores, a button under "Cores" shows them.

**Click a reading** for a larger graph with its limits, for **5 minutes** or **1 hour**. **Limits…** and **Open in History** are there too.

**The colors say what is measured.** Temperatures have one color on every tile, loads another, and so on for power, voltage, fan and pump speed, and clock. The line at the top names them.

**To change the colors:**

1. Choose **Colors…**.
2. Choose **By kind of reading**, or **One color** for everything.
3. Pick a color, or enter your own under **Custom**. The tiles change as you choose.
4. Choose **Done**. **Reset colors** goes back to SpaceDeck's own colors.

![Choosing a color for each kind of reading](images/guide/19-devices-colors.png)

Past a limit, the number and the graph turn amber with a triangle, or red with an octagon. The words below it name the limit, such as "Critical from 95". These colors always stay the same.

![The Devices dashboard with a warning and a critical reading](images/guide/17-devices-problem.png)

**To rearrange the tiles,** choose **Edit layout**. Each device is a tile of its own: drag it to move it, and drag its lower right corner to resize it. **Remove tile** takes it off this dashboard only. The other tiles close up by themselves, so no gaps stay. If the tile had readings from another device, they go back to that device's tile.

![One device chosen in edit mode](images/guide/20-devices-edit.png)

**To rearrange the readings on a tile,** choose **Edit layout** too:

- **Move a reading:** drag it before or after another one. A line shows where it will go. The rest closes up by itself.
- **Move a whole section:** drag its heading, such as "Voltages". All readings below it, up to the next heading, come along. Drop it just above another heading or at the end of the tile. If you drop it between other readings, the ones after it then stand under your heading.
- **To another device's tile:** drop the reading or heading there. It then lives on that tile, and its device stands behind the reading's name, such as "System Fan #1, Motherboard".
- **A tile of its own:** drop the reading or heading on a free place of the dashboard. A heading becomes the title of the new tile. To put the readings back, choose **Remove tile** on it.
- **Resize:** drag the lower right corner of a reading. It can be up to as wide as the tile, and small, normal or large. Headings can't be resized.
- **Go back:** **Undo** takes back one step. While you edit, right-click a reading you resized for **Automatic size**, or a tile you rearranged for **Standard order**.

With the keyboard, the arrow keys move the chosen reading, and Shift with an arrow key resizes it. Esc stops a drag.

Drag the tile itself by its title line. While you edit, **Choose rows…** at its foot and its three dots don't react; right-click the tile instead. When you choose **Done**, a click on a reading opens its graph again and nothing can be moved by accident.

![Moving one reading while editing](images/guide/21-devices-drag-reading.png)

![Moving the section "Voltages" by its heading](images/guide/22-devices-drag-heading.png)

**To put one device on another dashboard,** open that dashboard, choose **Edit layout**, **Add tile…**, then **Device**. On the right, pick the device and choose **Add tile**.

**To choose what a tile shows,** choose **Choose rows…** at its foot. Beside it you see how many readings are hidden. **Standard selection** goes back to SpaceDeck's own choice. To hide one reading quickly, right-click it and choose **Hide**.

![Choosing the readings of one device](images/guide/18-devices-choose-rows.png)

**To rename a tile,** choose the button with three dots at its top, then **Rename heading…**. **Use the device's own name** in the same menu takes that back.

Drives and network adapters are off at first. To get their tiles, turn them on under **Settings**, **Troubleshooting**.

You can add and arrange device tiles only in the new look. The phone page doesn't show them.

## 4. Sidebar and other monitors

### Sidebar

The sidebar is a narrow dashboard at the left or right edge of a monitor.

![The sidebar with CPU, graphics card, memory and motherboard](images/guide/05-sidebar.png)

1. Open **Screens**, **Sidebar**.
2. Choose **Build or update…**.
3. Check what you want to see, then choose **Create** (**Update** if you have a sidebar already). This also turns the sidebar on.

On the same page:

- **Monitor**, **Edge**, **Width**, **Size** and **Opacity** set where it is and how it looks.
- **Reserve screen space** keeps other windows beside it, as at the taskbar.
- **Hide for full-screen games and videos** hides it while one fills that monitor.
- **Status line at the top** adds a short line that says whether all is well. It is off at first.

To hide the sidebar, right-click it and choose **Hide sidebar**, or turn off **Show the sidebar**. To bring it back, choose **Show sidebar** in the tray menu, or turn the switch on again.

### A dashboard on another monitor

1. On the **Dashboard** page, open the dashboard and choose **Open in own window**.
2. Drag the window to the other monitor.
3. Press F11 for full screen.

Choose **Options** at the top right of the window for **Always on top**, **Opacity**, **Size**, **Rotate dashboards** and more. A right-click on a free place opens the same menu; on a group or device tile it opens that tile's own menu. **Click-through** sends your clicks to whatever is behind the window. You turn it off from the tray icon or with its shortcut, because the window then no longer takes clicks.

The keyboard shortcuts are under **Settings**, **Shortcuts**. At first they are Ctrl+Alt+D to show or hide dashboard windows, and Ctrl+Shift+Alt+C for click-through.

### A small extra screen

1. Open **Screens**, **Other monitors**, and choose **New dashboard…**.
2. Choose **Wide small screen** (1920 × 480) or **Tall small screen** (480 × 1920).
3. If a monitor of that size is connected, leave **Show it on that screen now** checked.
4. Choose **Create**.

![The ready-made layout for a 1920 × 480 screen](images/guide/06-small-screen-1920x480.png)

## 5. Sensors and their names

**Sensors** has three tabs: **All sensors**, **Fans and pump**, and **Voltages**.

![The list of all sensors](images/guide/07-sensors.png)

To find a sensor, type part of its name in the search box or choose a type, such as **Temperatures**. **Show advanced** adds rarely used values.

- **Rename…** gives a sensor a name you recognize. This helps with fans, which often have names like "System Fan #2".
- **Limit…** sets when the sensor warns you.
- The button with three dots has **Hide**, **Reset lowest and highest** and **Correct the reading…**.

**Correct the reading** is only for a board that reports a wrong value, such as a 12 V rail shown as 1.1 V. Alerts and charts then use the corrected value.

**The two pumps:** "Board pump" is the speed at the motherboard's pump header. "Cooler pump" is what the cooler itself reports.

To get a hidden sensor back, check **Show hidden**, then choose **Show again** in its three-dot menu.

**To make a sensor from others,** such as CPU and graphics card power together, choose **Add calculated sensor…**. It works in tiles, alerts, recordings and History. To change or delete it, choose **Edit calculated sensor…** in its three-dot menu. If you delete it, its limits are deleted too.

**If readings stand still for a moment,** another program is keeping the processor busy. SpaceDeck keeps the last values for up to 8 seconds, a graphics card's for 3. An old value can start an alert, but never end one. After that, the values disappear. If nothing at all arrives, SpaceDeck says that there are no readings.

### After you change hardware

**If one sensor is missing,** look for **Replace sensor…** on the tile, limit or rule that used it, and pick the new sensor.

**After a new graphics card,** the status line says "Graphics card not found" and names the old card. This can take half a minute. You can change everything in one go:

1. Open a dashboard that has tiles of the old card. **Show dashboard** in the status line takes you there.
2. Choose **Choose card…** in the status line. In the menu, pick the new card. If several tiles used the old card, take the entry that ends in "for all … tiles set to" and the old card's name.
3. SpaceDeck lists everything else that still uses the old card: tiles on other dashboards, alert limits, switching rules, calculated sensors and History. Check the list.
4. Choose **Replace all**, or **Not now** to leave the rest as it is.

**Undo** brings back the tiles only. The list also names the sensors that the new card doesn't have.

**After a new processor,** it works the same way with **Choose processor…**.

**If you took the card out for good,** choose **Remove its tiles…**. SpaceDeck asks first. Tiles on other dashboards stay.

**If you didn't change the card,** it may have stopped answering. Choose **Restart sensors** under **Settings**, **Troubleshooting**.

**If SpaceDeck says that limits or rules "now go by another reading",** the new card numbers its sensors differently, or two devices changed places. An alert could then watch the wrong sensor. Choose **Check…** and look at the list. **Replace all** moves the settings to the right sensors. **Keep as it is** leaves them and ends the message. If the new card has no such sensor, the message stays until you change or remove that limit or rule, or keep it.

## 6. Limits and alerts

SpaceDeck sets limits for the most important sensors by itself. Some of them:

| Sensor | Warning | Critical |
|---|---|---|
| Coolant | 45 °C | 50 °C |
| Intel desktop processor | 85 °C | 95 °C |
| Graphics card core | 80 °C | 88 °C |
| Hot spot, GeForce card | 95 °C | 105 °C |
| Hot spot, Radeon card | 105 °C | 109 °C |
| Hard disk | 55 °C | 60 °C |
| SSD | 60 °C | 70 °C |
| Pump and CPU fan | none | 200 RPM or below |

AMD Ryzen limits depend on the model. Memory sticks use the limits they report themselves, or else 55 °C and 85 °C. Graphics built into an AMD processor warn at 100 °C, critical from 105 °C.

Drives are off at first, so their limits can't warn you until you turn on **Drives** under **Settings**, **Troubleshooting**. A pump or fan only warns once SpaceDeck has seen it turn, so an empty header raises no alert.

> **Is your pump on a header that takes a fan or a pump,** such as "System Fan #5 / Pump"? SpaceDeck treats that as a fan and **doesn't warn when it stops**. Give it a name with "pump" under **Sensors** to get the pump alert.

![The Alerts page with its limits](images/guide/08-alerts.png)

**To change a limit:**

1. Open **Alerts** and search for the sensor under **Limits**.
2. Type the values in **Warns at** and **Critical from**. **Warns at or below** and **Critical at or below** are for values that must not drop, such as voltages and fan speeds. A reading exactly at a limit counts as past it. An empty box means no limit.
3. The switch in the **Alert** column turns the alert for this sensor on or off.

To set a limit for a sensor that isn't in the list, search for it in the same box and choose it below. After you changed a limit, **Reset** brings back SpaceDeck's own. For a limit you added yourself, the button is called **Remove**.

An alert starts after three updates past the limit, so a short spike doesn't disturb you. It ends when the reading is clearly back for five.

If a limit's sensor is missing or switched off, the page says that the limit doesn't work.

> **Alerts only work while SpaceDeck is running,** in its window or in the tray.

**Notifications** are further down on the same page:

- **Windows notifications**, **Warnings too** and **Back to normal** choose what you are told.
- **Repeat while critical** reminds you while a critical alert lasts.
- **Sound for critical alerts** and **Sound for warnings** are separate switches.
- **Quiet hours** stop notifications and sounds at night. They are off at first; turn them on and set the times. With **Critical alerts anyway**, critical ones still come through.
- **Send test notification** shows whether it works.

Under **Active now**, **Show graph** opens the sensor in History. To stop the reminders for one critical alert, choose **Silence until it clears**.

A limit set in a tile only colors that tile. It sends no notification.

## 7. History and recordings

### History

The background service saves your readings even while the SpaceDeck window is closed:

- every reading for 24 hours
- values per minute for 7 days
- values per hour for a year

If the stored history reaches its size limit, the oldest part goes earlier.

![History with a chart and a table](images/guide/09-history.png)

1. Open **History**, **Charts**. At first it shows the temperatures and the power of processor and graphics card.
2. Choose **Add sensor**. You can show up to six sensors. **Add fans** adds the fans that are turning.
3. Choose a time, from **1 min** to **1 year**. **Last night** shows 10 PM to 7 AM. **Pick a time…** lets you enter your own.
4. Drag across a chart to zoom in. **Zoom out** goes back. **Earlier** and **Later** show the time before and after.

The limits are dashed lines. Each chart shows those of one sensor. Point at another line, or click a sensor in the table, to see its limits. The words, such as "Warns at 85 °C", are to the right of the chart.

A gap in a line means that there was no reading. Where there is room, the chart says so.

The table shows each sensor's lowest, average and highest value, and when it was highest. Crashes, alerts and fan profile switches are marked on the charts. If there are any in the time shown, you can turn the marks off with **Mark crashes, alerts and fan profile switches**. **Export…** saves the sensors and time shown as a CSV file.

Calculated sensors are now recorded like the others. For the time before you updated, SpaceDeck works them out from averages, so short peaks can be missing there. The table says so.

### Recordings

A recording saves every visible sensor while it runs, for example during a game or a benchmark.

1. Open **History**, **Recordings**.
2. Type a name if you like, and choose **Start recording**.
3. When you are done, choose **Stop and save**.

**Open** shows the summary: lowest, average and highest, and how long each sensor was past its limits. **Open CSV** opens the readings in your spreadsheet program. Recordings only run while SpaceDeck is running, also in the tray.

### After a crash

After a blue screen or a sudden restart, open **Stability**. The crash report shows what Windows recorded and what the sensors read in the minutes before. The meanings given there are the usual causes, not a diagnosis.

## 8. Fan profiles with FanControl

SpaceDeck never controls fans itself. [FanControl](https://github.com/Rem0o/FanControl.Releases), a separate free program, does that. SpaceDeck asks it to load one of the configurations you saved there. SpaceDeck calls them fan profiles.

**To set it up:**

1. Install FanControl and set your fan curves in it.
2. In FanControl, save one configuration for each profile, such as "Quiet" and "Full speed", with **File**, **Save as…**.
3. In SpaceDeck, open **Fan profiles**. Your profiles are listed under **Profiles**.

If FanControl isn't found, open **Settings**, **Troubleshooting**, and choose **Browse…** beside **FanControl location**.

**To switch by hand,** choose **Switch** beside a profile, or use the **Fan profile** list on the dashboard or in the tray menu. Windows may ask for permission.

### Switch automatically

![Rules for switching fan profiles automatically](images/guide/10-automatic-switching.png)

1. Open **Fan profiles**, **Automatic switching**.
2. Turn on **Switch fan profiles automatically**.
3. Choose **Add rule…**. A rule can apply while a program runs, when a sensor is at or above or at or below a value, or at a time of day.
4. Choose the profile to switch to, and choose **Save**.

Rules are checked from top to bottom, and the first one that applies wins. Under **When no rule is active** you choose what happens afterwards.

If you pick a profile yourself, in SpaceDeck or in FanControl, the rules pause, for 60 minutes at first. You can change that under **Pause after you pick a profile yourself**. **Resume** ends the pause.

**While an alert is active** picks a profile for a warning and for a critical alert. At first none is chosen. When the alert ends, SpaceDeck switches back, unless you turn off **Switch back when the alert ends**. Only temperature, fan and pump alerts use it. It also works during a pause and while the switch for the rules is off. SpaceDeck must be running, also in the tray.

## 9. Cooler screen

SpaceDeck can show its own picture on the 480 × 480 screen of a **Lian Li GA II LCD** cooler. This needs FanControl and SpaceDeck's Lian Li plugin for it.

### Install the plugin

> **Check your pump and fans after this.** Installing or updating the plugin can leave the Lian Li controls in FanControl switched off and without their curves.

1. Update FanControl to **V245 or newer**. With the plugin, an older one shows no sensors at all.
2. Make sure FanControl is in a folder that only administrators can change, such as Program Files. From Downloads or the desktop, SpaceDeck refuses the plugin's connection.
3. Switch off **L-Connect**. Closing its window isn't enough, because its background service goes on. The [plugin's page](https://github.com/SpaceisbigSoft/SpaceDeck.FanControl.LianLi#using-it-with-l-connect) has the steps. L-Connect and the plugin can't run at the same time.
4. Download `FanControl.LianLi-SpaceDeck-<version>.zip` from the same release as SpaceDeck, and unzip it.
5. Right-click `FanControl.LianLi-SpaceDeck.dll` and choose **Properties**. If there is a box **Unblock**, check it and choose **OK**. Otherwise FanControl may ignore the plugin without a message.
6. In FanControl, choose **Install plugin** and pick that file.
7. Look at the Lian Li controls in FanControl. Switch them on, choose their curves again, and save the profile.
8. Look at the fan and pump speeds. Make sure that they turn.

### Pump safety

- **On the GA II LCD, the pump follows the motherboard's pump header.** That is the header the cooler's pump cable is plugged into. In FanControl, give it a curve with a **minimum of 60 %**.
- **Set a safe speed in the BIOS too:** a fixed high speed, or a curve that reaches full speed well before the processor's limit. The pump follows the BIOS while FanControl isn't running.
- **Don't let radiator fans follow the coolant alone.** In FanControl, use a **Mix** curve with **Max** of coolant and CPU temperature. If the cooler stops answering, the coolant reading is gone. Fans that follow only that then stay at the speed they had, however hot the processor gets.
- **On a Galahad II Trinity,** the plugin sets the pump speed itself. Never let its curve go below 60 %. The pump keeps its last speed when FanControl stops.

### Choose what the screen shows

![Choosing a ready-made display for the cooler screen](images/guide/11-cooler-screen.png)

1. Open **Screens**, **Cooler screen**.
2. Under **What it shows**, choose **A dashboard**, **A ready-made display**, **A picture**, **An animated GIF or a video (experimental)** or **A slideshow of a folder**.
3. Turn on **Use this screen**. The preview shows the last picture that was sent. When sending stops, the picture is dimmed and shows the time.

There are 44 ready-made displays in six groups, such as **CPU and GPU** or **Coolant and pump**. Choose a group in the row of buttons to see its displays. This changes nothing on the cooler yet. When you click a display, the cooler shows it, and so does the preview beside or above the list.

The 12 displays under **Growing (no text)** are pictures that grow with load. Below them you choose what the display grows with. You can also change each display's colors, further down on the page.

For a dashboard, turn on **Use this screen** first. SpaceDeck makes one called "Cooler screen" if none is chosen. **Edit layout** then opens it in a frame of the screen's shape.

If the picture is turned the wrong way, change **Rotation**. When SpaceDeck stops, the screen turns black after about 20 seconds. When FanControl stops, the last picture stays, and its readings are then old.

### Moving pictures are experimental

> **Known problem:** moving pictures can hang the cooler's USB connection. The screen freezes, and the coolant reading is gone. In every hang seen so far the pump kept running, but check it yourself. There is no cure yet.

For this reason the ready-made displays stand still, and **Motion** is **Off** at first. The safest choice is to leave it off. The problem can also happen with GIFs, videos, slideshows with GIFs, and dashboards with a GIF.

### If the cooler stops answering

1. **Check the pump first.** Look at **Board pump** in SpaceDeck, or at the motherboard's pump header in FanControl, and at the cooler itself. "Cooler pump" shows nothing now, because the cooler doesn't answer. If the pump doesn't turn, or you can't tell, **shut the PC down at once**.
2. End games and other programs that keep the PC busy.
3. Open **Screens**, **Cooler screen**, or choose **Fix…** in the status line.
4. Choose **Restart cooler USB…**. SpaceDeck names the motherboard header whose speed it reads. **Go on only if the cooler's pump is connected to that header.**
5. Choose **Restart cooler USB**. The coolant reading and the screen stop for a few seconds.
6. Check the pump speed again. If SpaceDeck says **Check the pump now** and the pump doesn't speed up again, or you can't tell, shut the PC down.
7. If the cooler still doesn't answer, shut the PC down fully, then start it again.

SpaceDeck only allows the restart when it is safe; otherwise it says why not. The main conditions:

- The cooler hasn't answered for 2 minutes.
- There is only one such cooler, and Windows still sees it.
- The motherboard has a header with "Pump" in its own name, and it has read at least 1,500 RPM for 10 seconds. If there are several, all of them must.
- The processor is below 70 °C.
- The last restart was at least 10 minutes ago, and there were fewer than 10 in 24 hours.

If your cooler's pump is on another header, such as the CPU fan's, SpaceDeck can't restart the cooler. Shut the PC down fully, then start it again.

The restart has brought the cooler back in four real hangs. It never happens by itself.

If hangs come back, set **Motion** to **Off** and show no GIFs or videos. Plug the cooler's USB cable straight into a USB 2.0 header on the motherboard, not into a hub or splitter.

## 10. Phone page and phone alerts

### Your dashboards on a phone or tablet

![The Phone tab](images/guide/12-phone.png)

> The connection isn't encrypted. Use it only in your home network, never in a café or hotel. It can't be reached from the internet.

1. Open **Screens**, **Phone**, and turn on **Serve on the home network**.
2. If Windows asks about its firewall, allow SpaceDeck on private networks.
3. Connect the phone to the same home network.
4. Scan the code shown in SpaceDeck with the phone's camera, or type the address into its browser.
5. Enter the PIN shown in SpaceDeck. Each device asks for it once. The PIN changes after each device, so use the one shown at that moment.

On Android, "Add to Home screen" in Chrome's menu makes the page look like an app.

**If the page doesn't open,** check that the phone isn't on a guest Wi-Fi, that Windows treats your home network as private, and that its firewall lets SpaceDeck through. SpaceDeck must be running, also in the tray.

**Paired devices may switch the fan profile** is off at first. To lock a device out, choose **Remove** beside it under **Paired devices**. If pairing is locked after too many wrong PINs, choose **New PIN**. Paired devices stay paired.

### Alerts on your phone

Alerts reach your phone through **ntfy**, a free app for Android and iPhone.

1. Install the ntfy app on your phone.
2. In SpaceDeck, open **Screens**, **Phone**, and go to **Alerts on your phone**.
3. In the ntfy app, tap **+** and subscribe to the text shown beside **Topic**.
4. Turn on **Send alerts to my phone**.
5. Choose **Send test**.

The alert's text, with the sensor's name and reading, leaves your PC and goes through the ntfy server. Anyone who knows your topic can read it there, so keep the long random one.

Phone alerts only come while SpaceDeck is running, also in the tray. **Quiet hours** apply to them too.

### Other programs

Programs such as Home Assistant or Grafana can read your sensors. The switches are under **Screens**, **Other programs**. Turn on **Serve on the home network** there first; it is the same switch as on the **Phone** tab. The [README](../README.md#sensor-data-for-other-programs) explains how to connect them.

## 11. Backup

![The Backup settings](images/guide/14-backup.png)

**To save a backup,** open **Settings**, **Backup**, choose **Save backup…**, and pick a place for the file. Keep a copy outside this PC.

**In the backup:** dashboards, alert limits, sensor names, calculated sensors, fan profile rules, settings (also those of the background service), and the pictures, GIFs and videos your dashboards and the cooler screen use (up to 64 MB each, 256 MB together).

**Not in the backup:** history, recordings, paired devices, the topic and access token of your phone alerts, slideshow folders, where FanControl is installed, and starting with Windows. Your FanControl configurations aren't in it either.

**To restore one,** choose **Restore backup…**. SpaceDeck asks first, keeps a copy of your current files, and restarts. On a new PC, subscribe to the new topic in the ntfy app. The phone page, automatic switching, fan profiles for alerts and the daily update check stay off there until you turn them on; SpaceDeck lists them.

A backup can contain personal things, such as your pictures and folder names. Look at what is in it before you give it to someone.

## 12. Troubleshooting

Start with **Settings**, **Troubleshooting**. The **Setup checklist** shows what works, what to check and what is a problem. It also says which kinds of sensors are switched off.

![The setup checklist](images/guide/13-troubleshooting.png)

| What you see | What to do |
|---|---|
| Processor or motherboard readings are missing | Install PawnIO, or update it, from [pawnio.eu](https://pawnio.eu). Then choose **Restart sensors**. |
| No readings at all | If **Start service** is shown, choose it. Otherwise choose **Restart sensors**. If that doesn't help, restart the PC. |
| The graphics card's readings stopped | Choose **Restart sensors**. |
| "Graphics card not found" | See [After you change hardware](#after-you-change-hardware). |
| A tile says "Switched off" | Turn that kind of sensor on again under **Settings**, **Troubleshooting**. |
| Games or the PC stutter | See [If something stutters](#if-something-stutters). |
| Fan or voltage names make no sense | Rename them under **Sensors**. Hide what you don't need. |
| Drives or network don't show | They are off at first. Turn on **Drives** or **Network adapters** under **Settings**, **Troubleshooting**. |
| No fan profiles | Open **Settings**, **Troubleshooting**, and choose **Browse…** beside **FanControl location**. If FanControl is found but the list is empty, save a configuration in FanControl first. |
| FanControl shows no sensors after you installed the plugin | Update FanControl to V245 or newer. |
| No cooler under **Cooler screen** | Start FanControl, and check that the plugin is installed and L-Connect and its service are switched off. |
| The cooler screen froze and coolant is gone | See [If the cooler stops answering](#if-the-cooler-stops-answering). |
| No alerts | Keep SpaceDeck running in the tray. Check **Windows notifications** and **Quiet hours** on the **Alerts** page. |
| A dashboard window takes no clicks | Right-click the tray icon and turn off **Click-through dashboard windows**. |
| The app and the background service have different versions | Install the newest SpaceDeck again. The installer updates both. |

Leave **USB fan and cooler controllers** off while FanControl or its plugins control such a device. Two programs talking to one controller can disturb each other.

### If something stutters

Reading the hardware may be the cause. To find out, switch off one kind of sensor at a time under **Settings**, **Troubleshooting**, and see whether the stutter stops:

- **Graphics cards**: try this if games stutter.
- **Memory temperatures**: try this if the whole PC stutters or readings get stuck. Lighting programs use the same connection to the memory.

If it makes no difference, turn the switch on again. While it is off, those readings are missing and their limits can't warn you.

### Known gaps and help

**Not supported yet:** Intel's newest laptop processors (Panther Lake, Arrow Lake-U) show no temperature, clock or power. GeForce RTX 50 cards have no hot spot reading.

**To ask for help,** choose **Save report…** beside **Save a hardware report** and add the file to an [issue on GitHub](https://github.com/SpaceisbigSoft/SpaceDeck/issues/new/choose). It lists your hardware and readings, without serial numbers or personal files. **Copy** beside **Copy diagnostics** copies the checklist as text.

## 13. Updating

1. Save a backup.
2. Open **Settings**, **About and updates**, and choose **Check now**.
3. If there is a new version, choose **Download and install**, or **Open download page** to get it yourself.
4. SpaceDeck asks once more, then closes, and the installer opens. If others are signed in to this PC, it closes for them too. Windows asks for administrator approval.

You don't need to restart the PC. If you update from 0.3.0 or older, the installer may still say so.

SpaceDeck looks for updates by itself only if you turn on **Check for a new version once a day**. Even then it installs nothing until you say so.

Your settings, history and look stay. If you use the plugin for the cooler, look in the release notes whether it has a new version. If so, install it too, then check the fans and pump as in [Install the plugin](#install-the-plugin).

**Coming from 0.3.0:**

- The plugin is the same (2.0.242), so there is nothing to install for the cooler.
- **If your pump is on a header that takes a fan or a pump,** such as "System Fan #5 / Pump", it no longer has a pump alert. Give it a name with "pump" under **Sensors** to get it back.
- Some names are new. A graphics card's watts are now "GPU power" in every list.
- Your dashboards stay as they were. The default layout is a little different now; **Reset to default layout…** gets it.

**Coming from 0.2.x:** coolant now has limits from the start, a warning at 45 °C and critical at 50 °C. If your loop runs warmer, change them on the **Alerts** page. After the plugin update, FanControl can say that a sensor ending in "/ch1/ctl" is missing. Choose **Cancel**, check that the motherboard's pump header is switched on, and save the profile.

## 14. Removing SpaceDeck

1. If you want to keep your setup, save a backup first.
2. In Windows, open **Settings**, **Apps**, and uninstall SpaceDeck. This removes the app and the background service.

Your data, PawnIO and the plugin stay. To remove them too:

**The plugin.** Close FanControl. In its `Plugins` folder, delete the folder `LianLi-SpaceDeck`. If you copied `FanControl.LianLi-SpaceDeck.dll` there by hand, delete that file. Its log and settings are in `%LocalAppData%\FanControl.LianLi`.

> FanControl then no longer controls the Lian Li fans. Check at once that the fans and the pump still turn.

**Your data.** Delete these folders. You can paste the paths into the address bar of File Explorer:

- `%AppData%\SpaceDeck`: settings, dashboards and recordings
- `%ProgramData%\SpaceDeck`: history, crash reports, logs and the background service's settings. Windows asks for administrator permission.

**PawnIO.** Uninstall it under Windows **Settings**, **Apps**. Keep it if FanControl or another program reads sensors through it.

---

SpaceDeck is free software under the MIT License. It sends no usage data. The phone page, phone alerts and update check are off until you turn them on.
