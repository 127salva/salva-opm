# Architecture

One Windows process, one thread for all hardware work, and the tray panel as its only UI. One exe is the installer, the app and its diagnostic tools.

## Modules (`src/`)
```
Program.cs       entry point, command switches, Logger, --check, --read, --dry-run
App.cs           the running app: tray icon, 5 s timer, power events, warnings, HardwareThread, identity check
Panel.cs         TrayPanel: header and status circle, mode cards, Exit
Controls.cs      theme and fonts, the icons, the setup's buttons
Setup.cs         install, update, uninstall and the setup window
Ogh.cs           Task Scheduler (COM), OMEN Gaming Hub removal

Engine.cs        applies modes; lapse, heartbeat, governor
StateMachine.cs  which mode is in effect (pure)
Governor.cs      Performance safety rules (pure)

Firmware.cs      FirmwareRules (allow-list), HpBios (typed, range-checked calls), WmiFirmware (transport)
SimFirmware.cs   simulated firmware for the self-checks and --demo
Sensors.cs       the GPU load through NVML
PowerWatcher.cs  AC/battery state, charger check, Windows power mode
Settings.cs      state.txt: load with validation, atomic save
SelfCheck.cs     the self-checks
```
The Engine never touches WMI or Windows directly: firmware, GPU load, power source and power mode are interfaces, each with a simulated twin.

## Threads and timing
Every `Engine` call and firmware read runs as a job on one background thread (`HardwareThread`), inside `lock (engine)`. The tray's thread only posts jobs and reads the engine with `Monitor.TryEnter`, so it never waits for WMI; fast clicks collapse into the last one.

| Every | Work |
|---|---|
| 5 s | in Performance: GPU load and a governor step; end of a lapse checked |
| 45 s | heartbeat: re-send the profile (and Performance power); end OGH's background if it returned; retry a failed apply |

## How the firmware behaves (measured on the laptop)
- **Host state lapses.** Host power limits and the profile drop about two minutes after the last refresh (still set at 106 s, gone at 117 s; the app saw 125–133 s). After a crash the laptop returns to its own settings by itself.
- **Writes keep it alive.** A write during the lapse kept the 55 W limit alive for minutes, so after Performance the app sends nothing until the limit reads 0/0 (at least 125 s, at most 180 s). A limit found at start-up lapses the same way (only the session's first profile write is still sent, once).
- **What does not lapse:** the GPU record and concurrent TDP. Exit, start-up and uninstall put them back.
- **Profile rules:** concurrent TDP is taken only under profile `0x04`; byte 2 = 1 handed the fans to the firmware within 5 s.
- **TDP reset:** about a second after a GPU write the firmware sets concurrent TDP to 45, so Performance checks its power again.
- **The heartbeat holds Performance:** 80 W held for 57 minutes of gaming, fans on the firmware's curve.
- **Modern Standby** sends the app no resume event: a gap of over 30 s between 5 s ticks counts as a wake-up.

## Key design decisions
- **The fans are the firmware's.** No fan call is on the allow-list, and every profile write sets byte 2 = 1.
- **Allow-list at the transport.** `FirmwareRules.IsAllowed` names every (command, type, input size, output size); both transports enforce it.
- **Read-back, not return codes.** The firmware answers `0` to writes it ignores.
- **Fail safe.** An unexpected error in the firmware work puts profile `0x30` back and stops all writes until a restart. An error on the tray's thread is only logged (`panel error:`).
- **Fail closed on identity.** Nothing reaches the firmware before the laptop is identified as a 16-ap0 with board `8E35` (`App.MayWrite`). The setup checks before the administrator prompt.
- **Exit when Windows asks.** Sign-out and shutdown run the exit writes on `SessionEnding`; `SessionEnded` comes too late. A forced sign-out is the crash path, repaired at the next start.
- **One copy per PC** (`Global\SalvaOPM`), so two Windows sessions never write at once.
- **Saved mode is never Performance.**
- **No driver.** Windows' own WMI channel for the BIOS, NVIDIA's own `nvml.dll` for the GPU load.
- **A logon task with highest privileges**, because the BIOS interface needs administrator rights and a task avoids a prompt at every logon.

## State on disk
`C:\ProgramData\SalvaOPM\state.txt` (key=value): saved mode, the concurrent-TDP baseline, the GPU record read before the first write, the HP service's start mode before the first install. Beside it: `log.txt` (256 KB, one rotation to `log.txt.old`), `running.flag` while the app runs (left behind by a crash), `setup-result.txt` (the last setup's message). The setup and the app refuse to run when the folder cannot be made administrators-only.

## Testing
One assert-based suite in `src/SelfCheck.cs`, no framework. `build.cmd` and CI stop on any failure.
```powershell
.\build.cmd selftest
& .\dist\SalvaOPM-Setup.exe --selftest | Out-Host
```
- **Rules:** every plug / unplug / boot / resume row, the governor (3000 random steps stay in range), charger and drain detection, which laptop may be written to.
- **Firmware:** the allow-list for every type 0–255 (no fan call passes), value ranges, the simulator's lapse.
- **Engine end to end** against the simulator: apply order, read-back, lapse, heartbeat, exit, uninstall restore, fail safe.
- **Panel:** its states, the left-button rule, sizes at 100 % and 125 %, the hardware thread.
- **Endurance:** 14 simulated days of random load, sleep, unplugging and 1 % failing BIOS calls, checking the safety limits every 5 s. Fixed seed.

A scenario test builds a `Rig` (simulated firmware, sensors and settings folder), drives the Engine with `RunFor`, and asserts on the simulator's state and call log.

The self-checks cannot cover the real firmware, install and uninstall, sleep, or hours of real running: those were checked by hand on the laptop and read from the app's log. Never seen on the laptop: the battery-drain and chassis rules triggering, a failing BIOS call, another laptop, two users signed in, another BIOS version, a sign-out with the tray app, going back to work after a cancelled sign-out, the tray icon after a fresh logon.
