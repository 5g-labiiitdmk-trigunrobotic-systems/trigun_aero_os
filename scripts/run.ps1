<#
.SYNOPSIS
    Starts the desktop shell in Development mode (Windows only).
    Development mode reads appsettings.Development.json and a local .env file.
#>
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot '_common.ps1')

$env:APP_ENVIRONMENT = 'Development'
Push-Location $RepoRoot
try {
    Invoke-Step 'Run (Development)' { dotnet run --project (Join-Path $RepoRoot 'src/TrigunAeroOS.Desktop/TrigunAeroOS.Desktop.csproj') }
} finally {
    Pop-Location
}
