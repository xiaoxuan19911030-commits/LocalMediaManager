#Requires -Version 7.0
param(
  [Parameter(Mandatory = $true)][string]$TestParent,
  [switch]$CheckGatewayReconnect,
  [switch]$ProbeGatewayReload,
  [string]$ServerImage = 'ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:1.2.4'
)
$ErrorActionPreference = 'Stop'
throw 'Retired legacy callback experiment. Run tools/fnos-media-authorization-regression.ps1 for the native controller; historical results do not validate current lifecycle.'
if ($ProbeGatewayReload -and -not $CheckGatewayReconnect) { throw 'Gateway reload probe requires -CheckGatewayReconnect.' }
$repo = Split-Path -Parent $PSScriptRoot
$fixtures = Join-Path $PSScriptRoot 'fixtures/fnos-media-order'
$project = 'lmm-test'
$service = 'localmediamanager-server'

function Docker([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments) {
  $result = & docker.exe @Arguments
  if ($LASTEXITCODE -ne 0) { throw "Docker operation failed: $($Arguments[0]) (exit $LASTEXITCODE)" }
  return $result
}
function Assert([bool]$Condition, [string]$Message) {
  if (-not $Condition) { throw $Message }
}
# Refuse remote daemons and any existing lmm-test environment; never replace it.
$endpoint = Docker @('context', 'inspect', '--format', '{{.Endpoints.docker.Host}}')
Assert ($endpoint -eq 'npipe:////./pipe/dockerDesktopLinuxEngine') 'Requires local Docker Desktop Linux context.'
Assert (-not (Docker @('ps', '-aq', '--filter', "label=com.docker.compose.project=$project"))) 'lmm-test already exists; leave it untouched.'
Assert (-not (Docker @('network', 'ls', '-q', '--filter', "label=com.docker.compose.project=$project"))) 'lmm-test network already exists; leave it untouched.'
Docker @('image', 'inspect', $ServerImage, '--format', '{{.Id}}') | Out-Null
Docker @('image', 'inspect', 'alpine:3.21', '--format', '{{.Id}}') | Out-Null
$parent = (Resolve-Path -LiteralPath $TestParent).Path
Assert ($parent -match '^[D-Z]:\\') 'Use the approved non-system test directory.'
$root = Join-Path $parent ('fnos-media-order-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $root 'app'
$state = Join-Path $root 'state'
$compose = Join-Path $app 'docker/docker-compose.yaml'
$daemonRoot = '/run/desktop/mnt/host/' + $root.Substring(0, 1).ToLowerInvariant() + $root.Substring(2).Replace('\', '/')
$variables = @('LMM_ORDER_STATE_ROOT', 'LMM_ORDER_APP_ROOT', 'LMM_ORDER_SERVER_IMAGE', 'LMM_ORDER_SERVER_IPV4')
$oldValues = @{}
foreach ($v in $variables) { $oldValues[$v] = [Environment]::GetEnvironmentVariable($v) }
$composeArgs = @('compose', '-p', $project, '-f', $compose)
if ($CheckGatewayReconnect) {
  Docker @('image', 'inspect', 'nginx:1.27-alpine', '--format', '{{.Id}}') | Out-Null
  $composeArgs += @('--profile', 'gateway-check')
}
$started = $false
$passed = $false
$witnessId = ''
$otherContainers = @(Docker @('ps', '-aq'))

function Compose([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments) { Docker ($composeArgs + $Arguments) }
function ServerState {
  $id = Compose @('ps', '-aq', $service)
  Assert ([bool]$id) 'Server container missing.'
  return (Docker @('inspect', $id) | ConvertFrom-Json)[0]
}
function Callback([string]$Path, [string]$Phase = 'config_callback') {
  Docker @('run', '--rm', '--pull', 'never', '--network', 'none',
    '--mount', "type=bind,source=$root,target=/fixture",
    '--mount', "type=bind,source=$root,target=$daemonRoot,readonly",
    '--mount', "type=bind,source=$fixtures,target=/test-bin,readonly",
    '--mount', "type=bind,source=$repo/fnos/cmd/$Phase,target=/phase,readonly",
    '-e', 'PATH=/test-bin:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin',
    '-e', 'TRIM_APPDEST=/fixture/app', '-e', 'TRIM_PKGVAR=/fixture/state',
    '-e', 'TRIM_API_TOKEN=isolated-fake-api-token', '-e', 'TRIM_DATA_ACCESSIBLE_PATHS=',
    '-e', "TEST_AUTHORIZED_PATH=$Path", 'alpine:3.21', 'sh', '/phase') | Out-Null
  $cache = Join-Path $state 'run/fnos-authorized-media-path'
  if ($Path) { Assert ((Get-Content -Raw $cache).Trim() -eq $Path) 'Authorization cache mismatch.' }
  else { Assert (-not (Test-Path $cache)) 'Revoked authorization cache was retained.' }
}
function Wait-Server {
  $id = (ServerState).Id
  for ($attempt = 0; $attempt -lt 45; $attempt++) {
    & docker.exe exec $id curl --max-time 2 --fail --silent http://127.0.0.1:47831/health *> $null
    if ($LASTEXITCODE -eq 0) { return }
    Start-Sleep -Milliseconds 500
  }
  throw 'Server health timeout; no further updates allowed.'
}
function Assert-Runtime([string]$Path, [string[]]$Children, [string]$Name) {
  Wait-Server
  $container = ServerState
  $mount = @($container.Mounts | Where-Object Destination -eq '/media')
  if ($Path) {
    Assert ($mount.Count -eq 1 -and $mount[0].Source -eq $Path -and -not $mount[0].RW) "$Name media mount mismatch."
    Assert ($container.Config.Env -contains 'LMM_MEDIA_AUTHORIZED=1') "$Name authorization environment mismatch."
  } else {
    Assert ($mount.Count -eq 0) "$Name retained a media mount."
    Assert ($container.Config.Env -contains 'LMM_MEDIA_AUTHORIZED=0') "$Name unauthorized environment mismatch."
  }
  # Session remains inside the test container; never print it or pass it on the host command line.
  $response = Docker @('exec', $container.Id, 'sh', '-c',
    't=$(cat /run/localmediamanager/bridge-token); curl --max-time 10 -sS -w "\n%{http_code}" -H "X-LMM-Session: $t" "http://127.0.0.1:47831/api/media-directories?path=/media"')
  $lines = @($response)
  $status = [int]$lines[-1]
  $body = ($lines[0..($lines.Count - 2)] -join "`n") | ConvertFrom-Json
  if ($Path) {
    Assert ($status -eq 200 -and $body.available) "$Name directory API unavailable."
    Assert ((@($body.directories.name | Sort-Object) -join ',') -eq (@($Children | Sort-Object) -join ',')) "$Name directory contents mismatch."
  } else {
    Assert ($status -eq 404 -and -not $body.available -and @($body.directories).Count -eq 0) "$Name unauthorized API mismatch."
  }
  Assert ($container.RestartCount -eq 0) "$Name unexpected crash restart."
  $dataMount = @($container.Mounts | Where-Object Destination -eq '/data')
  Assert ($dataMount.Count -eq 1 -and $dataMount[0].Source -eq "$daemonRoot/state/data") "$Name data mount changed."
  Assert ((Get-FileHash (Join-Path $state 'data/sentinel.txt')).Hash -eq $script:sentinelHash) "$Name data sentinel changed."
  if ($witnessId) { Assert ((Compose @('ps', '-q', 'witness')) -eq $witnessId) "$Name unrelated service was recreated." }
  Write-Output "$Name=PASS HTTP=$status mediaMounts=$($mount.Count)"
}
function Apply-Server {
  # The experiment's only reconciliation mutation. No down, volumes, dependencies, or image pull.
  Compose @('up', '-d', '--no-deps', '--no-build', '--pull', 'never', $service) | Out-Null
}
function Gateway-Status {
  $gateway = Compose @('ps', '-q', 'gateway-check')
  Assert ([bool]$gateway) 'Gateway test container missing.'
  $http = & docker.exe exec $gateway curl --max-time 5 --silent --unix-socket /app/target/app.sock -o /dev/null -w '%{http_code}' http://localhost/app/localmediamanager/health
  $curlExit = $LASTEXITCODE
  return [pscustomobject]@{ Http = [string]$http; CurlExit = $curlExit }
}

try {
  New-Item -ItemType Directory -Path "$app/docker", "$state/data", "$state/run", "$root/media-a/child-a", "$root/media-b/child-b" -Force | Out-Null
  Copy-Item "$repo/fnos/app/authorization" "$app/authorization" -Recurse
  Copy-Item "$repo/fnos/app/docker/render-media-compose.sh", "$repo/fnos/app/docker/server-entrypoint.sh" "$app/docker"
  Copy-Item "$repo/fnos/app/docker/gateway-entrypoint.sh", "$repo/fnos/app/docker/nginx.conf.template" "$app/docker"
  Copy-Item "$fixtures/docker-compose.media-template.yaml" "$app/docker"
  Copy-Item "$fixtures/sentinel.txt" "$state/data/sentinel.txt"
  $script:sentinelHash = (Get-FileHash "$state/data/sentinel.txt").Hash
  $env:LMM_ORDER_STATE_ROOT = "$daemonRoot/state"
  $env:LMM_ORDER_APP_ROOT = "$daemonRoot/app"
  $env:LMM_ORDER_SERVER_IMAGE = $ServerImage
  $env:LMM_ORDER_SERVER_IPV4 = '172.30.247.10'
  Callback '' 'install_callback'
  $started = $true
  Compose @('up', '-d', '--no-build', '--pull', 'never') | Out-Null
  $witnessId = Compose @('ps', '-q', 'witness')
  Assert-Runtime '' @() 'INITIAL_UNAUTHORIZED'
  if ($CheckGatewayReconnect) {
    $beforeGateway = Gateway-Status
    Assert ($beforeGateway.Http -eq '200' -and $beforeGateway.CurlExit -eq 0) 'Initial unchanged production Gateway cannot reach Server.'
    Write-Output 'GATEWAY_BEFORE_RECREATE=PASS HTTP=200'
  }
  $initialId = (ServerState).Id
  Callback "$daemonRoot/media-a" 'upgrade_callback'
  Assert ((ServerState).Id -eq $initialId) 'Callback unexpectedly recreated the Server.'
  Assert-Runtime '' @() 'LATE_CALLBACK_BUG_REPRODUCED'
  Compose @('restart', $service) | Out-Null
  Assert-Runtime '' @() 'ORDINARY_RESTART_STILL_STALE'
  if ($CheckGatewayReconnect) { $env:LMM_ORDER_SERVER_IPV4 = '172.30.247.11' }
  Apply-Server
  Assert ((ServerState).Id -ne $initialId) 'Reconciliation did not recreate stale Server.'
  Assert-Runtime "$daemonRoot/media-a" @('child-a') 'FIRST_AUTHORIZATION_APPLIED'
  if ($CheckGatewayReconnect) {
    Assert ((ServerState).NetworkSettings.Networks.'lmm-test_default'.IPAddress -eq '172.30.247.11') 'Test did not change Server IP.'
    $gatewayStatuses = @()
    for ($i = 0; $i -lt 3; $i++) {
      $gatewayStatuses += Gateway-Status
      if ($gatewayStatuses[-1].Http -eq '200' -and $gatewayStatuses[-1].CurlExit -eq 0) { break }
      Start-Sleep -Seconds 2
    }
    Write-Output "GATEWAY_AFTER_SERVER_IP_CHANGE=$((@($gatewayStatuses | ForEach-Object { 'HTTP=' + $_.Http + '/curl=' + $_.CurlExit })) -join ',')"
    $gatewayId = Compose @('ps', '-q', 'gateway-check')
    $oldConnections = @(Docker @('exec', $gatewayId, 'cat', '/proc/net/tcp') | Where-Object { $_ -match '0AF71EAC:BAD7' })
    Write-Output "GATEWAY_CONNECTIONS_TO_OLD_SERVER_IP=$($oldConnections.Count)"
    if ($ProbeGatewayReload -and ($gatewayStatuses[-1].Http -ne '200' -or $gatewayStatuses[-1].CurlExit -ne 0)) {
      Write-Output 'SERVER_ONLY_UPDATE_GATE=FAIL; TESTING_LOCAL_GATEWAY_RELOAD_ONLY'
      Docker @('kill', '--signal', 'HUP', $gatewayId) | Out-Null
      $recovered = $false
      for ($i = 0; $i -lt 10; $i++) {
        $afterReload = Gateway-Status
        if ($afterReload.Http -eq '200' -and $afterReload.CurlExit -eq 0) { $recovered = $true; break }
        Start-Sleep -Milliseconds 500
      }
      Assert $recovered 'Graceful Gateway reload did not restore access.'
      Assert ((Compose @('ps', '-q', 'gateway-check')) -eq $gatewayId) 'Gateway reload recreated its container.'
      Write-Output 'LOCAL_GATEWAY_HUP_RECOVERY=PASS HTTP=200 CONTAINER_UNCHANGED'
    } else {
    Assert ($gatewayStatuses[-1].Http -eq '200' -and $gatewayStatuses[-1].CurlExit -eq 0) 'Production Gateway did not recover after Server IP changed. Stop: Gateway changes require separate scope.'
    }
  }
  $authorizedId = (ServerState).Id
  New-Item -ItemType Directory -Path "$root/media-a/new-child" | Out-Null
  Assert-Runtime "$daemonRoot/media-a" @('child-a', 'new-child') 'NEW_CHILD_WITHOUT_RECREATE'
  Assert ((ServerState).Id -eq $authorizedId) 'Adding a child folder recreated the Server.'
  Apply-Server
  Assert ((ServerState).Id -eq $authorizedId) 'Unchanged configuration caused unnecessary recreation.'
  Write-Output 'UNCHANGED_CONFIGURATION_NO_RECREATE=PASS'
  Callback "$daemonRoot/media-b"
  Apply-Server
  Assert-Runtime "$daemonRoot/media-b" @('child-b') 'CHANGED_AUTHORIZATION_APPLIED'
  Callback ''
  Apply-Server
  Assert-Runtime '' @() 'REVOKED_AUTHORIZATION_APPLIED'
  Callback "$daemonRoot/media-a"
  Apply-Server
  Assert-Runtime "$daemonRoot/media-a" @('child-a', 'new-child') 'REAUTHORIZED_APPLIED'
  Write-Output 'LOCAL_COMPOSE_RECONCILIATION_EXPERIMENT=PASS; FNOS_NATIVE_LIFECYCLE=NOT_TESTED'
  $passed = $true
}
finally {
  if ($started) {
    # Only remove resources owned by this invocation; never delete volumes or existing lmm-test data.
    Compose @('down', '--timeout', '10') | Out-Null
  }
  foreach ($v in $variables) { [Environment]::SetEnvironmentVariable($v, $oldValues[$v]) }
  foreach ($id in $otherContainers) { Docker @('inspect', $id, '--format', '{{.Id}}') | Out-Null }
  if ($passed) {
    $resolvedRoot = (Resolve-Path -LiteralPath $root).Path
    Assert ($resolvedRoot.StartsWith($parent.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) 'Cleanup target escaped test parent.'
    Assert ((Split-Path -Leaf $resolvedRoot) -match '^fnos-media-order-[0-9a-f]{32}$') 'Unexpected cleanup target.'
    Assert (-not ((Get-Item -LiteralPath $resolvedRoot).Attributes -band [IO.FileAttributes]::ReparsePoint)) 'Refuse linked cleanup target.'
    Remove-Item -LiteralPath $resolvedRoot -Recurse -Force
    Write-Output 'TEST_CONTAINERS_NETWORK_AND_FIXTURE_CLEANED=PASS; VOLUMES_UNTOUCHED'
  } else {
    Write-Output "Failed test fixture retained for diagnosis: $root"
  }
}
