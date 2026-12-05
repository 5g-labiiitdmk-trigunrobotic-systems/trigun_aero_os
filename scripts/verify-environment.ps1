<#
.SYNOPSIS
    Checks that this machine can build and run Trigun AeroOS, and that no local
    secret files are staged for commit. Read-only: it changes nothing.
#>
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot '_common.ps1')

$failures = [System.Collections.Generic.List[string]]::new()

# .NET SDK matching global.json
$globalJson = Get-Content (Join-Path $RepoRoot 'global.json') -Raw | ConvertFrom-Json
$required = [version]$globalJson.sdk.version
$sdks = @(dotnet --list-sdks 2>$null | ForEach-Object { [version](($_ -split ' ')[0] -replace '-.*$', '') })
$match = $sdks | Where-Object { $_.Major -eq $required.Major -and $_.Minor -eq $required.Minor -and $_ -ge $required }
if (-not $match) {
    $failures.Add(".NET SDK $($required.Major).$($required.Minor) (>= $required) is required. Install it from https://dotnet.microsoft.com/download.")
} else {
    Write-Host "OK   .NET SDK $(($match | Sort-Object -Descending | Select-Object -First 1))"
}

# Windows is required to run the desktop shell (building elsewhere is fine).
if ($IsWindows -or $env:OS -eq 'Windows_NT') {
    $build = [Environment]::OSVersion.Version.Build
    Write-Host "OK   Windows build $build"
} else {
    Write-Warning 'Not on Windows: the solution builds and non-UI tests run, but the WPF shell cannot start here.'
}

# Git hygiene: secret-like files must never be tracked or staged.
if (Get-Command git -ErrorAction SilentlyContinue) {
    Push-Location $RepoRoot
    try {
        $tracked = git ls-files --cached -- '.env' '*.pfx' '*.p12' '*.key' '*.pem' '*.snk' 2>$null
        if ($tracked) {
            $failures.Add("Secret-like files are tracked by Git: $($tracked -join ', '). Remove them from the index and rotate any exposed secret.")
        } else {
            Write-Host 'OK   No secret-like files tracked by Git'
        }

        if (Test-Path (Join-Path $RepoRoot '.env')) {
            git check-ignore -q .env
            if ($LASTEXITCODE -ne 0) {
                $failures.Add('.env exists but is not ignored by Git.')
            }
        }
        $global:LASTEXITCODE = 0
    } finally {
        Pop-Location
    }
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Host "FAIL $_" -ForegroundColor Red }
    exit 1
}

Write-Host 'Environment looks good.' -ForegroundColor Green
