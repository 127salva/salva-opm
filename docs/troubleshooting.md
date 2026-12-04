# Troubleshooting

Log: `C:\ProgramData\SalvaOPM\log.txt` (the previous one is `log.txt.old`).

## The warning on the status circle
When something is wrong the circle in the panel is amber (red for the fail safe) with an "i". Put the mouse on it to see the warning and what to do.

| Message | Meaning | What to do |
|---|---|---|
| `Performance needs the charger` | On battery, or the charger is below the laptop's requirement. | Use the original charger, or one strong enough for this laptop. |
| `Eco not applied yet` (or Balanced, Performance) | A BIOS call failed, often right after waking. | The laptop didn't answer; it tries again within a minute. If this stays, restart the PC. |
| `Performance didn't start` | The power data could not be read, a power write failed, or it did not read back (log: `Performance did not start:`). | Back to Balanced. Try Performance again. If it keeps happening, close other tuning apps. |
| `Couldn't check the power` | In Performance, the heartbeat could not read the power data. | Performance keeps running. If it stays, restart the PC. |
| `Another app took over` | Something else keeps overwriting Performance's limits. | Back to Balanced. Close other tuning apps. If OMEN Gaming Hub came back, run the setup → Update. |
| `GPU setting not accepted` | The GPU record read back differently. | Switch mode once. |
| `New BIOS, not tested yet` (or `Unknown BIOS, not tested yet`) | A BIOS other than F.13 (log line `identity:`). | Salva OPM was tested on BIOS F.13 only. If a mode misbehaves, choose Balanced or uninstall. |
| `Stopped after an error` (red) | The fail safe (log: `STOPPED`). | The laptop's own settings are in charge. Exit from the panel, then open Salva OPM again from the Start menu. |

## Common questions
**A mode chosen right after Performance (or an update) takes about two minutes.** Expected: the old power limit must lapse first, and any write would keep it alive. The Windows power mode changes at once.

**The fans are loud, or the CPU runs near 95 °C in Performance.** The firmware's own fan curve decides. Balanced or Eco runs cooler.

**No tray diamond.** Look under the hidden-icons arrow. Still none: start Salva OPM from the Start menu, or run the setup → Update.

**Salva OPM closed after a sign-out or shutdown you cancelled.** Windows had already closed it. Start it again from the Start menu.

**OMEN Gaming Hub came back.** Run the setup → Update to remove it again.

**Keyboard lighting cannot be changed.** OMEN Gaming Hub controlled it. The keyboard keeps its last setting.

**It says it only runs on the OMEN 16-ap0 and closes.** The model or board did not match, or could not be read. Nothing was written.

## Recovery
- **Any doubt about power or heat:** choose Balanced, or run the setup → **Uninstall**. A power limit left by Performance lapses within about two minutes; the fans are always the firmware's.
- **The app will not start or uninstall:** restart Windows, then delete the task `SalvaOPM` in Task Scheduler and the folders `C:\Program Files\Salva OPM` and `C:\ProgramData\SalvaOPM`. Removing it by hand leaves the GPU setting as the app last wrote it; install and uninstall again to put it back.
- **Read values without changing anything** (PowerShell as administrator): `& 'C:\Program Files\Salva OPM\SalvaOPM.exe' --read | Out-Host`
