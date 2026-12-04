<#
.SYNOPSIS
    Runs the automated tests. Builds first unless -NoBuild is given.
.EXAMPLE
    ./scripts/test.ps1 -Configuration Release -Filter "FullyQualifiedName~DotEnv"
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Debug',

    [switch] $NoBuild,

    # Optional dotnet test filter expression.
    [string] $Filter
)

. (Join-Path $PSScriptRoot '_common.ps1')

$resultsDir = Join-Path $RepoRoot 'TestResults'
$testArgs = @(
    'test', $Solution,
    '--configuration', $Configuration,
    '--logger', 'trx',
    '--results-directory', $resultsDir,
    '--collect', 'XPlat Code Coverage'
)
if ($NoBuild) { $testArgs += '--no-build' }
if ($Filter) { $testArgs += @('--filter', $Filter) }

Invoke-Step "Test ($Configuration)" { dotnet @testArgs }
