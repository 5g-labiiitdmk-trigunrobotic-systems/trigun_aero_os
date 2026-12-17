<#
.SYNOPSIS
    Installer acceptance test on a Windows machine (Phase 9, ADR-0016): clean install, start,
    offline start, upgrade, rollback, uninstall and reinstall. Changes the machine: run it only
    on a disposable machine such as a CI runner. Needs administrator rights.
.DESCRIPTION
    -PreviousInstaller is installed first and -Installer is the upgrade. On the first release there
    is no earlier installer, so CI passes a second build of the same code with another version label;
    the test still proves in-place upgrade, data retention and the uninstall entry.

    -HideDotnet renames the machine's .NET installation for the duration of the test, so the app must
    start with only what the installer put on the machine ("starts without developer tools").
.EXAMPLE
    ./scripts/test-install.ps1 -PreviousInstaller old-setup.exe -Installer new-setup.exe -HideDotnet
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Installer,
    [Parameter(Mandatory)][string] $PreviousInstaller,
    [switch] $HideDotnet,
    [string] $LogDirectory = (Join-Path ([IO.Path]::GetTempPath()) 'trigun-install-test')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$AppId = '{F319B3E2-1290-4E69-9E2B-53045EFA5F24}_is1'
$UninstallKey = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$AppId"
$InstallDir = Join-Path $env:ProgramFiles 'Trigun AeroOS'
$AppExe = Join-Path $InstallDir 'TrigunAeroOS.exe'
$DataRoot = Join-Path $env:ProgramData 'TrigunAeroOS'
$Database = Join-Path $DataRoot 'Data\trigun-aeroos.db'
$Shortcut = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Trigun AeroOS.lnk'
$UsersSid = 'S-1-5-32-545'
$DotnetDir = Join-Path $env:ProgramFiles 'dotnet'
$HiddenDotnetDir = Join-Path $env:ProgramFiles 'dotnet.hidden-by-install-test'

$results = [System.Collections.Generic.List[object]]::new()
New-Item -ItemType Directory -Force -Path $LogDirectory | Out-Null

Add-Type -Namespace TrigunTest -Name Native -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)]
public static extern int GetClassName(System.IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);
'@

function Assert-True([bool] $condition, [string] $message) {
    if (-not $condition) { throw "FAILED: $message" }
    Write-Host "  ok  $message"
}

function Invoke-Check([string] $name, [scriptblock] $body) {
    Write-Host "==> $name" -ForegroundColor Cyan
    $watch = [Diagnostics.Stopwatch]::StartNew()
    & $body
    $results.Add([pscustomobject]@{ Check = $name; Result = 'Passed'; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1) })
}

function Get-VersionLabel([string] $setupPath) {
    # TrigunAeroOS-<version>-win-x64-setup.exe
    ([IO.Path]::GetFileName($setupPath)) -replace '^TrigunAeroOS-', '' -replace '-win-x64-setup\.exe$', ''
}

function Install-Trigun([string] $setupPath, [string] $label) {
    $log = Join-Path $LogDirectory "setup-$label.log"
    $p = Start-Process -FilePath $setupPath -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -Wait -PassThru
    Assert-True ($p.ExitCode -eq 0) "setup $label exited with 0 (was $($p.ExitCode); log $log)"
}

