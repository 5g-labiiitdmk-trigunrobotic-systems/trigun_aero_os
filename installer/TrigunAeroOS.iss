; Trigun AeroOS Windows installer (Phase 9, ADR-0016).
;
; Built by scripts/package.ps1 with Inno Setup 6. Example:
;   ISCC.exe /DAppVersion=0.9.0-rc.1 /DNumericVersion=0.9.0 /DSourceDir=<publish folder> installer\TrigunAeroOS.iss
;
; What it does:
; - Installs the self-contained app (no .NET install needed) to C:\Program Files\Trigun AeroOS.
; - Creates the shared data folder in ProgramData with explicit permissions: every local user
;   may change it (ADR-0007: one data folder shared by all users of the PC).
; - Never removes the data folder: uninstalling keeps missions, flights, logs and the database.
; - Upgrades and downgrades install in place because the AppId never changes.
;
; Do not change AppId. A new AppId would install a second copy beside the first.

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#ifndef NumericVersion
  #define NumericVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish\app"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

#define AppName "Trigun AeroOS"
#define AppExe "TrigunAeroOS.exe"
#define DataFolder "TrigunAeroOS"

[Setup]
AppId={{F319B3E2-1290-4E69-9E2B-53045EFA5F24}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Trigun Robotic Systems
VersionInfoVersion={#NumericVersion}
VersionInfoProductVersion={#NumericVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Program Files and the shared data folder both need administrator rights.
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 or later. The bundled .NET 10 runtime sets the exact supported builds.
MinVersion=10.0
OutputDir={#OutputDir}
OutputBaseFilename=TrigunAeroOS-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
; Ask Windows (Restart Manager) to close a running copy before files are replaced.
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
#ifdef SignToolName
; Only when a code-signing certificate is configured (scripts/package.ps1). Signs setup and uninstaller.
SignTool={#SignToolName}
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Debug symbols and the development settings file are left out of releases.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,appsettings.Development.json"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "THIRD-PARTY-NOTICES.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion

[Dirs]
; Shared data folder (ADR-0007). Kept on uninstall: it holds the operator's records.
Name: "{commonappdata}\{#DataFolder}"; Flags: uninsneveruninstall

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; Explicit permissions on the shared data folder (ADR-0016, security finding S-2), written as SIDs so
; they work in any Windows language. Inheritance from ProgramData is removed so its defaults (where
; only the creator may change a file) no longer apply; then:
;   SYSTEM (S-1-5-18) and Administrators (S-1-5-32-544): full control
;   Users (S-1-5-32-545): modify, so every local user can work with the shared data (ADR-0007)
; The rights apply to everything inside, including files that existed before.
Filename: "{sys}\icacls.exe"; Parameters: """{commonappdata}\{#DataFolder}"" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)M"; Flags: runhidden waituntilterminated; StatusMsg: "Setting permissions on the shared data folder..."
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
