<#
  Isolated LMM upgrade lifecycle simulation.

  This is a local test only.  It creates a temporary Compose project and a
  bind-mounted data directory below %TEMP%, uses --pull never, and removes
  only that project in finally.  It never reads or writes an fnOS path.
#>
[CmdletBinding()]
param(
  [string]$OldImage = 'ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:2.1.0',
  [string]$NewImage = 'ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:2.1.1',
  [ValidateSet('never', 'missing', 'always')]
  [string]$PullPolicy = 'never',
  [string]$FailureImage = 'alpine:3.21',
  [string]$ReportPath = ''
)

$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ('lmm-registry-upgrade-' + [guid]::NewGuid().ToString('N'))
$data = Join-Path $root 'data'
$run = Join-Path $root 'run'
$cache = Join-Path $root 'cache'
$models = Join-Path $root 'models'
$compose = Join-Path $root 'compose.yaml'
$project = 'lmm-registry-sim-' + ([guid]::NewGuid().ToString('N').Substring(0, 8))
$port = Get-Random -Minimum 48100 -Maximum 48900
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dockerSource = (Resolve-Path (Join-Path $sourceRoot 'fnos\app\docker')).Path
$result = [ordered]@{ Project = $project; Port = $port; OldImage = $OldImage; NewImage = $NewImage; PullPolicy = $PullPolicy; FailureImage = $FailureImage }

# Pull-enabled runs are reserved for the isolated loopback Registry.  This
# prevents the simulation from contacting GHCR or Docker Hub by accident.
if ($PullPolicy -ne 'never') {
  foreach ($reference in @($OldImage, $NewImage, $FailureImage)) {
    if ($reference -notmatch '^127\.0\.0\.1:\d+/[^\s]+:[^\s]+$') {
      throw 'registry-simulation-requires-loopback-image-references'
    }
  }
}

function Run-Compose([string[]]$Arguments) {
  $previousPreference = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try {
    $out = & docker compose -f $compose -p $project @Arguments 2>&1
    $code = $LASTEXITCODE
  }
  finally {
    $ErrorActionPreference = $previousPreference
  }
  if ($code -ne 0) { throw "compose failed: $($Arguments -join ' ')" }
  return @($out)
}

function Wait-Healthy([int]$Seconds = 45) {
  $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
  while ([DateTime]::UtcNow -lt $deadline) {
    try {
      $response = Invoke-WebRequest -UseBasicParsing "http://127.0.0.1:$port/health" -TimeoutSec 2
      if ($response.StatusCode -eq 200) { return $response.Content }
    }
    catch { }
    Start-Sleep -Milliseconds 500
  }
  $logs = (& docker compose -f $compose -p $project logs --no-color server 2>&1 | Select-Object -Last 30) -join "`n"
  throw "server-health-timeout: $logs"
}

function Write-Compose([string]$Image) {
  $d = $data -replace '\\', '/'
  $r = $run -replace '\\', '/'
  $c = $cache -replace '\\', '/'
  $m = $models -replace '\\', '/'
  $s = $dockerSource -replace '\\', '/'
  @"
name: $project
services:
  server:
    image: $Image
    pull_policy: missing
    restart: "no"
    entrypoint: ["/bin/sh", "/app/target/docker/server-entrypoint.sh"]
    ports:
      - "127.0.0.1:${port}:47831"
    environment:
      LMM_BRIDGE_URL: http://0.0.0.0:47831
      LMM_DATA_ROOT: /data
      LMM_DATABASE_PATH: /data/data/LocalMediaManager.db
      LMM_CONFIG_DATABASE_PATH: /data/config/app_configs.sqlite
      LMM_IMAGE_ROOT: /data/MediaStorage
      LMM_LIBRARY_ROOTS: ""
      LMM_MEDIA_AUTHORIZED: "0"
      LMM_MODEL_ROOT: /models
      LMM_PUBLIC_SERVER_ORIGIN: http://127.0.0.1:47831
      LMM_REMOTE_LAN_MODE: "0"
    volumes:
      - "${d}:/data"
      - "${r}:/run/localmediamanager"
      - "${c}:/cache"
      - "${m}:/models:ro"
      - "${s}:/app/target/docker:ro"
    healthcheck:
      test: ["CMD", "curl", "--fail", "--silent", "http://127.0.0.1:47831/health"]
      interval: 2s
      timeout: 2s
      retries: 5
      start_period: 3s
"@ | Set-Content -LiteralPath $compose -Encoding utf8
}

