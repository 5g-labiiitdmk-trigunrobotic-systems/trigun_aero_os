# Performance report (Phase 8)

- **Date:** 2026-12-16
- **Targets:** blueprint section 12. These are the blueprint's initial targets, and it asks for them to be confirmed on agreed reference hardware. **No reference PC has been named yet**, so the numbers below come from two stand-ins: the hosted Windows CI runner (`windows-latest`, a shared 4-core VM) and the Linux development container. A real reference PC will be faster than both.
- **How to repeat:** `dotnet test tests/TrigunAeroOS.Infrastructure.Tests --filter Category=Performance --logger "console;verbosity=detailed"`. The start-up time is printed by `UiAutomationTests`. CI prints both on every run, in the step "Print performance measurements".

## Results against the targets

| Blueprint 12 target | Measured (Windows CI) | Measured (Linux) | Result |
|---|---|---|---|
| Cold start under 5 s | 1.0 s from building the host to a ready Mission Control (database start-up and crash recovery included) | — (WPF does not run on Linux) | ✔. The test process already has the .NET runtime loaded, so a first start after boot will be slower. This needs confirming on the reference PC |
| No blocking I/O on the UI thread | Every page loads through `PageViewModel.RunAsync`; database start-up and shutdown run off the UI thread (Phase 7, D-3) | — | ✔ by design and by the UI automation test |
| Telemetry presentation 5–10 Hz | Samples reach the screen's subscriber with p50 0.03 ms, p95 0.09 ms, p99 0.24 ms, max 8.3 ms, at 368 samples/s while recording, 0 dropped | p50 0.02 ms, p95 0.08 ms, p99 0.12 ms, max 9.3 ms at 999 samples/s | ✔. A 10 Hz display has 100 ms per frame; even the worst sample arrives in under a tenth of that |
| Typical indexed query under 200 ms | With 400,000 records, 201 flights and 50,000 audit events: flight history page 0.2 ms; filtered history 0.3 ms; 5,000 records from the middle of a 5.5-hour flight 13.6 ms; a replay page of 500 records 36.7 ms; audit log page 0.2 ms; audit search by type 0.3 ms | 0.3 / 0.3 / 15.9 / 32.1 / 0.2 / 0.4 ms | ✔. The slowest is 5 times under the target |
| (not an indexed query) Analytics summary of a 200,000-record flight | 66 ms (reads every record once) | 83 ms | ✔ well within interactive use |
| Map interaction, smooth | Validating the largest mission allowed (10,000 waypoints) against ten 2,000-corner geofences: **230 ms** (was about 2.4 s before this phase's change). Importing a 21 MB GeoJSON file with 99,000 features: 1.5 s | 207 ms; 1.6–1.9 s | ✔ after remediation R-5. Map drawing frame rate is not measured automatically. It needs a check by eye on the reference PC |
| Memory: bounded queues | Phase 7 300-second soak at ten times the production rate: managed memory 3,333 KB at the start, 3,315 KB at the end, no drops. The 15-second CI soak runs on every push | same | ✔ |
| Recovery: completed records survive termination | Crash-while-recording test (Phase 7), plus the real full-disk test: every committed record kept and contiguous after a restart | same | ✔ |
| Recording: no unbounded accumulation | Bounded 8,192-sample queue, with drops counted and logged, never silent | same | ✔ |
| Diagnostics visible | Telemetry counters, recorder status and storage health are shown on System Settings and in the logs | — | ✔ |

## Storage pressure

Tested on a genuinely full 16 MB volume, on Linux on every CI run. Windows cannot mount a small volume on the hosted runner, and the code paths are the same.

- **Recording:** stops with "Recording stopped: the disk is full. Records written before this point are kept." The 100 records already committed are all kept and contiguous.
- **While the disk is full:** stop, disconnect and reading the flight history all keep working. Before this phase they all failed (remediation R-2).
- **Export or backup that cannot finish:** fails with an error and leaves no half-written file. Exports already behaved this way. Backups did not, until R-3.
- **After space is freed and the app restarts:** the database passes its integrity check, the recovery scan marks the session, and export and backup work again.
- **Before the disk fills:** the low-disk warning (1,024 MB by default, `Diagnostics:LowDiskWarningMegabytes`) is shown on System Settings.

## Not measured yet

- Start-up from a cold boot, map frame rate and memory with a real video stream. All three need the reference PC.
- Real MAVLink links. No real protocol exists yet. The flight-command specification includes its own acceptance tests.
