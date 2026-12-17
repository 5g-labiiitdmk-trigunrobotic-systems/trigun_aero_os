# Trigun AeroOS deployment guide (0.9.0)

For the person who installs, upgrades and looks after Trigun AeroOS on a Windows PC. Design decisions are in [ADR-0016](../DECISIONS/0016-windows-installer-and-releases.md).

## Requirements

| Need | Detail |
|---|---|
| Windows | Windows 10 or 11, 64-bit (x64). Provisional target in ADR-0006: Windows 11, or Windows 10 22H2. |
| Rights | A Windows administrator account to install, upgrade or uninstall. Everyday use needs a normal account. |
| .NET | Not needed. The .NET 10 runtime is inside the app. |
| Disk | About 250 MB for the program, plus space for flights and media. The app warns below 1,024 MB free (`Diagnostics:LowDiskWarningMegabytes`). |
| Screen | At least 1,100 × 700 pixels of usable window. |
| Network | None. The app works fully offline. |

## Download and check

1. Open the repository's **Releases** page on GitHub and pick the release.
2. Download `TrigunAeroOS-<version>-win-x64-setup.exe` and `SHA256SUMS.txt`.
3. Check the file was not changed on the way. In PowerShell, in the download folder:
   ```powershell
   (Get-FileHash .\TrigunAeroOS-0.9.0-win-x64-setup.exe -Algorithm SHA256).Hash.ToLower()
   ```
   The result must equal the value in `SHA256SUMS.txt`.

**Signing.** Until the owner provides a code-signing certificate (security finding S-4), the installer is not signed. Windows SmartScreen then shows "Windows protected your PC": choose **More info → Run anyway** only if the checksum matched. Signed releases will show "Trigun Robotic Systems" as the publisher instead.

## Install

Run the setup file and follow the wizard. Or install silently from an elevated prompt (for scripts or software deployment tools):

```powershell
.\TrigunAeroOS-0.9.0-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="C:\Temp\trigun-setup.log"
```

Useful options: `/DIR="D:\Apps\Trigun AeroOS"` to choose the folder, `/TASKS="desktopicon"` for a desktop shortcut. The exit code is 0 on success.

What the installer does:

| Item | Where |
|---|---|
| Program | `C:\Program Files\Trigun AeroOS\` (`TrigunAeroOS.exe`, the runtime, `AdminTool\`, `Licenses\`) |
| Start menu shortcut | All users, "Trigun AeroOS" |
| Shared data folder | `C:\ProgramData\TrigunAeroOS\` |
| Data folder permissions | Not inherited from ProgramData. SYSTEM and Administrators: full control. Users: modify (every local user can work with the shared data, ADR-0007) |
| Uninstall entry | Settings → Apps → Installed apps → "Trigun AeroOS" |

The data folder holds `Data\` (database), `Flights\` (recordings, `Exports\`), `Maps\`, `Media\`, `Logs\` and `Backups\`.

## Configuration

Settings are in `C:\Program Files\Trigun AeroOS\appsettings.json`. Editing it needs administrator rights, and an upgrade replaces it, so keep a note of any change. The app checks the file at start and names any setting that is wrong. Details are in [ADR-0004](../DECISIONS/0004-configuration-and-secrets.md) and ADR-0006; there is no secret in this file.

**Street map and network use (ADR-0018).** With `MapTiles:Enabled` true (the default), the app downloads OpenStreetMap tiles over https from `tile.openstreetmap.org` for areas the user views, and caches them in `%ProgramData%\TrigunAeroOS\Maps\TileCache` (500 MB limit, `MapTiles:MaxCacheMegabytes`). Allow outbound https to that host, or set `MapTiles:Enabled` to false to keep the app from contacting any map server. `MapTiles:UrlTemplate`, `Attribution` and `AttributionUrl` switch to another tile provider. Do not script bulk downloads from OpenStreetMap's server: its usage policy forbids it.

## Upgrade

Close the app on every user session, then run the newer setup file (wizard or silent, as above). It replaces the program in place and keeps the data folder. On the first start after an upgrade that changes the database, the app takes a backup first (`Backups\trigun-aeroos-<time>-pre-migration-v<N>.db`) and then updates the database.

## Roll back to an older version

1. Close the app.
2. Run the older version's setup file. It installs over the newer one.
3. Start the app.
   - If it starts, you are done.
   - If it says the database is newer than this build ("Use a newer Trigun AeroOS build"), the newer release changed the database. Restore the backup taken before that upgrade:
     1. Close the app.
     2. In `C:\ProgramData\TrigunAeroOS\Data\`, move `trigun-aeroos.db` and any `trigun-aeroos.db-wal` and `trigun-aeroos.db-shm` files somewhere safe.
     3. Copy the newest `Backups\trigun-aeroos-…-pre-migration-v<N>.db` into `Data\` and rename it `trigun-aeroos.db`.
     4. Start the app. Anything recorded after the upgrade is not in that backup; it is still in the files you moved aside.

## Uninstall

Settings → Apps → Trigun AeroOS → Uninstall, or silently:

```powershell
& "C:\Program Files\Trigun AeroOS\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

This removes the program and shortcuts. **The data folder is kept** on purpose. To remove the data too, delete `C:\ProgramData\TrigunAeroOS` yourself after making sure nothing in it is needed.

## Backups

The app backs up the database before each schema change and before a restore. For regular backups, close the app and copy the whole `C:\ProgramData\TrigunAeroOS` folder to another disk, or include it in the PC's backup tool.

## Locked-out administrator

Only relevant if sign-in with passwords is switched on (`Security:SignInMode = Password`). Open a Command Prompt with **Run as administrator** and run:

```powershell
& "C:\Program Files\Trigun AeroOS\AdminTool\TrigunAeroOS.AdminTool.exe" reset-admin-password <username>
```

Close the app first; the tool refuses to run while the app is open (exit code 4).

## Security notes for the PC

- Turn on BitLocker: the database is not encrypted by the app (S-3).
- Every Windows user of the PC can read and change the shared data (S-1). Give Windows accounts on this PC only to people who may see the data.
- The app needs no inbound or outbound network rule.
