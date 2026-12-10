# ADR-0012: Desktop UI from the owner's mockup (Phase 6)

- **Status:** Proposed (the owner gave the mockup and the go-ahead; details below need confirmation)
- **Date:** 2026-12-10
- **Evidence labels:** Documented (owner's mockup and messages of 2026-12-10, blueprint sections 17 and 19) / Proposed (everything marked provisional below)

## Context

Phase 6 builds the screens. The blueprint deferred visual design to a separate UI/UX specification (section 21). On 2026-12-10 the owner sent a Mission Control mockup (`design/mission-control-mockup.png` in the project files) and said: "this is the interface there would be no password or licence part as of now". The owner then accepted the five-role split with the app opening as an administrator, and approved building "the screens from your mockup", with the control buttons added only once a safety specification is approved.

The mockup includes Takeoff, Land, Pause, Abort, RTL, Arm/Disarm, a flight-mode selector and Pause/Abort/Return to Home in the mission bar. The owner chose "Make them work" for these. That choice came with a condition on the card: a flight-command safety specification and a chosen vehicle protocol come first, and no command code is written until the specification is approved. The autopilot (ArduPilot, PX4 or other) has not been named yet.

## Decision

1. **The mockup is the layout reference.** Header with status pills (overall, link, GPS, battery), warnings count and user chip; a side menu with the mockup's nine entries; Mission Control with map, vehicle card, quick actions, live feed, flight mode, system status, mission bar, mission summary, live telemetry gauges, altitude chart and wind and environment; and a status bar. The other eight menu entries use the same cards and colours for the features built in Phases 3 to 5. The theme lives in `Themes/Theme.xaml`, with colours named by purpose.
2. **No sign-in screen for now.** A new setting, `Security:SignInMode`, defaults to `Automatic`. The app opens as the local administrator `local-admin`. On an empty database this account is created with a random password nobody knows, and the creation is audited. Otherwise the oldest active administrator is used. Every automatic sign-in is still a real session with audit events (`mode: automatic`), so the audit trail and permission checks from Phase 3 stay in force. Setting `Password` brings back the Phase 3 sign-in, lock and password screens unchanged. The idle lock re-opens the app automatically in `Automatic` mode.
3. **Flight controls are shown but disabled.** Every control button from the mockup is drawn, disabled, with the text "Flight controls are not available yet. They need an approved safety specification and a chosen autopilot protocol. Nothing on this screen sends commands to a vehicle." An architecture test checks that these buttons stay disabled and that no view model has a command method such as Arm, Takeoff, Land or Abort. Flight mode shows "Not reported by the vehicle".
4. **Nothing is invented on screen.** Values the test protocol does not send (mission progress, ETA, flight mode, wind, temperature, humidity) are shown as "not reported" or explained, never as made-up numbers. A missing value is a dash, never zero.
5. **No basemap yet.** The mockup shows satellite imagery. Map tiles need a source, a licence and an offline cache, which are owner decisions. The map is drawn as vectors instead (geofences, route, numbered waypoints, track, vehicle arrow, scale bar) and says "No basemap: map tiles need an approved offline source".
6. **Screens never touch the database, files or hardware.** Views bind to view models; view models call Application services only. An architecture test checks that no Desktop file outside `Composition/` mentions Infrastructure, SQLite or serial ports. Long operations run asynchronously, and live values are copied from memory twice a second, so the UI thread never waits on the disk.
7. **Provisional display choices.** Battery shows amber below 30 % and red below 15 %; these are display colours, not vehicle limits. Gauges are drawn against 500 m altitude and 30 m/s speed; these are drawing scales only. The on-screen track keeps the last 2,400 samples (about 20 minutes at 2 Hz); the flight recorder, not the screen, is the record of the flight.

## Consequences

- The owner can see and use every Phase 3 to 5 feature from the menu.
- Anyone who can open the app on the PC has administrator rights while `SignInMode` is `Automatic`. This is the owner's choice for now; it should be revisited before field use.
- The control buttons need a later change: the safety specification first, then the protocol work, then wiring and tests.
- XAML can only run on Windows, so the layout is checked by a smoke test on Windows CI and by a cross-platform test that every resource a screen names exists.

## To confirm with the owner

- Automatic sign-in as `local-admin` for everyone on the PC, until passwords are switched back on.
- The vector map without a basemap until a tile source is chosen.
- The provisional display thresholds and gauge scales above.
- Which autopilot the flight controls must work with, so the safety specification can be written.
