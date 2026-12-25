# Helping with SpaceDeck

**What helps most: how it runs on your PC.** SpaceDeck is developed and tested on one PC.
[Open an issue](https://github.com/SpaceisbigSoft/SpaceDeck/issues/new/choose) when a sensor is wrong, missing or oddly
named, and attach the hardware report (Settings → Troubleshooting → Save hardware report…; classic look: Diagnostics).
"Everything is right" with a report is useful too.

**Ideas:** open an issue before writing code. One person decides what goes in, and not every good idea will.

**Code:** AI writes SpaceDeck's code, and yours is welcome however you wrote it. You answer for what you send, and say
what you tried it on.

- Keep a pull request to one thing, with a test for changed behavior. How to build and test is in the
  [README](README.md#build-from-source); Windows is needed for the app's tests.
- **SpaceDeck only reads.** Nothing in the app or the collector may write to fans, pumps or any other hardware, and only the
  FanControl plugin opens Lian Li devices. The one exception is "Restart cooler USB", which a person has to press.
- Updating must not change anybody's look, dashboards or settings by itself. An app and a collector of different versions must
  keep working together: messages are only added to ([protocol](docs/PROTOCOL.md)).
- Texts in plain words. No telemetry, and nothing that uses the network unless the user turned it on.
- LibreHardwareMonitor is only updated by the steps in [docs/LHM-UPDATE.md](docs/LHM-UPDATE.md).

**The FanControl plugin** has its own repository,
[SpaceDeck.FanControl.LianLi](https://github.com/SpaceisbigSoft/SpaceDeck.FanControl.LianLi). Faults that the original plugin has
too are best reported to [its author](https://github.com/lewisgibson/FanControl.LianLi).

**Security problems:** see [SECURITY.md](SECURITY.md). By contributing you agree that your work is under the
[MIT License](LICENSE).
