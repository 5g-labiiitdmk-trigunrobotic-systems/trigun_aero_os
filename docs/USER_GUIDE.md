# Trigun AeroOS user guide (0.9.0 and later)

This guide is for operators. Installing, upgrading and administering the PC are in the [deployment guide](deployment/DEPLOYMENT_GUIDE.md); collecting information for a problem report is in the [support diagnostics guide](support/SUPPORT_DIAGNOSTICS_GUIDE.md).

## What this version can and cannot do

- **Can:** watch a real drone running ArduPilot or PX4 over a USB/serial telemetry radio or UDP (MAVLink, read-only), receive telemetry from the built-in simulator or a recorded `.tsim` replay file, show it on Mission Control, fly the built-in simulator with the flight buttons or a gamepad, plan and check missions against vehicle limits and geofences, record flights, export them with checksums, replay them, and show a test-pattern video.
- **Cannot:** send any command to a real vehicle. The Arm, Takeoff, Land, RTL, Pause and Abort buttons and the gamepad work only with *Simulator: controllable vehicle*. With a real drone they are disabled until the owner approves the [flight-command safety specification](safety/FLIGHT_COMMAND_SAFETY_SPEC.md) and command support is built and tested.
- **Works offline.** Only the Street map uses the internet, to fetch map pictures for places you have not viewed before; places already viewed stay available offline. Everything else needs no internet, and the release test starts the app with all its network access blocked.

## Starting the app

Open **Trigun AeroOS** from the Start menu. The app opens as the local administrator, without a sign-in screen (the owner's choice for this version). Only one copy can run against the shared data at a time; a second start says the app is already running.

The window needs at least 1,100 pixels of width. Use the rail on the left to move between screens; the chevron at its foot collapses it. The theme (dark or light) is in **Settings** and is remembered for each Windows user.

## The screens

| Screen | What it is for |
|---|---|
| **Mission Control** | The live picture: map with the vehicle, mission and geofences, flight instruments, vehicle tiles, messages, and the video panel. *Follow* keeps the map on the vehicle. |
| **Mission Planner** | Create a mission, add waypoints (latitude, longitude, optional altitude and speed), save, and **Check** it against the vehicle's limits and geofences. Import and export missions as `.trigun-mission.json`. Any change withdraws the "ready" result until you check again. |
| **Flight Operations** | Connect a telemetry source (a real drone over a serial/USB radio or UDP, one of the simulators, or a replay file), and start or stop recording. |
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

## Connecting a real drone (read-only)

The app only listens: it cannot change anything on the drone.

**Telemetry radio or USB cable**

1. Plug in the radio (for example a SiK 433/915 MHz radio) or the flight controller's USB cable and wait for Windows to install the driver.
2. **Flight Operations:** choose *Serial / USB telemetry radio (MAVLink)*, pick the COM port (**Refresh** if it is missing) and the baud rate: 57600 for most radios, 115200 for a USB cable.
3. **Connect.** Mission Control shows the vehicle as "MAVLink system 1" (or its system id) with position, altitude, attitude and battery.

Close Mission Planner, QGroundControl or any other program using the same COM port first: a port can be open in only one program.

**UDP (SITL, companion computer, Wi-Fi or network radio)**

1. Send the drone's MAVLink to this PC's address on UDP port 14550 (or another port of 1024 or more).
2. **Flight Operations:** choose *UDP network (MAVLink)*, enter the port, **Connect**. Allow the app through Windows Firewall when asked.

**Only a heartbeat, no position (ArduPilot).** ArduPilot sends data on a telemetry port only after its stream rates are set. Because this app does not transmit, set them once in your setup tool: for the port the radio is on, set `SR1_POSITION`, `SR1_EXT_STAT`, `SR1_EXTRA1` and `SR1_EXTRA2` to 2–5 (Hz). Use `SR2_…` for the second telemetry port; on newer ArduPilot firmware the same settings are named `MAV1_…`/`MAV2_…`. PX4 needs nothing.

## Flying the simulator

1. **Flight Operations:** choose *Simulator: controllable vehicle* and **Connect**.
2. **Mission Control:** the flight-control strip now works. **Arm**, then **Takeoff** (climbs to 10 m and holds). **Land**, **RTL** (climbs to 15 m, flies home, lands), **Pause** (holds) and **ABORT** (stops at once and holds) do what they say. Every command is recorded in the audit log.
3. **Gamepad (Xbox-compatible):**

| Control | Does |
|---|---|
| Start / Back | Arm / disarm |
| A / B | Take off / land |
| Y / X | Return home / pause |
| LB + RB together | Abort (stop and hold) |
| Left stick | Up/down: climb or descend. Left/right: turn |
| Right stick | Fly forward, back, left and right |

Moving a stick while flying switches the simulator to gamepad flight; letting go holds position. The strip's header shows the simulator's mode, height and whether a gamepad is connected. Some generic USB gamepads that are not Xbox-compatible (XInput) are not detected.

## The map

Mission Control and Mission Planner have **Plain / Street** at the top left of the map.

- **Street** shows the OpenStreetMap street map under the route, fences and track. The first time you view a place it needs the internet; the pictures are then kept in `C:\ProgramData\TrigunAeroOS\Maps\TileCache` and shown offline. **Before going to a field without internet, open the area once at home and zoom in to the levels you will use.**
- **Plain** is the dark ground with a grid and needs nothing.
- **Satellite** is not available yet: it needs an account and key with an imagery provider.
- **Clear path** (Mission Control toolbar) removes the flown trail from the map. Recorded flights are not affected.
- The credit "© OpenStreetMap contributors" at the bottom right is required by OpenStreetMap; click it to open their copyright page.

To stop the app from contacting any map server, an administrator sets `"MapTiles": { "Enabled": false }` in `appsettings.json` (see the deployment guide).

## Where your data is

Everything is stored in `C:\ProgramData\TrigunAeroOS`, shared by every Windows user of the PC: the database, flights, exports, maps, media, logs and backups. Uninstalling the app does **not** delete it. Exports are written to `Flights\Exports` inside that folder.

Accounts inside the app record who did what. They do not stop another Windows user of the same PC from opening the data files directly (security finding S-1), so keep the PC's Windows accounts limited to people who may see the data, and turn on BitLocker.

## When something goes wrong

- **Warnings** appear in the status bar and in **Settings → Diagnostics**: a nearly full disk, a recording that failed, dropped samples, or flights that need attention after a crash.
- **After a crash or power cut**, the next start finds the interrupted recording and marks it, keeping every sample that reached the disk.
- **The app will not start:** read the message it shows, then see the [support diagnostics guide](support/SUPPORT_DIAGNOSTICS_GUIDE.md).
