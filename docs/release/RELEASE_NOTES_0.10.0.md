# Trigun AeroOS 0.10.0

This release adds a **read-only link to real drones** (ArduPilot and PX4, over MAVLink) and makes the Mission Control **flight buttons and a gamepad fly the built-in simulator**. Real vehicles still cannot be commanded: that waits for the owner's approval of the flight-command safety specification.

## Install or upgrade

1. Download `TrigunAeroOS-<version>-win-x64-setup.exe` and `SHA256SUMS.txt` below.
2. Optional but recommended: check the file in PowerShell with `Get-FileHash <file> -Algorithm SHA256` and compare with `SHA256SUMS.txt`.
3. Run the setup file. It upgrades 0.9.0 in place and keeps your data. Windows asks for administrator rights.
4. **The installer is not code-signed yet**, so Windows SmartScreen shows "Windows protected your PC". Choose **More info → Run anyway**.

No .NET or other software is needed. Windows 10 or 11, 64-bit.

Guides: [user guide](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/USER_GUIDE.md) (see "Connecting a real drone" and "Flying the simulator") · [compatibility](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/COMPATIBILITY.md)

## New in 0.10.0

- **Real drone, read-only.** Flight Operations has two new sources: *Serial / USB telemetry radio (MAVLink)* (COM port and baud, 57600 for most radios) and *UDP network (MAVLink)* (default port 14550, for SITL, companion computers and network radios). Position, altitude, attitude, speed and battery appear live on Mission Control and can be recorded. The app never sends anything on these links; an automated test checks this on the compiled code.
- **Flight controls for the simulator.** Choose *Simulator: controllable vehicle*, then Arm, Takeoff, Land, RTL, Pause and ABORT on Mission Control fly it. ABORT stops and holds; it never cuts motors. Each command is recorded in the audit log. With any other source the buttons are disabled.
- **Gamepad.** An Xbox-compatible (XInput) controller flies the simulator: sticks to fly, Start arm, Back disarm, A take off, B land, Y return home, X pause, LB + RB abort.
- **Fixed:** Mission Control said "No vehicle" while connected; it now shows the mission's vehicle or the connected source (for example "MAVLink system 1"). With no missions, the top bar says so instead of showing an empty list.

## Before your first real-drone test

- **ArduPilot** sends only heartbeats on a telemetry port until its stream rates are set. Set `SR1_POSITION`, `SR1_EXT_STAT`, `SR1_EXTRA1` and `SR1_EXTRA2` (or the `MAV1_…` equivalents on newer firmware) to 2–5 once in your setup tool. PX4 needs nothing.
- Close any other program using the same COM port.
- The first UDP connection makes Windows ask to allow the app through the firewall.
- This is the first version with real-vehicle support and it has been tested with reference MAVLink packets, not yet with real hardware. Please report what you see.

## Tested

Built and tested by CI before publishing: 616 automated tests, including a UI test that drives the real window and flies the simulator from the buttons, plus the installer test on a clean Windows machine with .NET removed.

## Known limits

- Real vehicles are receive-only. Commands wait for the [flight-command safety specification](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/safety/FLIGHT_COMMAND_SAFETY_SPEC.md).
- The MODE and ARMED boxes in the top bar are not filled yet.
- Signed MAVLink frames are read, but their signature is not checked. TCP links and non-MAVLink vehicles (DJI and others) are not supported.
- The app opens as the local administrator without a password (the owner's choice for now).
- The installer and program are **not code-signed** (S-4). App accounts are not a barrier between Windows users of the same PC (S-1), and the database is not encrypted (S-3): use BitLocker.
