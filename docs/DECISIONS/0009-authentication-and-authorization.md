# ADR-0009: Local sign-in, roles and administrator recovery

- **Status:** Proposed (the role matrix and recovery method need owner confirmation)
- **Update 2026-12-10:** the owner accepted the five roles and asked for no sign-in screen for now. The app opens as the local administrator by default; password sign-in stays available through `Security:SignInMode` (see [ADR-0012](0012-desktop-ui-from-owner-mockup.md)).
- **Date:** 2026-12-04
- **Evidence labels:** Documented (blueprint IAM-001..007, SEC-001, 11.2), Proposed (everything marked so below)

## Context

Phase 3 adds local accounts to a single-PC desktop application. The blueprint asks for local
authentication (IAM-001), role-based permissions (IAM-002), administrator user management
(IAM-003..005), session timeouts (IAM-006), no default passwords (IAM-007), slow salted password
hashing (SEC-001), lockout after repeated failures, and an audit trail. The roles themselves are
labelled Proposed in the blueprint, and the recovery process for a locked-out administrator is an
open owner question (ADR-0006 item 9).

The threat model is a shared Windows PC. Someone with Windows administrator rights on that PC can
already read, copy or replace the data folder, so the application cannot protect data from them.
What it can do is keep ordinary Windows users of the same PC to the permissions of their own
Trigun account, and record who did what.

## Decision

**Passwords.** Argon2id (OWASP first choice) via Konscious.Security.Cryptography.Argon2 1.3.1
(MIT), with t=3, m=64 MiB, p=2 (about a quarter of a second on a laptop CPU), 16-byte random salt,
32-byte tag, stored as a standard PHC string. The parameters are fixed in code, not configuration,
so a bad setting cannot weaken new hashes. Hashes with other parameters still verify and are
upgraded at the next successful sign-in. The implementation is checked against the RFC 9106 test
vector. Stored hashes with absurd parameters are rejected before hashing, so a tampered row cannot
make a sign-in allocate gigabytes. Only `IPasswordHasher` is visible outside Infrastructure, so the
library can be swapped without touching other code.

**Password rules** follow NIST SP 800-63B: 12 to 128 characters, no composition rules, not equal to
the username. An administrator-set password (new user or reset) must be changed at first sign-in;
until it is, every permission check fails with "password change required".

**Lockout.** The 5th consecutive failure locks the account for 1 minute, and each further failure
doubles it up to 15 minutes. Short, growing lockouts slow guessing a lot without letting someone
lock a real user out for long. The right password is refused while locked. Unknown usernames
spend the same hashing time and return the same answer as a wrong password.

**Sessions.** One session per application instance, stored in `user_sessions`. Idle for 15 minutes
locks the session (the same user's password unlocks it); 12 hours after sign-in it ends regardless
of activity. Both are configurable within safe bounds (1 to 240 minutes, 1 to 24 hours) and cannot
be switched off. A session never survives a restart: startup closes any left open by a crash.

**Authorization** is deny by default. Every protected service call goes through
`AuthorizationService.RequireAsync(permission)`, which re-reads the session, the user and the
credential from the database, so a role change, deactivation or password reset applies at the next
action without signing out. The UI hides buttons for convenience only; the services are the
enforcement point. Refusals are audited.

**Role matrix (Proposed).**

| Permission | Viewer | Analyst | Planner | Operator | Administrator |
|---|---|---|---|---|---|
| View vehicles, missions, flight sessions, map layers | yes | yes | yes | yes | yes |
| Edit and archive missions | | | yes | | yes |
| Import map layers (Phase 4) | | | yes | | yes |
| Record flight sessions | | | | yes | yes |
| Connect telemetry sources: simulator and replay (Phase 4) | | | | yes | yes |
| Export flight data (Phase 5) | | yes | | yes | yes |
| Connect video sources (Phase 5) | | | | yes | yes |
| View diagnostics (Phase 5) | | | | yes | yes |
| Manage vehicles | | | | | yes |
| View audit log, manage users, back up and restore | | | | | yes |

Analyst equals Viewer for now because analysis features do not exist yet. There is deliberately
no permission that commands a vehicle (ADR-0006 item 4); a test fails if one is added.

**Administration rules.** No default account: first-run setup creates the first administrator and
refuses if any user exists (checked inside the write transaction, so two simultaneous setups create
one account). Administrators cannot deactivate or demote themselves, and the last active
administrator cannot be removed. Deactivation ends the user's sessions at once.

**Recovery (Proposed, awaiting owner choice).** `TrigunAeroOS.AdminTool reset-admin-password <user>`
gives an administrator account a temporary password, clears its lockout, re-enables it and ends
its sessions. It runs only in a process elevated as a Windows administrator, reads the password at
a hidden prompt (never from the command line), and writes an audit event naming the Windows user
and machine. This adds no new power, because such a user can already replace the database.
Alternatives considered: printed recovery codes (lost as easily as passwords, and need secure
storage), or no recovery (data loss when the only administrator forgets their password).

**Audit.** Sign-in success and failure, lockouts, session lock/unlock/expiry, user changes, password
changes and resets, backups and restores are appended to `audit_events`. Details never contain
passwords or hashes; a test checks every audit row and stored hash for the passwords used.

## Consequences

- Every new feature service must call `RequireAsync` with a permission before doing work. The
  pattern is in place for missions, vehicles and flight sessions in later phases.
- Hashing costs about 0.25 s per sign-in. That is intentional and invisible to users, but tests
  use small parameters through an internal constructor.
- Changing the role matrix means editing `RolePermissions` and its hand-written test table
  together, plus this ADR.
- If the owner picks a different recovery method, the AdminTool project can be removed without
  touching anything else.
- Windows sign-in (single sign-on) and multi-factor authentication are not included; both would
  be new ADRs.
