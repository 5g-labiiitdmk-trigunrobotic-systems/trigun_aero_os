<#
.SYNOPSIS
    Builds the Windows installer: a self-contained release publish of the app and the AdminTool,
    optional code signing, then Inno Setup. Phase 9, ADR-0016.
.DESCRIPTION
    Output: artifacts/installer/TrigunAeroOS-<version>-win-x64-setup.exe and SHA256SUMS.txt.

    Signing happens only when a code-signing certificate is supplied through two environment
    variables (CI secrets, never files in the repository):
      TRIGUN_SIGN_PFX_BASE64    the .pfx file, base64-encoded
      TRIGUN_SIGN_PFX_PASSWORD  its password
    Optional: TRIGUN_SIGN_TIMESTAMP_URL (default http://timestamp.digicert.com).
    Without them the installer is built unsigned and the script says so.

    Needs Inno Setup 6 (ISCC.exe). CI installs it with Chocolatey.
.EXAMPLE
    ./scripts/package.ps1 -Version 0.9.0-rc.1
#>
[CmdletBinding()]
param(
    # Full version shown to users, for example 0.9.0 or 0.9.0-rc.1. Defaults to <Version> in Directory.Build.props.
    [string] $Version,

    # Require a signed installer (release builds that must not ship unsigned).
    [switch] $RequireSigning
)

. (Join-Path $PSScriptRoot '_common.ps1')

$props = [xml](Get-Content (Join-Path $RepoRoot 'Directory.Build.props') -Raw)
$propsVersion = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $Version) { $Version = $propsVersion }
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') {
    throw "Version '$Version' is not of the form 1.2.3 or 1.2.3-label."
}
$numericVersion = $Version -replace '-.*$', ''
if ($numericVersion -ne $propsVersion) {
    throw "Version '$Version' does not match <Version>$propsVersion</Version> in Directory.Build.props. Change the props file first."
}

$artifacts = Join-Path $RepoRoot 'artifacts'
$publishDir = Join-Path $artifacts 'publish/app'
$installerDir = Join-Path $artifacts 'installer'
foreach ($dir in @($publishDir, $installerDir)) {
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
}
New-Item -ItemType Directory -Force -Path $installerDir | Out-Null

$publishArgs = @('--configuration', 'Release', '--runtime', 'win-x64', '--self-contained', 'true', "-p:InformationalVersion=$Version")
Invoke-Step 'Publish Trigun AeroOS (self-contained, win-x64)' {
    dotnet publish (Join-Path $RepoRoot 'src/TrigunAeroOS.Desktop/TrigunAeroOS.Desktop.csproj') @publishArgs --output $publishDir
}
Invoke-Step 'Publish AdminTool (self-contained, win-x64)' {
    dotnet publish (Join-Path $RepoRoot 'src/TrigunAeroOS.AdminTool/TrigunAeroOS.AdminTool.csproj') @publishArgs --output (Join-Path $publishDir 'AdminTool')
}

# --- Optional code signing -------------------------------------------------------------------
$signing = [bool]($env:TRIGUN_SIGN_PFX_BASE64 -and $env:TRIGUN_SIGN_PFX_PASSWORD)
if ($RequireSigning -and -not $signing) {
    throw 'Signing is required but TRIGUN_SIGN_PFX_BASE64 / TRIGUN_SIGN_PFX_PASSWORD are not set.'
}

$pfxPath = $null
$signTool = $null
$timestampUrl = if ($env:TRIGUN_SIGN_TIMESTAMP_URL) { $env:TRIGUN_SIGN_TIMESTAMP_URL } else { 'http://timestamp.digicert.com' }

try {
    if ($signing) {
        $signTool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName | Select-Object -Last 1 -ExpandProperty FullName
        if (-not $signTool) { throw 'signtool.exe (Windows SDK) was not found.' }

        $pfxPath = Join-Path ([IO.Path]::GetTempPath()) ("trigun-sign-" + [guid]::NewGuid() + '.pfx')
        [IO.File]::WriteAllBytes($pfxPath, [Convert]::FromBase64String($env:TRIGUN_SIGN_PFX_BASE64))

        # Our own binaries only; Microsoft's runtime files are already signed by Microsoft.
        $ownFiles = Get-ChildItem $publishDir -Recurse -File -Include 'TrigunAeroOS*.exe', 'TrigunAeroOS*.dll'
        Invoke-Step "Sign $($ownFiles.Count) Trigun AeroOS binaries" {
            & $signTool sign /f $pfxPath /p $env:TRIGUN_SIGN_PFX_PASSWORD /fd SHA256 /tr $timestampUrl /td SHA256 @($ownFiles.FullName)
        }
    } else {
        Write-Warning 'No code-signing certificate configured: building an UNSIGNED installer. Windows SmartScreen will warn when it runs.'
    }

    # --- Inno Setup ------------------------------------------------------------------------------
    $iscc = @(
        (Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) {
        throw 'Inno Setup 6 (ISCC.exe) was not found. Install it from https://jrsoftware.org/isdl.php or with "choco install innosetup".'
    }

    $isccArgs = @(
        "/DAppVersion=$Version",
        "/DNumericVersion=$numericVersion",
        "/DSourceDir=$publishDir",
        "/DOutputDir=$installerDir"
    )
    if ($signing) {
        $isccArgs += "/Strigunsign=`"$signTool`" sign /f `"$pfxPath`" /p `"$($env:TRIGUN_SIGN_PFX_PASSWORD)`" /fd SHA256 /tr $timestampUrl /td SHA256 `$f"
        $isccArgs += '/DSignToolName=trigunsign'
    }
    $isccArgs += (Join-Path $RepoRoot 'installer/TrigunAeroOS.iss')

    Invoke-Step "Build installer ($Version)" { & $iscc @isccArgs }
} finally {
    if ($pfxPath -and (Test-Path $pfxPath)) { Remove-Item $pfxPath -Force }
}

$setup = Get-ChildItem $installerDir -Filter '*-setup.exe' | Select-Object -First 1
if (-not $setup) { throw 'Inno Setup did not produce a setup file.' }

$setup | Get-FileHash -Algorithm SHA256 |
    ForEach-Object { "$($_.Hash.ToLowerInvariant())  $($setup.Name)" } |
    Set-Content (Join-Path $installerDir 'SHA256SUMS.txt') -Encoding ascii

$signature = Get-AuthenticodeSignature $setup.FullName
Write-Host "Installer: $($setup.FullName) ($([math]::Round($setup.Length / 1MB, 1)) MB)"
Write-Host "Signature: $($signature.Status)"
Get-Content (Join-Path $installerDir 'SHA256SUMS.txt') | Write-Host
