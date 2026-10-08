[CmdletBinding()]
param(
    [string]$TestRoot,
    [string]$TempRoot,
    [switch]$KeepFixture
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'tools\LocalMediaManager.PerformanceHarness\LocalMediaManager.PerformanceHarness.csproj'
$arguments = @('run', '--project', $project, '-c', 'Release', '--', '--smoke')
if ($TestRoot) { $arguments += @('--test-root', $TestRoot) }
if ($TempRoot) { $arguments += @('--temp-root', $TempRoot) }
if ($KeepFixture) { $arguments += '--keep-fixture' }
& dotnet @arguments
exit $LASTEXITCODE
