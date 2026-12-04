<#
.SYNOPSIS
    Applies code formatting and analyzer style fixes, or verifies them with -Verify.
#>
[CmdletBinding()]
param(
    # Report differences and fail instead of changing files. CI uses this.
    [switch] $Verify
)

. (Join-Path $PSScriptRoot '_common.ps1')

$formatArgs = @('format', $Solution, '--severity', 'warn')
if ($Verify) { $formatArgs += '--verify-no-changes' }

Invoke-Step 'Format' { dotnet @formatArgs }
