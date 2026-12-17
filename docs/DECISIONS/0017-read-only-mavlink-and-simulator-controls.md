# ADR-0017: Read-only MAVLink link to real drones, and flight controls for the simulator only

- **Status:** Proposed
- **Date:** 2026-12-17
- **Evidence labels:** Documented / Observed / Proposed / Assumption / Unknown (blueprint section 2)

## Context

The owner asked how to connect an actual drone and then to "do the next step" (2026-12-17). The offer he accepted: a **receive-only MAVLink 2 link** over a USB/serial telemetry radio and over UDP, for ArduPilot and PX4, showing position, battery and attitude live, with no command code for real vehicles. He also asked to use the Mission Control buttons "to control the simulator drone through controller" and chose **"Buttons plus a gamepad"**: Arm, Takeoff, Land, RTL, Pause and Abort, and an Xbox-compatible gamepad, fly the built-in simulator. Real drones stay read-only until he approves the flight-command safety specification (ADR-0015).

He also reported a bug: while connected, Mission Control's breadcrumb and flight-control header said "No vehicle", and the mission list at the top right was empty.

Facts:

- MAVLink 2 framing, CRC (X.25 with a per-message CRC_EXTRA) and the five messages used here are public. (Documented, mavlink.io) Every test vector in this change was produced by pymavlink, not written by hand. (Observed)
- ArduPilot Copter sends only heartbeats on a telemetry port until its stream rates (`SRn_*` parameters, or `MAVn_*` on newer firmware) are set or requested by a ground station. PX4 streams by default. (Documented, ArduPilot and PX4 docs)
- `System.IO.Ports` is the .NET Foundation's serial-port package, MIT licence. (Documented)

## Decision

1. **Receive-only links (Proposed).** New transports `SerialPortTransport` (COM port, 8N1, baud from a fixed list, default 57,600) and `UdpListenTransport` (bind address from settings, default `0.0.0.0`, port 1024–65535, default 14550). They only read. Architecture tests check on the compiled code that neither calls any write or send method, and the transport interface still has only `OpenAsync` and `ReadAsync`.
2. **MAVLink decoder (Proposed).** `mavlink/2` decodes MAVLink 1 and 2 frames (signed v2 frames are read, the signature is not checked): HEARTBEAT, SYS_STATUS (voltage, remaining), ATTITUDE (roll, pitch), GLOBAL_POSITION_INT (position, MSL and relative altitude, ground speed, heading) and VFR_HUD (ground speed). Corrupt bytes and unknown messages are skipped and counted. It follows the first autopilot heartbeat's system id (component 1, not a GCS, autopilot not INVALID) and ignores other systems. Sequence-gap checks are off for MAVLink because a link carries several components with independent counters.
3. **ArduPilot stream rates are the user's step (Proposed).** Because the link is receive-only, the app does not request streams or send a GCS heartbeat. The user guide tells the user to set the stream rates once in their autopilot setup tool. Letting the app send stream-rate requests and a heartbeat (not flight commands) is an owner decision, because it is transmission.
4. **Flight controls for the simulator only (Proposed; owner's choice of 2026-12-17).** A new scenario `Controllable` gives a simulated multicopter that obeys Arm, Disarm, Takeoff, Land, RTL, Pause and Abort, and gamepad sticks. Abort stops and holds; it never cuts motors (the safety specification's recommended Abort). `SimulatorControlService` accepts a command only while the live link is that simulator, requires the "connect telemetry sources" permission, and writes an audit event (`simulator.command`) for each one. With any other link the buttons are disabled and the service refuses. Architecture tests check that the simulator-control types hold no transport, channel factory, serial port or socket.
5. **Gamepad through XInput (Proposed).** Windows' built-in `xinput1_4.dll` is read with `XInputGetState` only (no vibration, no new package), 20 times a second, and only while the controllable simulator is connected. Mapping: left stick climb/descend and yaw, right stick forward/back and left/right; Start arm, Back disarm, A take off, B land, Y return home, X pause, LB+RB abort. Controllers that are not XInput (some generic USB pads) are not seen.
6. **"No vehicle" fix.** The breadcrumb and strip title use the mission's vehicle when the mission names one, otherwise what is connected ("MAVLink system 1", "Simulator", "Replay"). With no missions, the toolbar says "No missions yet · create one in Mission Planner" instead of an empty list.
7. **Recording.** Flights recorded from a serial or UDP link are marked `Live`.

## Consequences

- An operator can watch a real ArduPilot or PX4 vehicle (or SITL over UDP) live and record it, with no way for the app to change anything on the vehicle.
- The flight-control strip now works, against the simulator only, so operators can rehearse the controls. The safety specification still gates any real-vehicle command.
- Windows asks to allow the app through the firewall the first time a UDP link opens.
- Provisional defaults (labelled): baud list and 57,600 default; UDP 14550 and bind `0.0.0.0`; simulator take-off height 10 m, return height 15 m, 120 m ceiling, 20-minute battery, 15-second auto-disarm; stick dead zone 0.15.

## Owner decisions needed

1. Confirm this ADR, including the provisional defaults.
2. May the app send MAVLink stream-rate requests and a GCS heartbeat (not flight commands), so ArduPilot streams without manual setup?
3. Should the UDP link listen only on this PC (`127.0.0.1`, for SITL) by default instead of on every network?
