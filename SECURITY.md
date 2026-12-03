# Security

No support and no promise of a fix. To report something that could harm a machine, use **Security → Report a vulnerability** on this repository, not a public issue.

## How the app limits harm
- It runs elevated (a logon task with highest privileges) because HP's BIOS interface requires it.
- It sends only the BIOS calls on the allow-list in `src/Firmware.cs`, with range-checked values and nothing about the fans. A self-check proves nothing else passes.
- It refuses to install or run on anything but an OMEN 16-ap0 with board `8E35`.
- Its settings folder `C:\ProgramData\SalvaOPM` is writable by administrators and SYSTEM only.
- No network, no telemetry, no secrets.
- On an unexpected error in the firmware work, power goes back to the firmware and nothing more is written until a restart.

## Known limits
- Not code-signed: SmartScreen warns.
- Run from Downloads, the setup loads .NET before it can restrict DLL loading: keep that folder free of files you do not trust.
- Checked on BIOS `F.13` only.
- Uninstall does not bring OMEN Gaming Hub back (get it from the Microsoft Store).
