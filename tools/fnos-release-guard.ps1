# Shared fnOS release gates. Dot-source from build/preflight scripts:
#   . (Join-Path $PSScriptRoot 'fnos-release-guard.ps1')
# Every function throws on failure; there is no bypass switch.

$script:LmmCoreServices = @('localmediamanager-server', 'localmediamanager-gateway-proxy', 'localmediamanager-remote-edge')

function Assert-LmmReleaseTreeClean {
  # Release artifacts must be reproducible from one commit: no modified tracked
  # files anywhere, and no untracked files in source directories.
  $tracked = @(git status --porcelain --untracked-files=no)
  if ($LASTEXITCODE -ne 0) { throw 'git status failed' }
  if ($tracked.Count -ne 0) {
    throw "RELEASE_TREE_DIRTY: commit or revert tracked changes before building a release:`n$($tracked -join "`n")"
  }
  $untracked = @(git ls-files --others --exclude-standard -- fnos docker backend src remote-edge src-tauri/src VERSION package.json)
  if ($LASTEXITCODE -ne 0) { throw 'git ls-files failed' }
  if ($untracked.Count -ne 0) {
    throw "RELEASE_TREE_UNTRACKED_SOURCES: add or remove these files before building a release:`n$($untracked -join "`n")"
  }
}

function Assert-LmmSourceRevisionIsHead([string]$SourceRevision) {
  $head = (git rev-parse HEAD).Trim()
  if ($LASTEXITCODE -ne 0) { throw 'git rev-parse HEAD failed' }
  if ($SourceRevision -ne $head) { throw "RELEASE_REVISION_NOT_HEAD: expected HEAD=$head actual=$SourceRevision" }
}

function ConvertTo-LmmVersionNumber([string]$Version) {
  if ($Version -notmatch '^([0-9])\.([0-9])\.([0-9])$') { throw "Invalid version (must be x.y.z with single digits): $Version" }
  return [int]$Matches[1] * 100 + [int]$Matches[2] * 10 + [int]$Matches[3]
}

function Assert-LmmVersionUnused([string]$Version) {
  $listPath = Join-Path $PSScriptRoot 'fnos-released-versions.txt'
  if (-not (Test-Path -LiteralPath $listPath -PathType Leaf)) { throw "Released version list missing: $listPath" }
  $current = ConvertTo-LmmVersionNumber $Version
  foreach ($line in Get-Content -LiteralPath $listPath) {
    $entry = $line.Trim()
    if (-not $entry -or $entry.StartsWith('#')) { continue }
    if ((ConvertTo-LmmVersionNumber $entry) -ge $current) {
      throw "RELEASE_VERSION_ALREADY_USED: VERSION=$Version is not greater than released $entry. Increment VERSION by 0.0.1."
    }
  }
}

function Set-LmmComposeValidationEnvironment {
  # The packaged Compose requires fnOS-injected paths (${TRIM_PKGVAR:?}).
  # Use fixed placeholder paths only for local `docker compose config`.
  if (-not $env:TRIM_PKGVAR) { $env:TRIM_PKGVAR = '/var/apps/localmediamanager/var' }
  if (-not $env:TRIM_APPDEST) { $env:TRIM_APPDEST = '/var/apps/localmediamanager/target' }
}

