param(
  [string]$Version = "",
  [string]$Fnpack = ".codex-temp\fnpack-1.2.3-linux-amd64",
  [string]$OutputDirectory = "artifacts\fnpack-installfix"
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = (Get-Content -Raw 'VERSION').Trim() }
if ($Version -notmatch '^[0-9]\.[0-9]\.[0-9]$') { throw "Invalid release version (must be x.y.z with single digits): $Version" }
$syncScript = Join-Path (Get-Location) 'tools\sync-version.ps1'
if (Test-Path -LiteralPath $syncScript) { & $syncScript }
$source = (Resolve-Path 'fnos').Path
$fnpackExe = (Resolve-Path $Fnpack).Path
if ($fnpackExe.EndsWith('.exe', [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Root native files require Linux fnpack and a Linux staging filesystem; Windows fnpack is not permitted.'
}
$endpoint = docker context inspect --format '{{.Endpoints.docker.Host}}'
if ($LASTEXITCODE -ne 0 -or $endpoint -ne 'npipe:////./pipe/dockerDesktopLinuxEngine' -or $env:DOCKER_HOST) {
  throw 'Use the local Docker Desktop Linux context without a DOCKER_HOST override.'
}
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
  'cmd\media_auth_controller.py'
  'cmd\media-auth.compose.yaml'
  'config\privilege'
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
if ((Get-Content -Raw -Encoding utf8 (Join-Path $staging 'config\privilege') | ConvertFrom-Json).defaults.'run-as' -ne 'root') {
  throw 'Native media controller requires the approved root lifecycle declaration.'
}
if ((Get-Content -Raw -Encoding utf8 (Join-Path $staging 'cmd\media-auth.compose.yaml')) -cne
    (Get-Content -Raw -Encoding utf8 (Join-Path $staging 'app\docker\docker-compose.media-template.yaml'))) {
  throw 'Trusted native Compose template differs from release template.'
}
Write-Output 'PRE_FNPACK_APP_DOCKER_COMPOSE=PASS'
$fnpackWork = Join-Path (Get-Location) ("tmp\fnpack-work-{0}-{1}" -f $Version, (Get-Date -Format 'yyyyMMddHHmmssfff'))
New-Item -ItemType Directory -Path $fnpackWork | Out-Null
try {
  Push-Location $fnpackWork
  $linuxBuilder = (Resolve-Path (Join-Path $PSScriptRoot 'fnos-linux-package.sh')).Path
  docker run --rm --pull never --network none --read-only --cap-drop ALL --security-opt no-new-privileges `
    --tmpfs '/work:rw,exec,mode=755,size=1g' `
    --tmpfs '/tmp:rw,noexec,nosuid,mode=1777,size=1g' `
    --mount "type=bind,source=$staging,target=/source,readonly" `
    --mount "type=bind,source=$fnpackExe,target=/tool/fnpack,readonly" `
    --mount "type=bind,source=$linuxBuilder,target=/builder.sh,readonly" `
    --mount "type=bind,source=$fnpackWork,target=/output" `
    alpine:3.21 sh /builder.sh build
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
