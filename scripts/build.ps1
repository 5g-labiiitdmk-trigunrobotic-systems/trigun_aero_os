<#
.SYNOPSIS
    Restores pinned packages and builds the solution. Warnings fail the build.
.EXAMPLE
    ./scripts/build.ps1 -Configuration Release
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    # Fail if packages.lock.json would change. CI always uses this.
    [switch] $Locked
)

. (Join-Path $PSScriptRoot '_common.ps1')

$restoreArgs = @('restore', $Solution)
if ($Locked) { $restoreArgs += '--locked-mode' }

Invoke-Step 'Restore' { dotnet @restoreArgs }
Invoke-Step "Build ($Configuration)" { dotnet build $Solution --configuration $Configuration --no-restore }
