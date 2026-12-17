# Architecture decision records

| ADR | Title | Status |
|---|---|---|
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | Accepted |
| [0002](0002-modular-monolith-and-layering.md) | Modular monolith and layering rules | Accepted |
| [0003](0003-technology-baseline.md) | Technology baseline and dependency policy | Accepted |
| [0004](0004-configuration-and-secrets.md) | Configuration layering and secrets | Accepted |
| [0005](0005-build-quality-gates-and-ci.md) | Build quality gates and CI | Accepted |
| [0006](0006-provisional-defaults-for-open-owner-decisions.md) | Provisional defaults for open owner decisions | **Proposed, awaiting owner** |
| [0007](0007-data-location-and-retention.md) | Data location and retention | Accepted |
| [0008](0008-local-persistence-design.md) | Local persistence design | Accepted |
| [0009](0009-authentication-and-authorization.md) | Local sign-in, roles and administrator recovery | **Proposed, awaiting owner** |
| [0010](0010-core-functionality-design.md) | Core functionality without a chosen vehicle protocol | **Proposed, awaiting owner** |
| [0011](0011-flight-data-replay-geofences-video.md) | Flight data, replay, geofences and video (Phase 5) | **Proposed, awaiting owner** |
| [0012](0012-desktop-ui-from-owner-mockup.md) | Desktop UI from the owner's mockup (Phase 6) | **Proposed, awaiting owner** |
| [0013](0013-one-running-copy-per-data-folder.md) | One running copy per data folder | Accepted |
| [0014](0014-desktop-ui-from-owner-design.md) | Desktop UI restyled to the owner's design (dark and light themes) | Proposed |
| [0015](0015-mavlink-flight-command-safety.md) | MAVLink flight commands: safety specification before any code | Proposed |
| [0016](0016-windows-installer-and-releases.md) | Windows installer, signing and releases (Phase 9) | Proposed |
| [0017](0017-read-only-mavlink-and-simulator-controls.md) | Read-only MAVLink link to real drones; flight controls for the simulator only | Proposed |
| [0018](0018-street-map-tiles.md) | OpenStreetMap street map with an offline tile cache | Proposed |

Copy [`template.md`](template.md) for a new record. Number sequentially and never reuse a number; supersede instead of editing an accepted decision.