function Uninstall-Trigun([string] $label) {
    $entry = Get-ItemProperty $UninstallKey
    $uninstaller = $entry.UninstallString.Trim('"')
    $log = Join-Path $LogDirectory "uninstall-$label.log"
    $p = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -Wait -PassThru
    Assert-True ($p.ExitCode -eq 0) "uninstaller exited with 0 (was $($p.ExitCode); log $log)"
    # The uninstaller copies itself to a temp folder and finishes there; wait for the entry to go.
    $deadline = (Get-Date).AddSeconds(60)
    while ((Test-Path $UninstallKey) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
}

function Assert-Installed([string] $expectedVersion) {
    Assert-True (Test-Path $AppExe) "TrigunAeroOS.exe is in $InstallDir"
    Assert-True (Test-Path (Join-Path $InstallDir 'AdminTool\TrigunAeroOS.AdminTool.exe')) 'AdminTool is installed'
    Assert-True (Test-Path (Join-Path $InstallDir 'Licenses\THIRD-PARTY-NOTICES.txt')) 'third-party notices are installed'
    Assert-True (-not (Test-Path (Join-Path $InstallDir 'appsettings.Development.json'))) 'development settings are not installed'
    Assert-True (@(Get-ChildItem $InstallDir -Recurse -Filter '*.pdb').Count -eq 0) 'no debug symbols are installed'
    Assert-True (Test-Path $Shortcut) 'Start menu shortcut exists'
    $entry = Get-ItemProperty $UninstallKey
    Assert-True ($entry.DisplayVersion -eq $expectedVersion) "uninstall entry shows version $expectedVersion (was $($entry.DisplayVersion))"
    $entries = @(Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall' |
        Where-Object { $_.GetValue('DisplayName') -eq 'Trigun AeroOS' })
    Assert-True ($entries.Count -eq 1) "exactly one 'Trigun AeroOS' in Installed apps (found $($entries.Count))"
    $productVersion = (Get-Item $AppExe).VersionInfo.ProductVersion
    Assert-True ($productVersion.StartsWith($expectedVersion)) "TrigunAeroOS.exe reports version $expectedVersion (was $productVersion)"
}

function Get-RuleFor([System.Security.AccessControl.FileSystemSecurity] $acl, [string] $sid) {
    @($acl.Access | Where-Object {
        $ruleSid = try { $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value } catch { '' }
        $ruleSid -eq $sid -and $_.AccessControlType -eq 'Allow' -and
        ($_.InheritanceFlags -band [Security.AccessControl.InheritanceFlags]::ObjectInherit) -and
        ($_.InheritanceFlags -band [Security.AccessControl.InheritanceFlags]::ContainerInherit)
    })
}

function Assert-DataFolderShared {
    Assert-True (Test-Path $DataRoot) "data folder $DataRoot exists"
    $acl = Get-Acl $DataRoot
    Assert-True $acl.AreAccessRulesProtected 'data folder does not inherit ProgramData permissions'
    $modify = [Security.AccessControl.FileSystemRights]::Modify
    $full = [Security.AccessControl.FileSystemRights]::FullControl
    foreach ($pair in @(@('S-1-5-18', $full, 'SYSTEM'), @('S-1-5-32-544', $full, 'Administrators'), @($UsersSid, $modify, 'Users'))) {
        $rules = Get-RuleFor $acl $pair[0]
        $granted = $rules | Where-Object { ($_.FileSystemRights -band $pair[1]) -eq $pair[1] }
        Assert-True ([bool]$granted) "$($pair[2]) have $($pair[1]) on the data folder and everything in it"
    }
    $others = @($acl.Access | Where-Object {
        $ruleSid = try { $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value } catch { $_.IdentityReference.Value }
        $ruleSid -notin @('S-1-5-18', 'S-1-5-32-544', $UsersSid)
    })
    Assert-True ($others.Count -eq 0) "no other accounts have access (found: $((@($others | ForEach-Object { $_.IdentityReference.Value }) | Select-Object -Unique) -join ', '))"
    # Files created before the installer set the permissions follow the folder too.
    Get-ChildItem $DataRoot -Recurse -Force -Directory | Select-Object -First 50 | ForEach-Object {
        Assert-True ([bool](Get-RuleFor (Get-Acl $_.FullName) $UsersSid)) "Users can modify $($_.FullName)"
    }
}

function Start-TrigunAndCheck([string] $label) {
    Assert-True (-not (Get-Process -Name 'TrigunAeroOS' -ErrorAction SilentlyContinue)) 'no copy of the app is running before start'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath $AppExe -WorkingDirectory $InstallDir -PassThru
    try {
        $className = ''
        $deadline = (Get-Date).AddSeconds(90)
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 500
            $p.Refresh()
            if ($p.HasExited) { break }
            if ($p.MainWindowHandle -ne [IntPtr]::Zero) {
                $sb = [Text.StringBuilder]::new(256)
                [void][TrigunTest.Native]::GetClassName($p.MainWindowHandle, $sb, $sb.Capacity)
                $className = $sb.ToString()
                # #32770 is a message box: the app shows one only when start-up fails.
                if ($className -ne '#32770' -and $p.MainWindowTitle -like 'Trigun AeroOS*') { break }
            }
        }
        Assert-True (-not $p.HasExited) "app is still running ($label)"
        Assert-True ($className -ne '#32770') "no start-up error box ($label; window title '$($p.MainWindowTitle)')"
        Assert-True ($p.MainWindowTitle -like 'Trigun AeroOS*') "main window is open ($label) after $($watch.ElapsedMilliseconds) ms"
        # Let start-up work (migrations, recovery scan, first log flush) finish.
        Start-Sleep -Seconds 5
        Assert-True (Test-Path $Database) 'database exists in the shared data folder'
    } finally {
        if (-not $p.HasExited) {
            [void]$p.CloseMainWindow()
            if (-not $p.WaitForExit(30000)) { $p.Kill(); $p.WaitForExit() }
        }
    }

    $logs = @(Get-ChildItem (Join-Path $DataRoot 'Logs') -Filter '*.clef' -ErrorAction SilentlyContinue)
    Assert-True ($logs.Count -ge 1) "log files are written to $DataRoot\Logs"
    $fatal = $logs | Select-String -Pattern '"@l":"Fatal"' -SimpleMatch -ErrorAction SilentlyContinue
    Assert-True (-not $fatal) 'no fatal log entries'
}

