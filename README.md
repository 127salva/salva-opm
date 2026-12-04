# Salva OPM

**Salva OPM** (OMEN Power Manager) is a Windows tray app that replaces OMEN Gaming Hub's performance control on one laptop, the HP OMEN 16-ap0 (board 8E35). It switches between three power modes from its tray panel and talks to the laptop's firmware directly through HP's BIOS WMI interface. The fans stay on the firmware's own curve.

[![CI](https://github.com/127salva/salva-opm/actions/workflows/ci.yml/badge.svg)](https://github.com/127salva/salva-opm/actions/workflows/ci.yml)
[![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)

![The Salva OPM tray panel in Balanced mode](docs/images/panel.png)

> [!WARNING]
> It writes to the laptop's firmware and was built and tested on one laptop only (OMEN 16-ap0xxx, BIOS F.13). On any other model the setup refuses to install and the app refuses to run. It is a personal tool, provided as is with no warranty ([LICENSE](LICENSE)). The firmware's own thermal protections always stay in charge.

## What it does
- **Three modes:** Eco, Balanced and Performance. Performance is HP's "Unleashed" profile (CPU limits 80 W, GPU at maximum power) and needs the charger.
- **Tray only:** a click on the tray diamond opens a small panel: a status circle (an "i" on it when there is something to say, shown on hover), the three modes as cards, and Exit. Choosing a mode keeps it open.
- **Safety rules:** OMEN Gaming Hub's battery-drain and chassis-temperature rules in Performance. On an unexpected error the app hands power back to the firmware and stops writing.
- **Power events:** unplugging switches to Eco, plugging back in to Balanced. Performance never survives a restart.
- **One file:** `SalvaOPM-Setup.exe` installs, updates and uninstalls. Neither the setup nor the app uses the network, and no driver is installed.

Every firmware call and every change to the PC is listed in [docs/what-it-does.md](docs/what-it-does.md).

## How it works
```mermaid
flowchart LR
    P["Tray panel"] --> E["Engine<br/>(one hardware thread)"]
    E --> B["HpBios<br/>allow-list"]
    B --> W["BIOS through WMI"]
    B -.-> S["Simulator<br/>self-checks, --demo"]
```

- **Allow-list:** only the BIOS calls listed in `FirmwareRules` are sent. Fan commands and out-of-range values are refused.
- **Read-back:** the firmware answers `0` even to writes it ignores, so power and GPU writes are read back.
- **The firmware is the fallback:** it drops the app's power limits about two minutes after the last refresh, so after a crash the laptop returns to its own control.
- **One hardware thread:** firmware calls never block the tray.
- **Simulator:** each hardware interface has a simulated twin, used by the self-checks and `--demo`.

Design choices and the firmware's measured behaviour: [docs/architecture.md](docs/architecture.md). Every call and where it comes from: [docs/what-it-does.md](docs/what-it-does.md).

## Tech stack
| Part | Used |
|---|---|
| Language and UI | C# 5, WinForms, .NET Framework 4.8; an owner-drawn tray panel; Plus Jakarta Sans (embedded, SIL OFL) |
| Build | `csc.exe` that ships with Windows; one batch file, no SDK, no NuGet packages |
| Firmware | HP BIOS WMI interface (`root\wmi`, class `hpqBIntM`) through `System.Management` |
| GPU load (battery-drain rule) | NVIDIA `nvml.dll` |
| Start at logon | Task Scheduler task with highest privileges (COM) |
| CI | GitHub Actions on `windows-latest`: build and self-checks |

## Testing
- **Self-checks** (`src/SelfCheck.cs`): one assert-based suite, no framework: the mode rules, the governor, the allow-list for every BIOS type, the engine end to end against the simulator, and 14 simulated days of random load, sleep, unplugging and failing BIOS calls. The build and CI stop on any failure.
- **On the laptop:** what only real hardware can answer (the firmware's behaviour, install and uninstall, sleep, long runs) was checked by hand and read from the app's log. What was never seen on the laptop: [docs/architecture.md](docs/architecture.md#testing).

## Install
1. Download `SalvaOPM-Setup.exe` from the [latest release](https://github.com/127salva/salva-opm/releases/latest).
2. Run it, choose **Install** and approve the administrator prompt.

The exe is not code-signed, so SmartScreen warns about an unknown publisher ("More info", then "Run anyway").

The setup **removes OMEN Gaming Hub**. Run it again to update or uninstall. Uninstall puts the firmware back and removes the app. It does not reinstall OMEN Gaming Hub (get it from the Microsoft Store). The full list of steps is in [docs/what-it-does.md](docs/what-it-does.md); warnings and recovery in [docs/troubleshooting.md](docs/troubleshooting.md).

## Build and run without hardware
Requirements: Windows 11, or Windows 10 1903 or later, x64. Nothing to install.

```bat
build.cmd
dist\SalvaOPM-Setup.exe --demo
```

| Command | Result |
|---|---|
| `build.cmd` | compiles with warnings as errors, runs the self-checks, builds `dist\SalvaOPM-Setup.exe` |
| `build.cmd selftest` | compiles and runs only the self-checks |
| `build.cmd app` | builds only the setup exe |
| `SalvaOPM-Setup.exe --demo` | the whole app (its tray panel) against the simulator; no administrator rights, no Windows setting changed |

Other switches: `--selftest`, `--check` (prerequisites), `--read` and `--dry-run [minutes]` (read-only, administrator).

To change, test or release it: [docs/handoff.md](docs/handoff.md).

## Repository layout
```
src/           the app, setup and self-checks (C# 5, WinForms)
res/           app icon, the modes' icons, manifest
third_party/   the font (OFL), the icon licence (MIT)
docs/          what it does, architecture and testing, troubleshooting;
               handoff.md: how to change, test and release it
.github/       CI workflow
build.cmd      the build
```

## Credits and license
- The logic for the power presets, the heartbeat and OMEN Gaming Hub handling follows [Ohman](https://github.com/P4R1H/Ohman) (GPL-3.0-or-later); files with adapted code say so in their header.
- Font: [Plus Jakarta Sans](https://github.com/tokotype/PlusJakartaSans) (SIL Open Font License 1.1, [third_party/README.md](third_party/README.md)).
- The scale and bolt icons are adapted from [Phosphor Icons](https://phosphoricons.com) (MIT); the leaf was drawn for this app.
- The firmware interface was cross-checked against the Linux kernel's `hp-wmi` driver.

Copyright (C) 2026 127salva. Licensed under [GPL-3.0-or-later](LICENSE). HP and OMEN are trademarks of HP Inc.; this project is not affiliated with or endorsed by HP.
