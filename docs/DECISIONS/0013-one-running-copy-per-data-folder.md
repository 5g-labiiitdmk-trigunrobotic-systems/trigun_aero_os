# ADR-0013: One running copy per data folder

- **Status:** Accepted (defect fix; no owner choice involved)
- **Date:** 2026-12-10
- **Evidence labels:** Documented (ADR-0007 shared data folder; blueprint 7.6 recovery) / Tested (Phase 7 defect D-1)

## Context

All Windows users on a PC share one data folder (ADR-0007). At start-up the application treats any recording still marked Recording, and any open sign-in, as left over from a crash, and closes them. Phase 7 testing showed that a second copy of the application (for example started by another Windows user through fast user switching) therefore broke the first copy's live recording and signed its user out.

## Decision

The application holds an exclusive lock on `Data\instance.lock` in the data folder from start-up until it exits. A second copy, or the admin tool, that cannot take the lock stops with a plain message and changes nothing. The operating system releases the lock when a process ends, including after a crash, so a crash never leaves the folder locked. The lock file itself is not deleted; it holds no data.

## Consequences

- Only one person can use Trigun AeroOS on a PC at a time, whichever Windows account they use.
- The installer (Phase 9) must give all users write access to `%ProgramData%\TrigunAeroOS\Data`, or a second Windows user could not take the lock even when nobody else is running the app.
- Start-up recovery is safe again: anything it finds still open really was left by a process that has ended.
