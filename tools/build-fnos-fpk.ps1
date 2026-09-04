param(
  [string]$Version = "",
  [string]$Fnpack = ".codex-temp\fnpack.exe",
  [string]$OutputDirectory = "artifacts\fnpack-installfix"
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = (Get-Content -Raw 'VERSION').Trim() }
if ($Version -notmatch '^[0-9]\.[0-9]\.[0-9]$') { throw "Invalid release version (must be x.y.z with single digits): $Version" }
$syncScript = Join-Path (Get-Location) 'tools\sync-version.ps1'
if (Test-Path -LiteralPath $syncScript) { & $syncScript }
$source = (Resolve-Path 'fnos').Path
$fnpackExe = (Resolve-Path $Fnpack).Path
$outputRoot = Join-Path (Get-Location) $OutputDirectory
$staging = Join-Path (Get-Location) ("tmp\fnpack-staging-{0}-{1}" -f $Version, (Get-Date -Format 'yyyyMMddHHmmss'))
$output = Join-Path $outputRoot ("localmediamanager-{0}.fpk" -f $Version)

if (Test-Path -LiteralPath $staging) { throw "Staging already exists: $staging" }
if (Test-Path -LiteralPath $output) { throw "Output already exists: $output" }

New-Item -ItemType Directory -Path $staging | Out-Null
New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
Copy-Item -Path (Join-Path $source '*') -Destination $staging -Recurse -Force

$required = @(
  'app\docker\docker-compose.yaml'
)
foreach ($relativePath in $required) {
  $candidate = Join-Path $staging $relativePath
  if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
    throw "PRE_FNPACK_REQUIRED_FILE_MISSING: $candidate"
  }
  if ((Get-Item -LiteralPath $candidate).Length -eq 0) {
    throw "PRE_FNPACK_REQUIRED_FILE_EMPTY: $candidate"
  }
}

Write-Output "FNPACK_WORKING_DIRECTORY=$staging"
Write-Output 'PRE_FNPACK_APP_DOCKER_COMPOSE=PASS'
$fnpackWork = Join-Path (Get-Location) ("tmp\fnpack-work-{0}-{1}" -f $Version, (Get-Date -Format 'yyyyMMddHHmmssfff'))
New-Item -ItemType Directory -Path $fnpackWork | Out-Null
try {
  Push-Location $fnpackWork
  & $fnpackExe build --directory $staging
  if ($LASTEXITCODE -ne 0) { throw 'fnpack build failed' }
  $built = Join-Path $fnpackWork 'localmediamanager.fpk'
  if (-not (Test-Path -LiteralPath $built -PathType Leaf)) {
    throw "fnpack output not found: $built"
  }
  Move-Item -LiteralPath $built -Destination $output
}
finally {
  Pop-Location
  if (Test-Path -LiteralPath $fnpackWork) { Remove-Item -LiteralPath $fnpackWork -Recurse -Force }
}
Write-Output "FINAL_FPK=$output"
