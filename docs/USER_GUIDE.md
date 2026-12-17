# Trigun AeroOS user guide (0.9.0)

This guide is for operators. Installing, upgrading and administering the PC are in the [deployment guide](deployment/DEPLOYMENT_GUIDE.md); collecting information for a problem report is in the [support diagnostics guide](support/SUPPORT_DIAGNOSTICS_GUIDE.md).

## What this version can and cannot do

- **Can:** receive telemetry from the built-in simulator or a recorded `.tsim` replay file, show it on Mission Control, plan and check missions against vehicle limits and geofences, record flights, export them with checksums, replay them, and show a test-pattern video.
- **Cannot:** connect to a real vehicle or autopilot, or send any command to one. The Arm, Takeoff, Land, RTL, Pause and Abort controls are shown but disabled. They stay disabled until the owner approves the [flight-command safety specification](safety/FLIGHT_COMMAND_SAFETY_SPEC.md) and command support is built and tested.
- **Works offline.** Nothing in the app needs the internet. The release test starts it with all its network access blocked.

## Starting the app

Open **Trigun AeroOS** from the Start menu. The app opens as the local administrator, without a sign-in screen (the owner's choice for this version). Only one copy can run against the shared data at a time; a second start says the app is already running.

The window needs at least 1,100 pixels of width. Use the rail on the left to move between screens; the chevron at its foot collapses it. The theme (dark or light) is in **Settings** and is remembered for each Windows user.

## The screens

| Screen | What it is for |
|---|---|
| **Mission Control** | The live picture: map with the vehicle, mission and geofences, flight instruments, vehicle tiles, messages, and the video panel. *Follow* keeps the map on the vehicle. |
| **Mission Planner** | Create a mission, add waypoints (latitude, longitude, optional altitude and speed), save, and **Check** it against the vehicle's limits and geofences. Import and export missions as `.trigun-mission.json`. Any change withdraws the "ready" result until you check again. |
| **Flight Operations** | Connect a telemetry source (simulator: sample vehicle, simulator: fault injection, or a replay file), and start or stop recording. |
| **Live Feed** | Open the test-pattern video source and see its health. Real cameras are not supported yet. |
| **Fleet** | Add vehicles and enter their documented limits (maximum altitude, speed, and so on). Leave a limit empty if it is not documented: the mission check then says the limit was not checked, rather than guessing. |
| **Data & Media** | Recorded flights: export as CSV or the lossless Trigun format (each export gets a `.sha256` file), verify an export, replay a flight (nothing is sent to any vehicle), and attach media files to a flight. |
| **Analytics** | Summary of a recorded flight: samples, highest altitude, top ground speed, lowest battery. |
| **Geofence** | Draw keep-in and keep-out areas for a mission by typing their corners. Changing a geofence withdraws the mission's "ready" result. |
| **Settings** | Theme, diagnostics (samples received, database size, free disk space, warnings), the audit log, user accounts, and lock. The version is shown here. |

## A first test

1. **Fleet:** add a vehicle, for example "Quad 1".
2. **Flight Operations:** choose *Simulator: sample vehicle* and **Connect**. Mission Control now shows a moving vehicle.
3. **Flight Operations:** **Start recording**, wait a minute, **Stop recording**.
4. **Data & Media:** pick the flight, export it, then **Verify** the export.
5. **Data & Media:** replay the flight and watch it on Mission Control.

## Where your data is

Everything is stored in `C:\ProgramData\TrigunAeroOS`, shared by every Windows user of the PC: the database, flights, exports, maps, media, logs and backups. Uninstalling the app does **not** delete it. Exports are written to `Flights\Exports` inside that folder.

Accounts inside the app record who did what. They do not stop another Windows user of the same PC from opening the data files directly (security finding S-1), so keep the PC's Windows accounts limited to people who may see the data, and turn on BitLocker.

## When something goes wrong

- **Warnings** appear in the status bar and in **Settings → Diagnostics**: a nearly full disk, a recording that failed, dropped samples, or flights that need attention after a crash.
- **After a crash or power cut**, the next start finds the interrupted recording and marks it, keeping every sample that reached the disk.
- **The app will not start:** read the message it shows, then see the [support diagnostics guide](support/SUPPORT_DIAGNOSTICS_GUIDE.md).