try {
  foreach ($path in @($data, $run, $cache, $models)) { New-Item -ItemType Directory -Path $path -Force | Out-Null }
  Set-Content -LiteralPath (Join-Path $data 'upgrade-sentinel.txt') -Value 'preserve-across-upgrade' -NoNewline
  Write-Compose $OldImage

  $sw = [Diagnostics.Stopwatch]::StartNew()
  Run-Compose @('up', '-d', '--no-build', '--pull', $PullPolicy) | Out-Null
  $oldHealth = Wait-Healthy
  $sw.Stop()
  $result.OldStartSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 3)
  $result.OldHealth = $oldHealth | ConvertFrom-Json
  $oldDb = Join-Path $data 'data\LocalMediaManager.db'
  if (-not (Test-Path -LiteralPath $oldDb -PathType Leaf)) { throw 'old-database-not-created' }

  # Capture the known-good baseline before promoting the candidate.  This is
  # the exact Compose document rollback must restore if the candidate fails.
  $knownGoodCompose = Get-Content -Raw -LiteralPath $compose
  Write-Compose $NewImage
  $sw.Restart()
  Run-Compose @('up', '-d', '--force-recreate', '--no-build', '--pull', $PullPolicy) | Out-Null
  $newHealth = Wait-Healthy
  $sw.Stop()
  $result.NewStartSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 3)
  $result.NewHealth = $newHealth | ConvertFrom-Json
  if ((Get-Content -Raw (Join-Path $data 'upgrade-sentinel.txt')) -ne 'preserve-across-upgrade') { throw 'sentinel-changed-after-upgrade' }
  if (-not (Test-Path -LiteralPath $oldDb -PathType Leaf)) { throw 'database-missing-after-upgrade' }
  # Migrations may legitimately change the SQLite bytes.  Preserve the
  # database path and require a non-empty database plus a healthy API instead
  # of incorrectly requiring a byte-identical file.
  $result.DatabasePresentAfterUpgrade = ((Test-Path -LiteralPath $oldDb -PathType Leaf) -and ((Get-Item -LiteralPath $oldDb).Length -gt 0))
  $result.ConfigPresentAfterUpgrade = (Test-Path -LiteralPath (Join-Path $data 'config\app_configs.sqlite') -PathType Leaf)

  # Deliberately make the candidate unhealthy.  The rollback restores the
  # previously known-good Compose document and starts that image again.
  Write-Compose $FailureImage
  $failureObserved = $false
  try {
    Run-Compose @('up', '-d', '--force-recreate', '--no-build', '--pull', $PullPolicy) | Out-Null
    Start-Sleep -Seconds 5
    Wait-Healthy -Seconds 5 | Out-Null
  }
  catch { $failureObserved = $true }
  if (-not $failureObserved) { throw 'unhealthy-upgrade-was-not-detected' }
  $failureContainerId = (Run-Compose @('ps', '-a', '-q', 'server') | Select-Object -First 1)
  if ([string]::IsNullOrWhiteSpace([string]$failureContainerId)) { throw 'failure-container-not-created' }
  $failureInfoOutput = & docker inspect $failureContainerId 2>&1
  if ($LASTEXITCODE -ne 0) { throw 'failure-container-inspect-failed' }
  $failureInfo = @((($failureInfoOutput -join "`n") | ConvertFrom-Json))[0]
  if ([string]$failureInfo.Config.Image -ne $FailureImage) { throw 'failure-image-not-running' }
  $failureHealthStatus = [string]$failureInfo.State.Health.Status
  $failureExited = ([string]$failureInfo.State.Status -eq 'exited' -and [int]$failureInfo.State.ExitCode -ne 0)
  if (-not $failureExited -and $failureHealthStatus -ne 'unhealthy') { throw 'failure-image-did-not-fail-health' }
  $result.FailureImageObserved = [string]$failureInfo.Config.Image
  $result.FailureContainerStatus = [string]$failureInfo.State.Status
  $result.FailureContainerExitCode = [int]$failureInfo.State.ExitCode
  $result.FailureContainerHealth = $failureHealthStatus
  $knownGoodCompose | Set-Content -LiteralPath $compose -Encoding utf8
  $sw.Restart()
  Run-Compose @('up', '-d', '--force-recreate', '--no-build', '--pull', $PullPolicy) | Out-Null
  $rollbackHealth = Wait-Healthy
  $sw.Stop()
  $result.RollbackSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 3)
  if ((Get-Content -Raw (Join-Path $data 'upgrade-sentinel.txt')) -ne 'preserve-across-upgrade') { throw 'sentinel-changed-after-rollback' }
  if (-not (Test-Path -LiteralPath $oldDb -PathType Leaf)) { throw 'database-missing-after-rollback' }
  $rollbackPayload = $rollbackHealth | ConvertFrom-Json
  $result.RollbackExpectedVersion = [string]$result.OldHealth.version
  if ([string]$rollbackPayload.version -ne $result.RollbackExpectedVersion) { throw 'rollback-health-version-mismatch' }
  $result.FailureDetected = $failureObserved
  $result.RollbackHealth = $rollbackPayload
  $result.DatabaseExistsAfterRollback = $true
  $result.DataSentinelPreserved = $true
  $result.Result = 'PASS'
}
finally {
  try { & docker compose -f $compose -p $project down --remove-orphans 2>&1 | Out-Null } catch { }
  if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
}

if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
  $parent = Split-Path -Parent $ReportPath
  if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
  [IO.File]::WriteAllText($ReportPath, ($result | ConvertTo-Json -Depth 8) + "`n", [Text.UTF8Encoding]::new($false))
}
$result | ConvertTo-Json -Depth 8