$previousVersion = Get-VersionLabel $PreviousInstaller
$version = Get-VersionLabel $Installer
Write-Host "Previous installer: $previousVersion; installer under test: $version"

Assert-True ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) 'running as administrator'
Assert-True (-not (Test-Path $UninstallKey)) 'Trigun AeroOS is not installed yet (clean machine)'
if (Test-Path $DataRoot) { Remove-Item $DataRoot -Recurse -Force }

$firewallRule = 'Trigun AeroOS install test: block network'
try {
    if ($HideDotnet) {
        Invoke-Check 'Remove developer tools (.NET) from the machine' {
            if (Test-Path $DotnetDir) { Rename-Item $DotnetDir $HiddenDotnetDir }
            $env:PATH = ($env:PATH -split ';' | Where-Object { $_ -notlike '*\dotnet*' }) -join ';'
            Remove-Item Env:DOTNET_ROOT -ErrorAction SilentlyContinue
            Assert-True (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) 'dotnet is no longer on this machine'
        }
    }

    Invoke-Check "Clean install of $previousVersion" {
        Install-Trigun $PreviousInstaller 'clean'
        Assert-Installed $previousVersion
        Assert-DataFolderShared
    }

    Invoke-Check 'First start creates the database and logs' {
        Start-TrigunAndCheck 'first start'
        Set-Content -Path (Join-Path $DataRoot 'Media\install-test-marker.txt') -Value 'kept across upgrade and uninstall'
    }

    Invoke-Check "Upgrade to $version keeps the data" {
        Install-Trigun $Installer 'upgrade'
        Assert-Installed $version
        Assert-DataFolderShared
        Assert-True (Test-Path (Join-Path $DataRoot 'Media\install-test-marker.txt')) 'files in the data folder survived the upgrade'
        Start-TrigunAndCheck 'after upgrade'
    }

    Invoke-Check 'Starts with all network access blocked (offline)' {
        New-NetFirewallRule -DisplayName $firewallRule -Direction Outbound -Program $AppExe -Action Block | Out-Null
        New-NetFirewallRule -DisplayName $firewallRule -Direction Inbound -Program $AppExe -Action Block | Out-Null
        Start-TrigunAndCheck 'offline'
        Remove-NetFirewallRule -DisplayName $firewallRule
    }

    Invoke-Check "Roll back to $previousVersion" {
        Install-Trigun $PreviousInstaller 'rollback'
        Assert-Installed $previousVersion
        Start-TrigunAndCheck 'after rollback'
    }

    Invoke-Check 'Uninstall removes the program and keeps the data' {
        Uninstall-Trigun 'first'
        Assert-True (-not (Test-Path $UninstallKey)) 'uninstall entry removed'
        Assert-True (-not (Test-Path $AppExe)) 'program files removed'
        Assert-True (-not (Test-Path $Shortcut)) 'Start menu shortcut removed'
        Assert-True (Test-Path $Database) 'database kept'
        Assert-True (Test-Path (Join-Path $DataRoot 'Media\install-test-marker.txt')) 'data folder contents kept'
    }

    Invoke-Check "Reinstall $version finds the kept data" {
        Install-Trigun $Installer 'reinstall'
        Assert-Installed $version
        Start-TrigunAndCheck 'after reinstall'
        Uninstall-Trigun 'final'
        Assert-True (-not (Test-Path $UninstallKey)) 'uninstalled again'
    }
} finally {
    Remove-NetFirewallRule -DisplayName $firewallRule -ErrorAction SilentlyContinue
    Get-Process -Name 'TrigunAeroOS' -ErrorAction SilentlyContinue | Stop-Process -Force
    if (Test-Path $HiddenDotnetDir) { Rename-Item $HiddenDotnetDir $DotnetDir }
    # Keep the app's own logs with the setup logs, for the CI artifact.
    if (Test-Path (Join-Path $DataRoot 'Logs')) {
        Copy-Item (Join-Path $DataRoot 'Logs') (Join-Path $LogDirectory 'app-logs') -Recurse -Force -ErrorAction SilentlyContinue
    }
    $results | Format-Table -AutoSize | Out-String | Write-Host
}

Write-Host "All installer checks passed ($($results.Count) groups)." -ForegroundColor Green
