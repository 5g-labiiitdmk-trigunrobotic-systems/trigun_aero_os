# ADR-0015: MAVLink flight commands, safety rules before any code

- **Status:** Proposed (waiting for the owner to approve the safety specification)
- **Date:** 2026-12-16
- **Evidence labels:** Documented (MAVLink, ArduPilot, PX4 documentation) / Proposed / Unknown, marked in the specification

## Context

The owner chose "Make them work" for the Mission Control flight controls (2026-12-10), on the condition that a safety specification and a vehicle protocol come first, with no command code before the specification is approved. On 2026-12-16 the owner answered the protocol question with "all type of autopilots".

## Decision

1. The command protocol is **MAVLink 2**. It covers ArduPilot, PX4 and other MAVLink autopilots. Non-MAVLink systems (DJI, Parrot, MSP-based firmware) are out of scope, because each would need its own SDK and its own safety review.
2. The rules are in [docs/safety/FLIGHT_COMMAND_SAFETY_SPEC.md](../safety/FLIGHT_COMMAND_SAFETY_SPEC.md): supported autopilots, link identity and signing, the conditions checked before sending, what each control sends, retries and results, confirmations, records, hazards and acceptance tests.
3. Until the owner approves that document, the architecture test that keeps the controls disabled stays in place, and no code that sends to a vehicle is written.

## Consequences

- One protocol adapter serves most open autopilots. Vehicle-specific differences (mode numbers, takeoff flow) live in small per-autopilot tables that are checked in SITL.
- Each autopilot and vehicle type is enabled only after its acceptance tests pass, so "all autopilots" means "all MAVLink autopilots, one at a time, as they are tested".
- Reversal: the specification is a document. Changing it before code exists costs nothing.
