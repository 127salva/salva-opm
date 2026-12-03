# Handoff

Everything needed to change Salva OPM with this repository alone. Read `README.md`, then `docs/what-it-does.md` and `docs/architecture.md`.

## State
- Done: the tray panel with three power modes, OMEN Gaming Hub's two Performance safety rules, install, update and uninstall. Checked on the laptop (HP OMEN 16-ap0, board 8E35, BIOS F.13) and in the self-checks.
- One release, "Salva OPM", on the tag `release`. Its file is always the CI build of the tagged commit. No app version in the docs and no changelog; the exe's hidden version (`Setup.Version`, `src/Setup.cs`) stays 3.0.1.
- Never seen on the laptop: listed at the end of `docs/architecture.md`.
- Out of scope on purpose: fan control, the graphics (MUX) switch, keyboard lighting, other laptops.

## Set up
1. Windows 10 1903 or later, x64. Building needs nothing else: `build.cmd` uses Windows' own `csc.exe`.
2. To commit: Git, and the GitHub CLI signed in (`gh auth login`). Commit as `127salva` with the GitHub no-reply address the existing commits use (`git log -1 --format=%ae`).

## Commands
```powershell
.\build.cmd                                       # compile (warnings are errors), self-checks, dist\SalvaOPM-Setup.exe
.\build.cmd selftest                              # self-checks only
& .\dist\SalvaOPM-Setup.exe --selftest | Out-Host # pipe to Out-Host to keep the output and exit code
Start-Process .\dist\SalvaOPM-Setup.exe -ArgumentList --demo   # the tray app against the simulator
```
On the laptop, read-only, as administrator: `& 'C:\Program Files\Salva OPM\SalvaOPM.exe' --read | Out-Host`.

## Rules
- **Firmware safety.** Anything not on the allow-list (`FirmwareRules.IsAllowed`, `src/Firmware.cs`) is refused before it is sent. Never put a fan write on it. A new call needs, in this order: proof on the laptop, the allow-list entry, a typed method in `HpBios`, the simulator's behaviour (`SimFirmware`), a self-check, a row in `docs/what-it-does.md`.
- **Read-back.** The firmware answers `0` even to writes it ignores: power and GPU writes made while running are read back.
- **Lapse.** Host power limits and the profile drop about two minutes after the last write, and any write keeps them alive. After Performance nothing is sent until the limit reads 0/0 (`Engine.StartLapse`, `EndLapse`).
- **One hardware thread.** Every `Engine` call and firmware read runs as a job on `App.Hw`; the tray's thread never calls the engine directly.
- **C# 5 only** (no `$"..."`, `?.`, `nameof`, `=>` members, tuples, pattern matching). Warnings are errors.
- **Files:** CRLF, UTF-8 without BOM. Every source file starts with `// SPDX-License-Identifier: GPL-3.0-or-later` and `// Copyright (C) 2026 127salva`; files with code adapted from Ohman say so.
- **Nothing private** in the repository: no serial numbers, product SKU, PC names, user paths or emails.
- **Docs** short and plain, in English, with no repeated text.

## Where things go
| Change | Place |
|---|---|
| Mode rules | `StateMachine.cs` + `ModeTests` |
| Performance safety rules | `Governor.cs`, `Engine.GovernorStep` + `GovernorTests` |
| Install, update, uninstall | `Setup.cs`, `Ogh.cs`, `docs/what-it-does.md` |
| Tray panel | `Panel.cs`, `App.cs`, `Controls.cs`; retake `docs/images/panel.png` |
| A new warning | `Engine.Fault`, `Hints` in `App.cs`, the table in `docs/troubleshooting.md` |

## How a change goes
1. Change the code and add a self-check in `src/SelfCheck.cs` that fails without the change.
2. `build.cmd`, then try it with `--demo`.
3. When runtime behaviour changed, check it on the laptop: setup → **Update**, do what changed (modes, unplug, sleep), then read `C:\ProgramData\SalvaOPM\log.txt` for that time. Read the log before any uninstall: uninstall deletes it.
4. Push to `main` (no pull requests). CI builds, runs the checks and prints the setup's SHA-256.
5. Release: download the CI artifact (`gh run download <id>`), check its hash against the CI log, then:
   ```powershell
   gh release upload release <path>\SalvaOPM-Setup.exe --clobber
   git tag -f -a release <commit> -m "Salva OPM"
   git push -f origin refs/tags/release
   ```
   Never `git push --tags`.

After a BIOS update the panel warns "New BIOS, not tested yet": check the modes and a Performance lapse in the log before trusting it.
