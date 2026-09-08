param(
  [Parameter(Mandatory = $true)]
  [string]$ServerImage
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$testRoot = Join-Path $env:TEMP ('lmm-media-auth-regression-' + [guid]::NewGuid().ToString('N'))
$dockerDir = Join-Path $testRoot 'app\docker'
$authorizedDir = Join-Path $testRoot 'authorized'
$dataDir = Join-Path $testRoot 'data'
$containerName = 'lmm-media-auth-regression'

function Invoke-Native([string]$Name, [scriptblock]$Command) {
  $global:LASTEXITCODE = 0
  & $Command
  if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE" }
}

function ConvertTo-BashPath([string]$Path) {
  $normalized = $Path.Replace('\', '/')
  if ($normalized -match '^[A-Za-z]:') { return '/mnt/' + $normalized.Substring(0, 1).ToLowerInvariant() + $normalized.Substring(2) }
  return $normalized
}

function Copy-Fixture([string]$Destination) {
  $targetRoot = Split-Path -Parent $Destination
  New-Item -ItemType Directory -Path $Destination -Force | Out-Null
  Copy-Item -LiteralPath (Join-Path $repoRoot 'fnos\app\docker\docker-compose.media-template.yaml') -Destination $Destination -Force
  Copy-Item -LiteralPath (Join-Path $repoRoot 'fnos\app\docker\render-media-compose.sh') -Destination $Destination -Force
  Copy-Item -LiteralPath (Join-Path $repoRoot 'fnos\app\authorization') -Destination (Join-Path $targetRoot 'authorization') -Recurse -Force
}

function Invoke-Render([string]$PhaseScript, [string]$AccessiblePath, [string]$TargetDockerDir = $dockerDir) {
  Copy-Fixture $TargetDockerDir
  $targetRoot = Split-Path -Parent $TargetDockerDir
  $phaseSource = Join-Path $repoRoot "fnos\cmd\$PhaseScript"
  $phaseTarget = Join-Path $testRoot $PhaseScript
  Copy-Item -LiteralPath $phaseSource -Destination $phaseTarget -Force
  $mounts = @('-v', "${targetRoot}:/app/target", '-v', "${phaseTarget}:/phase:ro")
  if ($AccessiblePath) { $mounts += @('-v', "${authorizedDir}:/authorized:ro") }
  $phaseArguments = if ($PhaseScript -eq 'main') { @('/phase', 'start') } else { @('/phase') }
  $arguments = @('run', '--rm') + $mounts + @('-e', "TRIM_DATA_ACCESSIBLE_PATHS=$AccessiblePath", '-e', 'TRIM_APPDEST=/app/target', '-e', 'TRIM_PKGTMP=/tmp/lmm-state', 'alpine:3.21', 'sh') + $phaseArguments
  Invoke-Native "$PhaseScript render" { docker @arguments }
}

function Read-MediaMount([string]$ComposePath) {
  $previousPkgVar = $env:TRIM_PKGVAR
  $previousAppDest = $env:TRIM_APPDEST
  try {
    $env:TRIM_PKGVAR = '/tmp/lmm-package'
    $env:TRIM_APPDEST = '/tmp/lmm-app'
    $json = docker compose -f $ComposePath config --format json
    if ($LASTEXITCODE -ne 0) { throw 'docker compose config failed' }
    $config = $json | ConvertFrom-Json
    return @($config.services.'localmediamanager-server'.volumes | Where-Object target -eq '/media')
  }
  finally {
    $env:TRIM_PKGVAR = $previousPkgVar
    $env:TRIM_APPDEST = $previousAppDest
  }
}

function Assert-NoAuthorization([string]$Name, [string]$ComposePath) {
  $mounts = @(Read-MediaMount $ComposePath)
  if ($mounts.Count -ne 0) { throw "$Name created a false /media mount" }
  $text = Get-Content -Raw -LiteralPath $ComposePath
  if ($text -notmatch 'LMM_MEDIA_AUTHORIZED:\s*"0"' -or $text -notmatch 'LMM_FNOS_MEDIA_HOST_PATH:\s*""') {
    throw "$Name did not preserve the explicit unauthorized state"
  }
  Write-Output "$Name=PASS"
}

function Assert-Authorized([string]$Name, [string]$ComposePath) {
  $mounts = @(Read-MediaMount $ComposePath)
  if ($mounts.Count -ne 1 -or $mounts[0].source -ne '/authorized' -or $mounts[0].target -ne '/media' -or -not $mounts[0].read_only) {
    throw "$Name did not produce /authorized -> /media read-only"
  }
  if ($mounts[0].bind.create_host_path -ne $false) { throw "$Name permits silent host-path creation" }
  Write-Output "$Name=PASS"
}

function Test-OfficialAuthorizationResolver {
  $bash = (Get-Command bash).Source
  $script = ConvertTo-BashPath (Resolve-Path (Join-Path $repoRoot 'tools\fnos-authorization-resolver-regression.sh')).Path
  & $bash $script
  if ($LASTEXITCODE -ne 0) { throw 'official authorization resolver regression failed' }
}

try {
  New-Item -ItemType Directory -Path (Join-Path $authorizedDir 'movie-folder'), $dataDir -Force | Out-Null

  Test-OfficialAuthorizationResolver

  Invoke-Render 'install_callback' ''
  Assert-NoAuthorization 'NEW_INSTALL_NO_AUTHORIZATION' (Join-Path $dockerDir 'docker-compose.yaml')

  Invoke-Render 'install_callback' '/authorized'
  Assert-Authorized 'NEW_INSTALL_AUTHORIZED' (Join-Path $dockerDir 'docker-compose.yaml')

  Invoke-Render 'upgrade_callback' '/authorized'
  Assert-Authorized 'IN_PLACE_UPGRADE' (Join-Path $dockerDir 'docker-compose.yaml')

  Invoke-Render 'config_callback' ''
  Assert-NoAuthorization 'DISABLE' (Join-Path $dockerDir 'docker-compose.yaml')
  Invoke-Render 'config_callback' '/authorized'
  Assert-Authorized 'DISABLE_ENABLE' (Join-Path $dockerDir 'docker-compose.yaml')

  Invoke-Render 'main' '/authorized'
  Assert-Authorized 'COMPOSE_REBUILD' (Join-Path $dockerDir 'docker-compose.yaml')

  $migratedDockerDir = Join-Path $testRoot 'migrated\docker'
  Invoke-Render 'main' '/authorized' $migratedDockerDir
  Assert-Authorized 'DOCKER_STORAGE_MIGRATION_REBUILD' (Join-Path $migratedDockerDir 'docker-compose.yaml')

  docker rm -f $containerName 2>$null | Out-Null
  $token = 'media-authorization-regression-token'
  $runArgs = @(
    'run', '-d', '--name', $containerName,
    '-p', '127.0.0.1::47831',
    '-e', 'LMM_DATA_ROOT=/data',
    '-e', "LMM_BRIDGE_TOKEN=$token",
    '-e', 'LMM_LIBRARY_ROOT=/media',
    '-e', 'LMM_FNOS_MEDIA_HOST_PATH=/authorized',
    '-e', 'LMM_MEDIA_AUTHORIZED=1',
    '--mount', "type=bind,source=$dataDir,target=/data",
    '--mount', "type=bind,source=$authorizedDir,target=/media,readonly",
    '--tmpfs', '/models', '--tmpfs', '/cache',
    $ServerImage
  )
  Invoke-Native 'authorized Server start' { docker @runArgs | Out-Null }
  $binding = docker port $containerName 47831/tcp
  $port = [int]($binding -replace '^.*:','')
  $ready = $false
  for ($attempt = 0; $attempt -lt 40; $attempt++) {
    try {
      $health = Invoke-WebRequest -UseBasicParsing -Uri "http://127.0.0.1:$port/health" -TimeoutSec 2
      if ($health.StatusCode -eq 200) { $ready = $true; break }
    } catch { Start-Sleep -Milliseconds 500 }
  }
  if (-not $ready) { throw 'authorized Server did not become healthy' }
  $inspect = docker inspect $containerName | ConvertFrom-Json
  $actual = @($inspect[0].Mounts | Where-Object Destination -eq '/media')
  if ($actual.Count -ne 1 -or $actual[0].RW -ne $false) { throw 'actual Docker /media mount is not read-only' }
  if (-not ([string]$actual[0].Source).Equals((Resolve-Path $authorizedDir).Path, [StringComparison]::OrdinalIgnoreCase)) {
    throw "actual Docker /media source mismatch: $($actual[0].Source)"
  }
  $listing = Invoke-RestMethod -Uri "http://127.0.0.1:$port/api/media-directories?path=/media" -Headers @{'X-LMM-Session'=$token}
  if (-not $listing.available -or @($listing.directories).Count -ne 1 -or $listing.directories[0].name -ne 'movie-folder') {
    throw 'authorized media API did not return the real child directory'
  }
  Write-Output 'ACTUAL_DOCKER_READ_ONLY=PASS'
  Write-Output 'AUTHORIZED_MEDIA_API=PASS'

  Invoke-Native 'authorized Server cleanup' { docker rm -f $containerName | Out-Null }
  $unauthorizedData = Join-Path $testRoot 'unauthorized-data'
  New-Item -ItemType Directory -Path $unauthorizedData -Force | Out-Null
  $runArgs = @(
    'run', '-d', '--name', $containerName,
    '-p', '127.0.0.1::47831',
    '-e', 'LMM_DATA_ROOT=/data',
    '-e', "LMM_BRIDGE_TOKEN=$token",
    '-e', 'LMM_LIBRARY_ROOT=/media',
    '-e', 'LMM_FNOS_MEDIA_HOST_PATH=',
    '-e', 'LMM_MEDIA_AUTHORIZED=0',
    '--mount', "type=bind,source=$unauthorizedData,target=/data",
    '--tmpfs', '/models', '--tmpfs', '/cache',
    $ServerImage
  )
  Invoke-Native 'unauthorized Server start' { docker @runArgs | Out-Null }
  $binding = docker port $containerName 47831/tcp
  $port = [int]($binding -replace '^.*:','')
  $ready = $false
  for ($attempt = 0; $attempt -lt 40; $attempt++) {
    try {
      $health = Invoke-WebRequest -UseBasicParsing -Uri "http://127.0.0.1:$port/health" -TimeoutSec 2
      if ($health.StatusCode -eq 200) { $ready = $true; break }
    } catch { Start-Sleep -Milliseconds 500 }
  }
  if (-not $ready) { throw 'unauthorized Server did not become healthy' }
  $inspect = docker inspect $containerName | ConvertFrom-Json
  if (@($inspect[0].Mounts | Where-Object Destination -eq '/media').Count -ne 0) { throw 'unauthorized Server has a false /media mount' }
  $response = Invoke-WebRequest -SkipHttpErrorCheck -Uri "http://127.0.0.1:$port/api/media-directories?path=/media" -Headers @{'X-LMM-Session'=$token}
  if ($response.StatusCode -ne 404) { throw "unauthorized media API returned HTTP $($response.StatusCode) instead of 404" }
  $body = $response.Content | ConvertFrom-Json
    if ($body.available -or $body.message -notmatch '未授权') { throw 'unauthorized media API did not report the missing authorization' }
  Write-Output 'UNAUTHORIZED_APP_START=PASS'
  Write-Output 'UNAUTHORIZED_MEDIA_API=PASS'
  Write-Output 'FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS'
}
finally {
  docker rm -f $containerName 2>$null | Out-Null
  if (Test-Path -LiteralPath $testRoot) { Remove-Item -LiteralPath $testRoot -Recurse -Force }
}
