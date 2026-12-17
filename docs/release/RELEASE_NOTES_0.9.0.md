# Trigun AeroOS 0.9.0

The first installable release of Trigun AeroOS, an offline-first Windows ground control station. It is for **evaluation and testing on the ground**: it does not connect to real vehicles and cannot command one.

## Install

1. Download `TrigunAeroOS-<version>-win-x64-setup.exe` and `SHA256SUMS.txt` below.
2. Optional but recommended: check the file in PowerShell with `Get-FileHash <file> -Algorithm SHA256` and compare with `SHA256SUMS.txt`.
3. Run the setup file. Windows asks for administrator rights.
4. **The installer is not code-signed yet**, so Windows SmartScreen shows "Windows protected your PC". Choose **More info → Run anyway**.
5. Start **Trigun AeroOS** from the Start menu.

No .NET or other software is needed: everything is inside the installer. Windows 10 or 11, 64-bit.

Your data is kept in `C:\ProgramData\TrigunAeroOS`, shared by every Windows user of the PC. Uninstalling keeps it.

Guides: [user guide](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/USER_GUIDE.md) · [deployment guide](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/deployment/DEPLOYMENT_GUIDE.md) · [support diagnostics guide](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/support/SUPPORT_DIAGNOSTICS_GUIDE.md)

## What is in this release

- **Screens** from the owner's design, in dark and light: Mission Control, Mission Planner, Flight Operations, Live Feed, Fleet, Data & Media, Analytics, Geofence and Settings.
- **Telemetry** from the built-in simulator (sample vehicle and fault injection) or recorded `.tsim` replay files. Receive-only, with stale-data markers.
- **Missions:** create, check against vehicle limits and geofences, import and export.
- **Flight recording** that survives crashes and power cuts, flight history, CSV and lossless exports with SHA-256 checksum files, and replay that cannot send anything.
- **GeoJSON map import**, geofences, a test-pattern video source and a diagnostics view.
- **Local storage** in SQLite with integrity checks, automatic backups before database changes, and structured logs.
- **Windows installer** (new in 0.9.0): self-contained, Start menu shortcut, explicit permissions on the shared data folder, in-place upgrades, data kept on uninstall, silent install for administrators.

## Tested

Every release is built and tested by CI before it is published: about 580 automated tests, including a UI test that drives the real window, plus an installer test on a clean Windows machine with .NET removed. That test installs, starts the app, upgrades with data kept, starts with the app's network blocked, rolls back, uninstalls (data kept) and reinstalls.

## Known limits

- No real vehicle or autopilot connection yet (K-1). MAVLink 2 is the chosen direction.
- The Arm, Takeoff, Land, RTL, Pause and Abort controls are disabled (K-2) until the [flight-command safety specification](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/safety/FLIGHT_COMMAND_SAFETY_SPEC.md) is approved.
- The app opens as the local administrator without a password (K-3, the owner's choice for now).
- No basemap imagery (K-4); video is a test pattern only (K-5).
- The installer and program are **not code-signed** until a certificate is provided (S-4).
- App accounts are not a barrier between Windows users of the same PC (S-1), and the database is not encrypted (S-3): use BitLocker.
- No automatic updates. To update, download and run the newer installer.

The full list is in [DEFECTS.md](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/testing/DEFECTS.md) and the [security assessment](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/security/SECURITY_ASSESSMENT.md).
