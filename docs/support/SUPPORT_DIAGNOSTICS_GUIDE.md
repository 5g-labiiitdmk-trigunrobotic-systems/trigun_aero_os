# Trigun AeroOS support diagnostics guide (0.9.0)

How to collect what is needed to look into a problem, and what the common messages mean.

## What to collect

1. **Version.** Settings shows it, or: right-click `C:\Program Files\Trigun AeroOS\TrigunAeroOS.exe` → Properties → Details → Product version.
2. **What happened.** The exact message on screen (a screenshot is best), the time, and what was being done.
3. **Diagnostics.** Settings → Diagnostics: copy or photograph the counters and warnings.
4. **Logs.** `C:\ProgramData\TrigunAeroOS\Logs\trigun-aeroos-<date>.clef`, one file per day, kept for 31 days (`LogRetentionDays`). Send the files for the days concerned.
5. **For install problems:** the setup log. Run setup with `/LOG="C:\Temp\trigun-setup.log"`, or find `Setup Log <date>.txt` in `%TEMP%`.

Do **not** send the database (`Data\trigun-aeroos.db`) or backups unless asked: they contain flight tracks, the audit log and password hashes.

## What is in the logs

Each line is one JSON event (CLEF format): `@t` time in UTC, `@l` level (missing means Information), `@mt` the message template, then named values. Log templates never contain passwords or file contents, and values with names like `password`, `token` or `secret` are masked as `***` (finding S-7).

A quick look in PowerShell:

```powershell
Get-Content "C:\ProgramData\TrigunAeroOS\Logs\trigun-aeroos-20261217.clef" |
  ConvertFrom-Json | Where-Object { $_.'@l' -in 'Warning','Error','Fatal' } |
  Select-Object '@t','@l','@mt' | Format-Table -Wrap
```

## Common messages

| Message or symptom | Meaning | What to do |
|---|---|---|
| "Trigun AeroOS is already open on this computer, possibly by another Windows user" | Another copy, maybe in another Windows session, has the data folder open (ADR-0013) | Close the other copy (Task Manager → TrigunAeroOS on any user) |
| "…configuration is invalid" followed by setting names | `appsettings.json` has a wrong value | Fix the named setting, or reinstall to get the original file |
| "…could not open its database: … failed its integrity check" | The database file is damaged; the app has not changed it | Restore a backup (deployment guide, "Roll back", steps 3.1 to 3.4) |
| "Use a newer Trigun AeroOS build" | The database was updated by a newer version | Install that version again, or restore the pre-upgrade backup |
| "Only N MB free on the data drive" | Free space is under the warning level | Free space; recording stops cleanly if the disk fills |
| Flight shown as **Interrupted** or **Recovered** | The app or PC stopped during a recording | Nothing; samples that reached the disk are kept and counted |
| "N samples could not be recorded" or "Telemetry queues overflowed" | The PC could not keep up with the telemetry rate; the drops are counted and the flight is marked as having gaps | Close other heavy programs; report with logs if it continues |
| SmartScreen "Windows protected your PC" when installing | The installer is not signed yet (S-4) | Check the SHA-256 checksum, then More info → Run anyway |
| Setup says files are in use | The app is still running | Close the app on every user session and run setup again |

## Checking the installation

In PowerShell:

```powershell
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{F319B3E2-1290-4E69-9E2B-53045EFA5F24}_is1' |
  Select-Object DisplayName, DisplayVersion, InstallLocation
icacls C:\ProgramData\TrigunAeroOS
```

The permissions should show `NT AUTHORITY\SYSTEM:(OI)(CI)(F)`, `BUILTIN\Administrators:(OI)(CI)(F)` and `BUILTIN\Users:(OI)(CI)(M)` (names differ in other Windows languages). Running the setup file again repairs them.

## Starting with a clean data folder (testing only)

Close the app, rename `C:\ProgramData\TrigunAeroOS` to keep it, and start the app: it creates a new, empty data folder. Run setup again afterwards to put the permissions back on the new folder. Rename the old folder back to return to the earlier data.
