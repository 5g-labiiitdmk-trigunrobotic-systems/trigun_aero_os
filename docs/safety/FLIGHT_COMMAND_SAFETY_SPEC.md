# Flight-command safety specification (MAVLink)

- **Status:** Draft for owner approval. **No flight-command code is written until this document is approved** (owner's condition of 2026-12-10).
- **Date:** 2026-12-16
- **Scope decided by the owner:** "all type of autopilots" (2026-12-16). Read as every autopilot that speaks MAVLink 2: ArduPilot and PX4 first, others that follow the common MAVLink command set after testing.
- **Evidence labels** (blueprint section 2): **Documented** = stated in MAVLink, ArduPilot or PX4 documentation; **Proposed** = this project's design; **Unknown** = must be confirmed before the feature can be accepted.

## 1. Purpose

The Mission Control screen has Takeoff, Land, Pause, Abort, Return to Launch (RTL), Arm/Disarm and flight-mode controls. Today they are drawn but disabled, and an architecture test stops any code from sending to a vehicle. This document sets out what each control will send, when the application must refuse to send it, how the user confirms it, and how the result is reported and recorded. It covers only those controls. Uploading a mission, parameter changes, firmware updates, manual (joystick) control and offboard or guided position control are out of scope.

A ground station command is a request. The autopilot decides whether it is safe to act on it (its own pre-arm checks, failsafes and geofence). This application must never try to override those checks.

## 2. Which autopilots

| Autopilot | How it is recognised | Status |
|---|---|---|
| ArduPilot (Copter, Plane, Rover, Sub) | `HEARTBEAT.autopilot = MAV_AUTOPILOT_ARDUPILOTMEGA` (3) | First target. Copter first, then Plane. **Documented** |
| PX4 | `HEARTBEAT.autopilot = MAV_AUTOPILOT_PX4` (12) | First target, multicopter first. **Documented** |
| Other MAVLink autopilots | Any other `HEARTBEAT.autopilot` value | Telemetry only until each one passes the acceptance tests in section 10. Controls stay disabled. **Proposed** |
| Non-MAVLink systems (DJI, Parrot, Betaflight/iNav over MSP) | — | Out of scope. Each needs its own SDK and its own safety review. **Proposed** |

The vehicle type (`HEARTBEAT.type`, such as quadrotor or fixed wing) decides which controls are offered. For example, a fixed-wing aircraft has no "Takeoff" in place with a hover. Any type not listed as tested keeps the controls disabled.

## 3. Link and identity

1. **MAVLink 2 only** for commands. A MAVLink 1 link is telemetry only. **Proposed**
2. **Target identity:** commands go to the system ID seen in the vehicle's heartbeat, component `MAV_COMP_ID_AUTOPILOT1` (1). The user must link that system ID to a Fleet vehicle profile first. If a second system ID appears on the same link, all controls are disabled until the user picks one. **Proposed**
3. **This station's identity:** system ID 255 by default, configurable, and unique on the link. **Documented** (convention)
4. **Message signing:** both ArduPilot and PX4 support MAVLink 2 message signing with a shared 32-byte key, set with `SETUP_SIGNING` (256). The key cannot be changed while the vehicle is armed. **Documented.** Proposed rule: signing is **on by default** for every vehicle that supports it. The key is stored with Windows DPAPI, never in the database, logs or exports. Sending commands on an unsigned link needs an administrator's explicit, audited override per vehicle. **Unknown:** whether the owner's radios and vehicles support signing.
5. **Replay and simulator data never command anything.** When the telemetry source is a replay file, a recorded session or the built-in simulator, the command service does not exist for that link. This is blueprint 11.2: "Do not send commands from replay mode". **Proposed**

## 4. Conditions checked before any command is sent

All of these must hold, or the control is disabled and the reason is shown next to it.

| # | Condition | Why |
|---|---|---|
| C1 | The user has the new **Command vehicle** permission. Proposed default: Administrator and Pilot roles only. | Least privilege (blueprint 11.2) |
| C2 | The link is Connected and live: a heartbeat from the target arrived within the last 1.5 s (provisional, configurable 1–5 s). | Stale telemetry must not be mistaken for live (blueprint 11.1) |
| C3 | The source is a real vehicle link, not a replay, recorded session or simulator (see 3.5). | Blueprint 11.2 |
| C4 | The vehicle's autopilot and type are in the tested list (section 2). | Unknown behaviour is not commanded |
| C5 | The link is signed, or an administrator override is recorded for this vehicle (see 3.4). | Stops spoofed or injected commands |
| C6 | No other command to this vehicle is waiting for its result. | One command at a time, so results cannot be mixed up |
| C7 | The command makes sense in the vehicle's current state as reported by telemetry. Examples: Takeoff only when armed and landed, Disarm only when landed. | Prevents obvious mistakes. The autopilot still makes the final decision |

## 5. What each control sends

Message, command number and parameters are **Documented** in the MAVLink common message set. How each control maps to them is **Proposed**.

| Control | ArduPilot | PX4 | Notes |
|---|---|---|---|
| **Arm** | `COMMAND_LONG` `MAV_CMD_COMPONENT_ARM_DISARM` (400), param1 = 1, param2 = 0 | same | param2 = 21196 forces arming past safety checks. **This application never sends 21196**, for arming or disarming. **Documented** (ArduPilot) |
| **Disarm** | same command, param1 = 0, param2 = 0 | same | Only offered when telemetry says landed. A normal disarm can be refused in flight. That refusal is correct and is shown as is. |
| **Takeoff** | Switch to GUIDED mode, then `MAV_CMD_NAV_TAKEOFF` (22) with the altitude in param7 | `MAV_CMD_NAV_TAKEOFF` (22) with the altitude in param7 | The user must enter an altitude, limited to the vehicle profile's maximum altitude. If no limit is documented, Takeoff stays disabled. |
| **Land** | `MAV_CMD_NAV_LAND` (21), or switch to LAND mode | `MAV_CMD_NAV_LAND` (21) | Lands at the current position. |
| **Return to Launch** | `MAV_CMD_NAV_RETURN_TO_LAUNCH` (20) | same | The return altitude and behaviour come from the autopilot's own parameters. The screen shows them when the autopilot reports them. |
| **Pause** | Switch to a hold mode (Copter: BRAKE or LOITER) | `MAV_CMD_DO_PAUSE_CONTINUE` (193), param1 = 0, or switch to Hold | **Unknown:** support differs by autopilot and version. Must be confirmed in SITL. |
| **Resume** | `MAV_CMD_DO_PAUSE_CONTINUE` param1 = 1, or switch back to AUTO | same | Only offered after this application paused the mission. |
| **Abort** | **Owner decision needed (section 11, Q1).** | | There is no single MAVLink "abort". |
| **Flight mode** | `MAV_CMD_DO_SET_MODE` (176) with the custom-mode flag and the autopilot's own mode number | same, with PX4's main and sub mode numbers | Where the autopilot publishes `AVAILABLE_MODES`, offer only the modes it lists. Otherwise use a per-autopilot, per-vehicle-type table that is checked in SITL. Only modes in the tested list are offered. Manual and acro-type modes are never offered from here. |

Position-carrying commands are sent as `COMMAND_INT` where the autopilot supports it, so latitude and longitude keep full precision. **Documented**

## 6. Sending, retries and results

Per the MAVLink command protocol (**Documented**):

1. Send once. If no `COMMAND_ACK` arrives within the timeout, resend the same command with `confirmation` increased by one. Proposed: a 1.5 s timeout (provisional) and at most 3 attempts.
2. Stop resending as soon as any `COMMAND_ACK` for that command arrives.
3. `MAV_RESULT_ACCEPTED` means the autopilot will act on it, not that it has finished. The screen says "Accepted". It then shows completion from telemetry: mode changed, armed state changed, altitude reached.
4. `MAV_RESULT_IN_PROGRESS` switches to a longer timeout (proposed 30 s, provisional) and shows progress when given. `COMMAND_CANCEL` is offered only for commands that the autopilot reports as cancellable.
5. `TEMPORARILY_REJECTED`, `DENIED`, `UNSUPPORTED` and `FAILED` are shown in plain words, with the autopilot's `STATUSTEXT` messages from the same moment. Nothing is retried automatically after a rejection.
6. No acknowledgement after the last attempt shows "No reply from the vehicle. The command may or may not have been carried out. Check the vehicle state before trying again."
7. A lost link never replays queued commands when it comes back. Nothing is ever queued.

## 7. Confirmation by the user

| Control | Confirmation |
|---|---|
| Arm, Takeoff | A dialog that names the vehicle, its system ID and the action, plus a press-and-hold button (about 1 s). Enter or a single click is not enough. |
| Disarm, Abort, flight-mode change | A dialog that names the vehicle and the action |
| Land, RTL, Pause, Resume | One click. These are the safe actions a pilot reaches for under stress, so they must be quick. |

A keyboard shortcut never sends a command without the same confirmation. Controls are spaced and sized so they cannot be hit by mistake. Abort and RTL are visually separate from Arm and Takeoff.

## 8. Records

Every command attempt is written to the audit log: who, when, vehicle and system ID, command and parameters, each attempt, the result, and the reason if it was refused before sending. It is also written to the flight session if one is recording. Refusals by the conditions in section 4 are recorded too. Logs never contain the signing key.

## 9. Hazards and mitigations

| Hazard | Cause | Mitigation |
|---|---|---|
| Wrong vehicle commanded | Several vehicles on one link, ID clash | 3.2 identity binding, name and system ID in every confirmation |
| Command acted on twice | Retry after a late ACK | `confirmation` counter, one command at a time (C6), stop on first ACK |
| Command sent from stale data | Telemetry frozen, link half-dead | C2 heartbeat freshness, freshness shown on the screen |
| Spoofed or injected command | Unsigned radio link | Signing by default (3.4) |
| Safety checks bypassed | Force-arm value used | 21196 is never sent, enforced by a unit test |
| Command from a replay | User confuses a replay with a live flight | C3, and no command path on replay links |
| Unauthorised user | Shared PC | C1 permission, audit. See the Phase 8 security assessment, finding S-1, on the shared data folder |
| Mis-click | Dense screen | Section 7 confirmations and layout |
| User believes an action completed | ACCEPTED is read as "done" | Section 6.3 wording, completion confirmed from telemetry |
| GCS crash during a command | Application failure | The autopilot's own failsafes handle it. The command is stateless and nothing is resent on restart |

## 10. Acceptance before the controls are enabled

1. Unit tests: each condition in section 4 disables the control; the encoding of every command; never 21196; retry and acknowledgement handling, including late, duplicate and missing acknowledgements.
2. SITL tests (ArduPilot SITL and PX4 SITL, run headless on CI): every control on each tested vehicle type, link loss in the middle of a command, a rejected command, and signing on and off.
3. A review of the test results by the owner. **Real flights are never part of development testing.** The first real-vehicle use is a separate, owner-run procedure, following local rules, with a safety pilot and the autopilot's own failsafes configured.
4. Until all of the above pass for an autopilot and vehicle type, its controls stay disabled.

## 11. Questions for the owner

1. **What should Abort do?** Options: (a) land immediately at the current position; (b) Return to Launch; (c) switch to a hold (brake or loiter) and wait for the pilot. Recommended: **(c) hold**, because it is the only option that never moves the vehicle somewhere the pilot did not choose. Land and RTL each already have their own button.
2. **Signing:** do your radios and vehicles support MAVLink 2 signing? If not, should an administrator be allowed to override per vehicle (recommended), or should commands stay disabled?
3. **Who may command:** Administrator and Pilot roles only (recommended)?
4. **First vehicle:** which autopilot and vehicle type should be built and tested first? Recommended: ArduPilot Copter, which has the most documented GUIDED-mode behaviour.

## Sources

- MAVLink command protocol: https://mavlink.io/en/services/command.html
- MAVLink message signing: https://mavlink.io/en/guide/message_signing.html
- ArduPilot arming and disarming over MAVLink: https://ardupilot.org/dev/docs/mavlink-arming-and-disarming.html
- PX4 message signing: https://docs.px4.io/main/en/mavlink/message_signing.html
- PX4 arm, disarm and prearm configuration: https://docs.px4.io/main/en/advanced_config/prearm_arm_disarm
