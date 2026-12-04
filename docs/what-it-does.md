# What Salva OPM does

Everything it touches on the HP OMEN 16-ap0 with board 8E35. It switches power modes and nothing else: no readings, no fan control. Neither the setup nor the app uses the network.

## The tray panel
A left or right click on the tray diamond opens a small panel; another click on the icon, a click elsewhere or Esc closes it. Only the left button acts in the panel.
- **Status circle:** green when all is well. When there is something to say it turns amber (red for the fail safe) with an "i", and the message shows on hover.
- **Eco, Balanced, Performance** as cards. Choosing one keeps the panel open. "Eco (auto)" when the app chose Eco itself; Performance is dimmed without a strong enough charger.
- **Exit Salva OPM.** Exit, sign-out and shutdown leave the laptop on Balanced.

## The modes
| | Eco | Balanced | Performance (needs the charger) |
|---|---|---|---|
| BIOS thermal profile | `0x30` | `0x30` | `0x04` (OGH's Unleashed) |
| CPU power | firmware default | firmware default | PL1/PL2 80 W, concurrent TDP 82 W |
| GPU preset [cTGP, PPAB, dState, temp target] | Base `0,0,1,75` | Boost `0,1,1,87` | Max `1,1,1,87` |
| Fans | the firmware's own curve | the firmware's own curve | the firmware's own curve |
| Windows power mode | Best power efficiency | Balanced | Best performance |

**Power rules:**
- Unplugging, or a charger below the laptop's requirement, gives Eco (auto). Plugging back in gives Balanced; a manually chosen Eco stays.
- A restart never comes back in Performance.
- After sleep everything is applied again.
- After Performance nothing is sent for about two minutes, so its power limit lapses (any write would keep it alive). Eco or Balanced chosen meanwhile changes the Windows power mode at once and reaches the firmware afterwards; Performance is sent at once.

**Safety in Performance (OMEN Gaming Hub's own rules):**
- **Battery drain:** below 60 % on the charger with the GPU busy (load over 30 %, or unknown), PL1/PL2 drop 1 W per 5 s, down to 45 W.
- **Chassis 54 °C:** GPU target 75 with PPAB off, PL1/PL2 down 5 W per 30 s; Max comes back at 49 °C. A failed chassis read counts as hot.
- The limit climbs back only while the firmware's throttling flag is off (a failed read counts as throttling).
- **Fail safe:** on an unexpected error the app leaves Performance, puts profile `0x30` back and writes nothing more until it restarts (the status circle turns red, the cards dim).

The firmware's fan curve, throttling and thermal shutdown are always in charge. In Performance gaming the CPU can sit near 95–98 °C.

## Every BIOS call
Through Windows' own WMI channel `root\wmi hpqBIntM` (no HP driver needed). Packet = `"SECU"` + command + type + size + data. Anything not in this table is refused in code before it is sent.

| Command | Type | Dir | Used for | Source |
|---|---|---|---|---|
| 0x20008 | 26 | write | thermal profile `FF, 0x30 or 0x04, 01, 00` (byte 2 = 1: the firmware drives the fans); re-sent every 45 s | decoded, Ohman, Linux |
| 0x20008 | 33 / 34 | read / write | GPU record (cTGP, PPAB, dState, target 75..87) | decoded, Ohman, measured |
| 0x20008 | 35 | read | chassis sensor, for the 54 °C rule | decoded |
| 0x20008 | 41 | write | PL1/PL2 45..80 W, or concurrent TDP 20..82 W | decoded, measured |
| 0x20008 | 42 | read | read-back of power writes; checks that an old limit has lapsed | decoded, measured |
| 0x20008 | 53 | read | thermal-throttling flag | decoded |
| 1 | 15 | read | charger status | decoded, measured |

**Decoded:** read statically from OMEN Gaming Hub's .NET assemblies and its platform data for this board (nothing was run). **Ohman, Linux:** [Ohman](https://github.com/P4R1H/Ohman) and the Linux kernel's `hp-wmi` driver, which lists board 8E35. **Measured:** tried on this laptop (BIOS F.13) with read-backs, then through the app's log.

- Fan calls (types 16, 39, 45, 46) are known but refused.
- The firmware answers `0` even to writes it ignores, so power and GPU writes are read back. Out-of-range values throw instead of being clamped.
- On another laptop the setup refuses to install and the app closes before any firmware call. A BIOS other than `F.13` shows a warning.

## Other changes to the PC
| What | Where |
|---|---|
| Program | `C:\Program Files\Salva OPM\SalvaOPM.exe` |
| Logon task | `SalvaOPM` (your logon, highest privileges, normal priority) |
| Start-menu shortcut, Apps entry | `Salva OPM` |
| Settings and log | `C:\ProgramData\SalvaOPM` (administrators and SYSTEM only): `state.txt`, `log.txt` (256 KB, one older copy) |
| Windows power mode | set with each mode |
| OMEN Gaming Hub | **removed at install:** its Store app, tasks, helper folders and running helpers; service `HPOmenCap` stopped and disabled. Its background is ended if it ever returns. |

No service of its own, no telemetry, no auto-update.

## Uninstall
Run the setup again → **Uninstall**, or Settings > Apps > Salva OPM.
- Puts the firmware back: profile `0x30`, the concurrent TDP baseline, the GPU record read at first start.
- Gives `HPOmenCap` back the start mode it had before the first install; HP's software may then reinstall OMEN Gaming Hub.
- Sets the Windows power mode back to Balanced and removes the program, task, shortcut, Apps entry and settings.
- Does not reinstall OMEN Gaming Hub (get it from the Microsoft Store).

## Differences from OMEN Gaming Hub and Ohman
- Performance uses OGH's Unleashed byte `0x04` + 80 W; Ohman would send `0x31` without CPU limits.
- Not included: fan control, graphics (MUX) switch, keyboard lighting, benchmark, power-gain slider.
