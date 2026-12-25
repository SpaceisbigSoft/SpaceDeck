# Security policy

## Reporting a vulnerability

Please report security problems privately: on this repository's **Security** tab, choose
**Report a vulnerability** (GitHub Security Advisories). Don't open a public issue for them.

Say what is affected, how to reproduce it and what an attacker could do with it. You'll get an answer as soon as
possible; fixes ship in a new release, and the advisory is published once the release is out.

## Supported versions

Only the latest release gets security fixes. Update first (Settings → About and updates; classic look: About → Updates) and check the problem is still there.

## What the service lets other programs do

Any program of the user signed in at the PC's own screen, and any program run as administrator, may ask the collector to
change its settings, reset lowest and highest readings, send pictures to a cooler's screen and restart the cooler's USB
connection. Windows can't tell SpaceDeck's app from another program of the same user, so this is not a finding by itself. The
limits hold whoever asks: the collector never sets fan or pump speeds, and it restarts a cooler only when that has stopped
answering and the pump runs on its own. Other signed-in users can only read sensor values.

## Scope

- The collector service (`SpaceDeckCollector`). It runs as **LocalSystem** and serves named pipes to local users and
  FanControl plugins, so anything that lets another user or process misuse it matters most.
- `spacedeck-cli`
- The SpaceDeck app, including its network dashboard
- The installer (MSI) and the update check / download. The files aren't code-signed yet; the download is checked against
  the release's `SHA256SUMS.txt`.
- SpaceDeck's FanControl plugin, the fork
  [SpaceisbigSoft/SpaceDeck.FanControl.LianLi](https://github.com/SpaceisbigSoft/SpaceDeck.FanControl.LianLi)
  (branch `spacedeck`)

Problems in LibreHardwareMonitor, PawnIO, FanControl or the upstream Lian Li plugin belong to those projects; if one
affects SpaceDeck, a report here is still welcome.