function Assert-LmmComposeSingleSource([string]$ComposePath, [string]$TemplatePath) {
  $composeBytes = [IO.File]::ReadAllBytes($ComposePath)
  $templateBytes = [IO.File]::ReadAllBytes($TemplatePath)
  if ([Convert]::ToBase64String($composeBytes) -ne [Convert]::ToBase64String($templateBytes)) {
    throw "COMPOSE_TEMPLATE_DRIFT: $TemplatePath must be a byte-identical copy of $ComposePath (run tools\sync-version.ps1)."
  }
  $text = [Text.Encoding]::UTF8.GetString($composeBytes)
  if ($text.Contains("`r")) { throw 'COMPOSE_CRLF: fnOS Compose and its trusted template must use LF line endings.' }
  if (([regex]::Matches($text, '(?m)^      # LMM_MEDIA_VOLUME$')).Count -ne 1) { throw 'COMPOSE_MEDIA_MARKER: exactly one LMM_MEDIA_VOLUME marker is required.' }
  if (([regex]::Matches($text, '(?m)^      # LMM_STORAGE_VOLUMES$')).Count -ne 1) { throw 'COMPOSE_STORAGE_MARKER: exactly one LMM_STORAGE_VOLUMES marker is required.' }
  foreach ($forbidden in @('LMM_PERSIST_ROOT', ':-/var/', '/vol1/', '/vol2/', '/vol3/', ':latest', 'fnos-test',
                           'scraper-proxy', 'metatube', 'amane', 'xray', 'LMM_DOCKER_PROVIDER', 'LMM_EXTERNAL_IMAGE_PROXY',
                           'LMM_JAVBUS_PROXY_URL', 'build:')) {
    if ($text.Contains($forbidden)) { throw "COMPOSE_FORBIDDEN_REFERENCE: $forbidden" }
  }
}

function Assert-LmmCoreComposeConfig([hashtable]$Config, [string]$Version) {
  $services = @($Config['services'].Keys | Sort-Object)
  $expected = @($script:LmmCoreServices | Sort-Object)
  if (($services -join ',') -ne ($expected -join ',')) {
    throw "COMPOSE_SERVICES_NOT_CORE: expected=$($expected -join ',') actual=$($services -join ',')"
  }
  foreach ($name in $services) {
    $service = $Config['services'][$name]
    if ([string]$service['pull_policy'] -ne 'never') { throw "COMPOSE_PULL_POLICY: $name must use pull_policy: never" }
  }
  $serverImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:$Version"
  $edgeImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:$Version"
  if ([string]$Config['services']['localmediamanager-server']['image'] -ne $serverImage) { throw "COMPOSE_SERVER_TAG: expected $serverImage" }
  if ([string]$Config['services']['localmediamanager-remote-edge']['image'] -ne $edgeImage) { throw "COMPOSE_EDGE_TAG: expected $edgeImage" }
  $dataMounts = @($Config['services']['localmediamanager-server']['volumes'] | Where-Object { $_.target -eq '/data' })
  if ($dataMounts.Count -ne 1 -or [string]$dataMounts[0].source -ne ($env:TRIM_PKGVAR.TrimEnd('/') + '/data')) {
    throw 'COMPOSE_DATA_MOUNT: /data must be exactly ${TRIM_PKGVAR}/data'
  }
}

function Assert-LmmServerUsesLockedRuntime($ImageInspectItem) {
  # The Server image must sit on the locked Debian/glibc + FFmpeg runtime, so
  # FFmpeg is never re-downloaded per release and only app layers change.
  $lockPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'docker\runtime.lock.json'
  $lock = Get-Content -Raw -LiteralPath $lockPath | ConvertFrom-Json
  $expected = @($lock.rootfsLayers)
  $actual = @($ImageInspectItem.RootFS.Layers)
  if ($expected.Count -lt 1 -or $actual.Count -le $expected.Count) { throw 'SERVER_RUNTIME_LAYERS: Server image is not built on the locked runtime' }
  for ($i = 0; $i -lt $expected.Count; $i++) {
    if ([string]$actual[$i] -ne [string]$expected[$i]) { throw "SERVER_RUNTIME_LAYERS: layer $i differs from docker\runtime.lock.json" }
  }
  if ([string]$ImageInspectItem.Config.Labels.'org.opencontainers.image.base.version' -ne [string]$lock.runtimeLock) {
    throw "SERVER_RUNTIME_LABEL: expected base.version=$($lock.runtimeLock)"
  }
}
