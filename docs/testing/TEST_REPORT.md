# Test report: Phase 7 (release candidate 0.7.0-rc.1)

**Date:** 2026-12-10 · **Commit:** see the Phase 7 pull request · **Defects and known issues:** [DEFECTS.md](DEFECTS.md)

## Result

All automated tests pass on Linux and on Windows CI. Five defects were found and fixed, one of them high severity (D-1). Ten known issues remain open; each comes from an open decision or a later phase, and they need the owner's approval.

## What was tested

| Blueprint 19 task | How | Where |
|---|---|---|
| Complete unit and integration coverage | Measured line coverage, then wrote tests for every gap that mattered: sign-in edge cases (password reset, manual lock, unlock lockout, deactivation while locked, exit), user administration, backup and restore through the application, and the full service wiring | `Security/SecurityEdgeCaseTests`, `Composition/ComposedApplicationTests` |
| Run simulator tests | Sustained runs of the full receive, display and record path at 10 times the production rate, then replay of the recording; and a run with continuous bad input | `Robustness/SimulatorSoakTests` |
| Test malformed files and protocol inputs | Hand-written cases for every rule, plus 400 seeded random mutations each of mission files, native and CSV flight exports and GeoJSON map files; damaged replay files through the real telemetry pipeline; the existing decoder fuzzing (2,000 random inputs) | `Robustness/MalformedInputTests`, `TelemetryConnectionTests`, `TrigunSimDecoderTests` |
| Test restart and recovery | The application as wired for real, crashed while recording and started again; normal close and restart; a second copy refused | `ComposedApplicationTests`, `UiAutomationTests` |
| Run UI automation where applicable | The real application (composition root, settings file, data folder, window) started as users start it, driven through every menu entry, a vehicle added, the simulator connected, a flight recorded, exported and verified, closed and restarted. Any WPF binding error fails the test | `Desktop.Tests/UiAutomationTests` (Windows only) |

## Numbers

| | Phase 6 | Phase 7 |
|---|---|---|
| Automated tests | 496 | 559 (544 run on every OS, 15 on Windows only) |
| Line coverage, Domain + Application + Infrastructure (Linux run) | 89.6 % | 92.9 % |
| Domain | 93.9 % | 93.9 % |
| Application | 86.8 % | 92.7 % |
| Infrastructure | 91.0 % | 93.0 % |

Desktop coverage is collected only on Windows CI (in the test-results artifact). Generated code is excluded from these figures.

## Simulator runs

| Run | Length | Records | Rate | Lost | Memory |
|---|---|---|---|---|---|
| Linux, 10 ms bursts (10 times production), recording plus a display reader | 300 s | 99,524 | 332/s | 0 recorder drops, 0 subscriber drops, 0 decode problems | 3,333 KB before, 3,315 KB after (no growth) |
| Same, CI length | 15 s | about 5,000 | about 333/s | 0 | no growth |
| Fault injection (bad frames mixed in) | 5 s on CI | about 1,800 | | Every bad frame counted; recording continued and completed with no drops | |

Replay of the 300-second recording at maximum speed played every record, in order.

## Not covered by automated tests

See known issues K-7 to K-9: how the screens look, accessibility and scaling checks, the Windows elevation check, and file dialogs. These need a person on a Windows PC. A short manual checklist for them:

1. Start the app: it opens on Mission Control with no sign-in screen.
2. Fleet: add a vehicle. Flight Operations: connect the simulator, start recording. Mission Control shows moving values and the map track.
3. Stop recording; Data & Media: export CSV and verify; Analytics shows the flight.
4. Mission Planner: create a mission, add waypoints, Check, Export, then Import the exported file.
5. Start a second copy: it refuses with a plain message.
6. Repeat 1 to 3 at 150 % and 200 % display scaling, and with Windows high contrast on.
7. Close the app and start it again: the flight is listed as Completed.

## How to repeat

```
./scripts/test.ps1                                  # everything
TRIGUN_SOAK_SECONDS=300 dotnet test --filter Category=Soak   # the long simulator run
```
