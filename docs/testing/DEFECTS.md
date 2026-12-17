# Defect list and known issues (Phase 7)

Release candidate **0.7.0-rc.1**. Blueprint section 19 accepts Phase 7 when all release-blocking tests pass and the remaining known issues are documented and approved. This file is that list. The owner's approval is recorded at the end.

## Defects found and fixed in Phase 7

| ID | Severity | What went wrong | How it was found | Fix | Regression test |
|---|---|---|---|---|---|
| D-1 | High | A second copy of the app on the same PC (for example another Windows user, since the data folder is shared) took the first copy's live recording and sign-in for leftovers of a crash. It marked the recording Interrupted and closed the other user's session while they were still flying. | Composed-application restart test | The data folder is locked for as long as the app runs (`DataFolderLock`). A second copy shows "already open on this computer, possibly by another Windows user" and stops. The admin tool also refuses to run while the app is open. The operating system releases the lock if the app crashes. | `ComposedApplicationTests.A_crash_while_recording_is_recovered_on_the_next_start`, `UiAutomationTests` |
| D-2 | Medium | Replay at high speed silently skipped most frames: 1,024 of 4,988 played. The skipped frames were counted but never shown. | 15-second simulator run | Replay now waits for its reader instead of dropping frames. It reads from the database, so unlike live telemetry it has nothing to protect by dropping. | `SimulatorSoakTests.Sustained_telemetry_is_recorded_completely_and_replays_in_order` |
| D-3 | Medium | Closing the app ran its shutdown work in an `async void` handler, so the process could end before the recording was marked finished and the sign-in closed. The data was safe (checkpoints), but the next start reported a normal close as a crash. | Code review prompted by the restart tests | Shutdown work moved to `AppShutdown` and the exit handler waits for it, up to 20 s. | `UiAutomationTests` (restart after close finds the recording Completed and no open sign-in) |
| D-4 | Medium | Several screens did not load the item they selected for you on opening: Analytics showed no figures, Mission Control showed no mission, and Geofence, Data & Media and Mission Planner skipped loading after a selection made during other work. A busy page silently ignored the follow-up request. | Writing the UI automation test | Follow-up work requested while a page is busy now runs when it is free (`RunWhenFreeAsync`), keeping the earlier message. | `UiAutomationTests` (Analytics shows facts and an altitude profile on opening) |
| D-5 | Low | An empty mission file was reported with the .NET parser's own wording instead of "The file is empty." | Malformed-input tests | Checked before parsing. | `MalformedInputTests.Broken_mission_files_give_errors_not_exceptions` |

No other defects were found. Every fixed defect has a test that fails without the fix.

## Known issues (open)

None of these is a bug in what was built. They are limits from open owner decisions or from later phases. Please approve them as known issues for this release candidate, or name any you want fixed first.

| ID | Issue | Why it is open | Where it is decided |
|---|---|---|---|
| K-1 | No real vehicle or autopilot protocol; telemetry comes from the built-in simulator and replay files only. | The autopilot has not been chosen. | Owner, then ADR-0010 |
| K-2 | Flight-control buttons are shown but disabled. | They need an approved safety specification and a chosen autopilot. | Owner (ADR-0012) |
| K-3 | The app opens as the local administrator for anyone at the PC. | Owner's choice for now ("no password"). | ADR-0012; revisit before field use |
| K-4 | The map has no basemap or imagery. | No tile source or licence chosen. | ADR-0012 |
| K-5 | Video is a test pattern only, and video recording is refused. | Real cameras and codecs are an owner decision. | ADR-0006 item 7, ADR-0011 |
| K-6 | No installer, no code signing, and data-folder permissions are not set yet. The single-copy lock relies on all Windows users being able to write `%ProgramData%\TrigunAeroOS\Data`, which the installer must set. | Phase 9. | **Phase 9:** installer and data-folder permissions done (ADR-0016); signing waits for a certificate (S-4) |
| K-7 | Nobody has yet looked at the screens on a real monitor, or tested them with a screen reader, high contrast or 150–200 % display scaling. The UI automation test drives the real window, but it cannot judge how it looks. | Needs a person on Windows. | Owner or tester |
| K-8 | The Windows administrator check used by the admin tool is only exercised on real Windows; tests use a stand-in. | Elevation can't be simulated on CI. | Manual check, Phase 9 |
| K-9 | Mission import and export through the file dialogs are not automated; the readers and writers behind them are. | Windows file dialogs can't be driven headlessly. | Manual check |
| K-10 | Performance targets (blueprint 12) are measured only informally (see the test report). | Phase 8. | Phase 8 |

## Approval

- [ ] Owner approves the known issues above for release candidate 0.7.0-rc.1 (date, name).
