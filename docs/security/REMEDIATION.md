# Remediation record (Phase 8)

Every finding from the Phase 8 security assessment and performance work, with what was changed and how it is verified. Findings that need an owner decision or belong to a later phase are tracked in [SECURITY_ASSESSMENT.md](SECURITY_ASSESSMENT.md).

| ID | Finding | Change | Verified by |
|---|---|---|---|
| R-1 (S-7) | No safety net if a future change logged a secret | `SensitivePropertyMasker` replaces the value of any log property whose name looks sensitive (password, secret, token, credential, private key, API key, connection string, hash) with `***`, also inside logged objects. It is added to the Serilog pipeline | `TrigunLoggingTests.Properties_that_look_like_secrets_are_masked_even_inside_objects`, `Recognises_sensitive_property_names` |
| R-2 (S-5) | On a genuinely full disk, every signed-in action failed, because the permission check saves the session's last-activity time. Even Stop recording and reading the flight history failed | When saving the activity time fails only because the disk is full, the permission check still succeeds; every other check has already passed. An unsaved activity time can only make the idle timeout end the session sooner. Other write errors are unchanged | `StoragePressureTests` (real full volume; runs in the new "Full-disk test (Linux)" CI job) |
| R-3 (S-6) | A backup interrupted by a full disk left a half-written `.db` file in `Backups\` that looked like a usable backup | `BackupAsync` deletes the incomplete file (and any journal) when the backup fails for any storage reason, then reports the original error | `StoragePressureTests` |
| R-4 | When a full disk stopped a recording, the "Interrupted (storage full)" status often could not be saved either, so the session showed as "Recovered (application exit)" after a restart | Stop now tries again to save the Interrupted status and its reason, because the user may have freed space by then. If it still cannot, the startup recovery scan keeps every committed record as before | `FlightRecorderTests` (existing), `StoragePressureTests` |
| R-5 | Checking a 10,000-waypoint mission against ten 2,000-corner geofences took 2.4 s on the development machine | The geometry service caches a prepared (indexed) form and bounding box for each zone. Point checks use an indexed point-in-area locator. Legs far from a zone are ruled out before the exact test. Results are unchanged | `GeofenceTests` (all 20 unchanged and passing), `PerformanceTests.Geofence_checks_and_geojson_import_stay_interactive_at_their_limits` (2.4 s → 0.2 s) |

## Not changed, with reasons

- **Export on a full disk:** already correct. The temporary file is deleted, and nothing half-written is left in `Flights\Exports\` (confirmed by `StoragePressureTests`).
- **CSV formula injection:** already handled. Text fields that start like a spreadsheet formula are prefixed with a quote mark (`FlightFileFormat`).
- **Dependency vulnerabilities:** none found. The CI gate has been in place since Phase 7.
