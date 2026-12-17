# ADR-0016: Windows installer, signing and releases (Phase 9)

- **Status:** Proposed
- **Date:** 2026-12-17
- **Evidence labels:** Documented / Observed / Proposed / Assumption / Unknown (blueprint section 2)

## Context

Phase 9 asks for a release build, a signed installer, tested clean install, upgrade, rollback and offline operation, and user and administrator documentation. The acceptance conditions are: install, uninstall and upgrade tests pass; the application starts without developer tools; offline capability is verified. The owner asked for a release that can be downloaded and installed on a Windows laptop (2026-12-17).

Facts that shape the decision:

- The blueprint proposes "MSIX or signed WiX installer" (section 6). An MSIX package will not install at all unless it is signed by a certificate the PC trusts, and no code-signing certificate exists yet. (Documented, Microsoft)
- WiX v5 and later ask organisations that earn revenue from the product to pay the Open Source Maintenance Fee. (Documented, [FireGiant](https://docs.firegiant.com/wix/osmf/))
- Data lives in `%ProgramData%\TrigunAeroOS`, shared by every user of the PC, and is never deleted automatically (ADR-0007, Accepted).
- Security finding S-2 left the data folder's permissions to the installer, and S-4 left signing to Phase 9.

## Decision

1. **Self-contained release build (Proposed).** The app and the AdminTool are published for `win-x64` with the .NET 10 runtime included, so the PC needs no .NET install. Debug symbols and `appsettings.Development.json` are left out of the installer.
2. **Inno Setup 6 installer (Proposed).** `installer/TrigunAeroOS.iss`, built by `scripts/package.ps1`. Inno Setup builds one `setup.exe`, supports silent install for administrators (`/VERYSILENT`), and runs installed or unsigned. It deviates from the blueprint's "MSIX or WiX" suggestion for the reasons in Context. **Licence:** the author asks commercial users (for-profit organisations with yearly revenue above USD 5,000) to buy a commercial licence, while saying it is not strictly required ([jrsoftware.org/isorder.php](https://jrsoftware.org/isorder.php)). Whether Trigun Robotic Systems buys one is an owner decision. Switching to WiX or MSIX later only replaces the packaging step.
3. **What the installer does:**
   - installs to `C:\Program Files\Trigun AeroOS` (needs administrator rights) with a Start menu shortcut, and an optional desktop shortcut;
   - creates `%ProgramData%\TrigunAeroOS` and sets explicit permissions on it (resolves **S-2**): inheritance from ProgramData removed; SYSTEM and Administrators full control; local Users modify, because the folder is shared by every user (ADR-0007);
   - never removes the data folder: uninstalling keeps the database, flights, missions, logs and backups;
   - keeps one fixed AppId, so a newer or older installer replaces the installed copy in place;
   - asks Windows to close a running copy before replacing files.
4. **Signing is ready but switched off until a certificate exists (S-4 stays open).** When the repository secrets `TRIGUN_SIGN_PFX_BASE64` and `TRIGUN_SIGN_PFX_PASSWORD` are set, CI signs the app's own binaries, the setup and the uninstaller with SHA-256 and an RFC 3161 timestamp. Without them, the installer is built unsigned and Windows SmartScreen warns when it runs. The owner must buy a code-signing certificate (organisation-validated, or a cloud signing service) for signed releases. The private key never enters the repository (blueprint 10.6).
5. **Installer acceptance tests in CI.** A separate Windows job that never built the code downloads the installer, hides the machine's .NET installation, and runs `scripts/test-install.ps1`: clean install, first start, upgrade with data kept, start with the app's network blocked by the firewall, rollback to the previous installer, uninstall with data kept, and reinstall. Because 0.9.0 is the first installer, the "previous release" is a second build of the same code with the version label `-alpha.0`. Real cross-version upgrade tests start with the next release.
6. **Releases on GitHub Releases.** `.github/workflows/release.yml` runs on a `v*` tag (or by hand with a version). It runs the full CI pipeline, including every test and the installer test, and publishes only if all of it passes. Assets: `TrigunAeroOS-<version>-win-x64-setup.exe` and `SHA256SUMS.txt`. A version with a label (`0.9.0-rc.1`) is a pre-release. Release notes come from `docs/release/RELEASE_NOTES_<version>.md`.
7. **Version 0.9.0.** `Directory.Build.props` holds the numeric version; a release may add a label through `InformationalVersion`.

## Consequences

- Anyone can install from the Releases page without developer tools. The download is about 60 MB (Assumption until measured on CI).
- **Rollback.** Installing an older installer over a newer one works while the database schema is unchanged. When a release changes the schema, the older app refuses the newer database ("Use a newer Trigun AeroOS build"), and rollback means restoring the automatic pre-upgrade backup (see the deployment guide). This is by design: an older build must not edit data it does not understand.
- **Automatic updates** are not built. Updates are manual: download the new installer and run it. An update channel needs signing first (S-4) and its own design.
- **Domain-joined PCs.** Domain users are members of the local Users group, so they all get modify rights on the data folder. Together with S-1, app roles are not a barrier between Windows users.
- To undo: remove `installer/`, `scripts/package.ps1`, `scripts/test-install.ps1`, the installer steps in `ci.yml` and `release.yml`, and go back to the framework-dependent ZIP.

## Owner decisions needed

1. Confirm Inno Setup instead of MSIX or WiX, and decide whether to buy its commercial licence.
2. Buy or choose a code-signing certificate or signing service, then add the two repository secrets. Until then, releases are unsigned.
3. Confirm the data folder permissions (every local user may change the shared data).
