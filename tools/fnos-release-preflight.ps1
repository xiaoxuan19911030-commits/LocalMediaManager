param(
  [string]$ComposeFile = "fnos\app\docker\docker-compose.yaml",
  [string]$FpkFile = "",
  [string]$ImageTar = "",
  [string]$ServerImage = "",
  [string]$EdgeImage = "",
  [string]$SourceRevision = "",
  [switch]$VerifyRegistryBackup
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ServerImage)) {
  $version = (Get-Content -Raw 'VERSION').Trim()
  if ($version -notmatch '^[0-9]\.[0-9]\.[0-9]$') { throw "Invalid VERSION (must be x.y.z with single digits): $version" }
  $ServerImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:$version"
}
if ([string]::IsNullOrWhiteSpace($EdgeImage)) {
  if (-not $version) { $version = (Get-Content -Raw 'VERSION').Trim() }
  $EdgeImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:$version"
}
if ([string]::IsNullOrWhiteSpace($SourceRevision)) {
  $SourceRevision = (git rev-parse HEAD).Trim()
  if ($LASTEXITCODE -ne 0) { throw 'git rev-parse HEAD failed' }
}
if ($SourceRevision -notmatch '^[0-9a-f]{40}$') { throw "Invalid full source revision: $SourceRevision" }
if (-not (Test-Path $ComposeFile)) { throw "Compose not found: $ComposeFile" }
$env:TRIM_DATA_ACCESSIBLE_PATHS = '/vol1/1000/A'
$json = docker compose -f $ComposeFile config --format json
if ($LASTEXITCODE -ne 0) { throw 'docker compose config failed' }
$cfg = $json | ConvertFrom-Json
$volumes = @($cfg.services.'localmediamanager-server'.volumes | ForEach-Object { $_ }) + @($cfg.services.'localmediamanager-gateway-proxy'.volumes | ForEach-Object { $_ })
foreach ($v in $volumes) {
  if (-not $v.target.StartsWith('/')) { throw "invalid container target: $($v.target)" }
  if ([string]::IsNullOrWhiteSpace($v.source)) { throw "empty volume source for $($v.target)" }
}
$dataMounts = @($volumes | Where-Object { $_.target -eq '/data' })
if ($dataMounts.Count -ne 1) { throw '/data mount must be unique' }
$unauthorizedMediaMounts = @($volumes | Where-Object { $_.target -eq '/media' })
if ($unauthorizedMediaMounts.Count -ne 0) { throw 'unauthorized baseline must not create a false /media mount' }
if ($json -match '/var/packages/localmediamanager/target|fnos-test|pull_policy:\s*never') { throw 'forbidden release reference found' }
if ([string]$cfg.services.'localmediamanager-server'.image -ne $ServerImage) { throw 'Compose Server image does not match the release image tag' }
if ([string]$cfg.services.'localmediamanager-remote-edge'.image -ne $EdgeImage) { throw 'Compose Remote Edge image does not match the release image tag' }

function Test-ReleaseImage([string]$Reference) {
  $inspectJson = docker image inspect $Reference
  if ($LASTEXITCODE -ne 0) { throw "release image is not available locally: $Reference" }
  $item = @($inspectJson | ConvertFrom-Json)[0]
  if ($null -eq $item) { throw "image inspect returned no data: $Reference" }
  $revision = [string]$item.Config.Labels.'org.opencontainers.image.revision'
  if ($revision -ne $SourceRevision) { throw "release image revision mismatch: $Reference expected=$SourceRevision actual=$revision" }
  if ([string]$item.Os -ne 'linux' -or [string]$item.Architecture -ne 'amd64') { throw "release image platform mismatch: $Reference" }
  if (@($item.RepoTags) -notcontains $Reference) { throw "release image tag is missing: $Reference" }
  Write-Output "IMAGE=$Reference"
  Write-Output "IMAGE_ID=$($item.Id)"
  Write-Output "IMAGE_REVISION=$revision"
}

Test-ReleaseImage $ServerImage
Test-ReleaseImage $EdgeImage
if ($ImageTar) {
  $resolvedTar = (Resolve-Path $ImageTar).Path
  $tarAudit = Join-Path $env:TEMP ('lmm-release-tar-' + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Path $tarAudit -Force | Out-Null
  try {
    tar -xf $resolvedTar -C $tarAudit manifest.json
    if ($LASTEXITCODE -ne 0) { throw 'image tar manifest extraction failed' }
    $tarManifest = @(Get-Content -Raw (Join-Path $tarAudit 'manifest.json') | ConvertFrom-Json)
    $tarTags = @($tarManifest | ForEach-Object { @($_.RepoTags) })
    $expectedTags = @($ServerImage, $EdgeImage)
    if ($tarManifest.Count -ne 2 -or $tarTags.Count -ne 2) { throw 'image tar must contain exactly two tagged images' }
    foreach ($tag in $expectedTags) { if ($tarTags -notcontains $tag) { throw "image tar is missing expected tag: $tag" } }
    foreach ($tag in $tarTags) { if ($expectedTags -notcontains $tag) { throw "image tar contains unexpected tag: $tag" } }
    Write-Output "IMAGE_TAR=$resolvedTar"
    Write-Output "IMAGE_TAR_SHA256=$((Get-FileHash -LiteralPath $resolvedTar -Algorithm SHA256).Hash)"
    Write-Output 'IMAGE_TAR_CONTENTS=PASS'
  }
  finally {
    if (Test-Path -LiteralPath $tarAudit) { Remove-Item -LiteralPath $tarAudit -Recurse -Force }
  }
}
if ($VerifyRegistryBackup) {
  docker buildx imagetools inspect $ServerImage *> $null
  if ($LASTEXITCODE -ne 0) { throw "registry backup inspect failed: $ServerImage" }
  docker buildx imagetools inspect $EdgeImage *> $null
  if ($LASTEXITCODE -ne 0) { throw "registry backup inspect failed: $EdgeImage" }
  Write-Output 'REGISTRY_BACKUP=PASS'
}
Write-Output 'COMPOSE_CONFIG=PASS'
Write-Output 'VOLUME_CHECK=PASS'
Write-Output 'LOCAL_RELEASE_IMAGES=PASS'
if ($FpkFile) {
  $resolvedFpk = (Resolve-Path $FpkFile).Path
  $fpkAudit = Join-Path $env:TEMP ('lmm-final-fpk-' + [guid]::NewGuid().ToString('N'))
  $payload = Join-Path $fpkAudit 'app'
  New-Item -ItemType Directory -Path $payload -Force | Out-Null
  try {
    tar -xzf $resolvedFpk -C $fpkAudit
    if ($LASTEXITCODE -ne 0) { throw 'final FPK archive extraction failed' }
    $appArchive = Join-Path $fpkAudit 'app.tgz'
    if (-not (Test-Path -LiteralPath $appArchive -PathType Leaf)) { throw 'final FPK is missing app.tgz' }
    tar -xzf $appArchive -C $payload
    if ($LASTEXITCODE -ne 0) { throw 'final FPK app payload extraction failed' }
    $finalCompose = Join-Path $payload 'docker\docker-compose.yaml'
    if (-not (Test-Path -LiteralPath $finalCompose -PathType Leaf)) {
      throw 'FINAL_FPK_MISSING_APP_DOCKER_COMPOSE: app/docker/docker-compose.yaml'
    }
    $composeInfo = Get-Item -LiteralPath $finalCompose
    if ($composeInfo.Length -eq 0) { throw 'FINAL_FPK_APP_DOCKER_COMPOSE_EMPTY' }
    foreach ($requiredMediaFilenub in @('docker-compose.media-template.yaml', 'render-media-compose.sh')) {
      if (-not (Test-Path -LiteralPath (Join-Path $payload "docker\$requiredMediaFilenub") -PathType Leaf)) {
        throw "FINAL_FPK_MISSING_MEDIA_AUTHORIZATION_FILE: $requiredMediaFilenub"
      }
    }
    docker compose -f $finalCompose config *> $null
    if ($LASTEXITCODE -ne 0) { throw 'final FPK app/docker/docker-compose.yaml config failed' }
    $composeHash = (Get-FileHash -LiteralPath $finalCompose -Algorithm SHA256).Hash
    $embeddedImages = @(Get-ChildItem -LiteralPath $payload -Recurse -File | Where-Object { $_.Name -match 'localmediamanager-images-.*\.tar$|release-images\.tar' })
    if ($embeddedImages.Count -ne 0) { throw 'final FPK must not contain Docker image archives' }
    Write-Output 'FINAL_FPK_CONTAINS_APP_DOCKER_COMPOSE=PASS'
    Write-Output 'FINAL_FPK_APP_DOCKER_COMPOSE_CONFIG=PASS'
    Write-Output 'FINAL_FPK_EXCLUDES_DOCKER_IMAGES=PASS'
    Write-Output 'FINAL_FPK_MEDIA_AUTHORIZATION_FILES=PASS'
    Write-Output "FINAL_FPK_APP_DOCKER_COMPOSE_SIZE=$($composeInfo.Length)"
    Write-Output "FINAL_FPK_APP_DOCKER_COMPOSE_SHA256=$composeHash"
    Write-Output 'FINAL_FPK_APP_DOCKER_COMPOSE_HEAD_BEGIN'
    Get-Content -LiteralPath $finalCompose -TotalCount 30
    Write-Output 'FINAL_FPK_APP_DOCKER_COMPOSE_HEAD_END'
  }
  finally {
    if (Test-Path -LiteralPath $fpkAudit) { Remove-Item -LiteralPath $fpkAudit -Recurse -Force }
  }
  Write-Output "FPK=$resolvedFpk"
}

function ConvertTo-BashPath([string]$Path) {
  $normalized = $Path.Replace('\', '/')
  if ($normalized -match '^[A-Za-z]:') {
    return '/mnt/' + $normalized.Substring(0, 1).ToLowerInvariant() + $normalized.Substring(2)
  }
  return $normalized
}

function Get-RootId([string]$Root) {
  $sha256 = [Security.Cryptography.SHA256]::Create()
  try { $hash = $sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($Root)) }
  finally { $sha256.Dispose() }
  return ([BitConverter]::ToString($hash) -replace '-','').ToLowerInvariant().Substring(0,12)
}

function Test-Lifecycle([string[]]$Roots, [string]$Callback) {
  $root = Join-Path $env:TEMP ('lmm-fnos-lifecycle-' + [guid]::NewGuid().ToString('N'))
  $appdest = Join-Path $root 'appdest'
  Copy-Item -LiteralPath 'fnos\app' -Destination $appdest -Recurse -Force
  $cmd = ConvertTo-BashPath (Resolve-Path (Join-Path 'fnos\cmd' $Callback)).Path
  $bashRoot = ConvertTo-BashPath (Resolve-Path $root).Path
  $bashAppdest = "$bashRoot/appdest"
  $authorized = Join-Path $root 'authorized'
  New-Item -ItemType Directory -Path $authorized -Force | Out-Null
  $bashAuthorized = ConvertTo-BashPath (Resolve-Path $authorized).Path
  bash -c "PATH=/usr/bin:/bin TRIM_APPDEST='$bashAppdest' TRIM_DATA_ACCESSIBLE_PATHS='$bashAuthorized' bash '$cmd'"
  if ($LASTEXITCODE -ne 0) { throw "${Callback} failed without Docker CLI" }
  $generated = Join-Path $appdest 'docker\docker-compose.yaml'
  if (-not (Test-Path $generated)) { throw "${Callback} generated Compose in the wrong location" }
  if (Test-Path (Join-Path $appdest 'docker\docker-compose.override.yaml')) { throw 'lifecycle must not generate compose override' }
  $text = Get-Content -LiteralPath $generated -Raw
  if ($text -match 'pathA:pathB:/media|docker-compose\.override\.yaml') { throw 'invalid multi-root compose output' }
  if ($text -match 'pathA:pathB:/media|docker-compose\.override\.yaml|root-[0-9a-f]{12}') { throw 'dynamic multi-root compose output found' }
  docker compose -f $generated config *> $null
  if ($LASTEXITCODE -ne 0) { throw "generated compose config failed: ${Callback}" }
  return $generated
}
$one = Test-Lifecycle @('/vol1/1000/A') 'install_callback'
Write-Output 'LIFECYCLE_INSTALL=PASS'
$two = Test-Lifecycle @('/vol1/1000/A') 'upgrade_callback'
Write-Output 'LIFECYCLE_UPGRADE=PASS'
$three = Test-Lifecycle @('/vol1/1000/A') 'config_callback'
Write-Output 'LIFECYCLE_CONFIG=PASS'
Write-Output 'SINGLE_ROOT_MEDIA=PASS'
if (-not (Test-Path $one) -or -not (Test-Path $two) -or -not (Test-Path $three)) { throw 'lifecycle compose location check failed' }
Remove-Item -LiteralPath (Split-Path $one -Parent | Split-Path -Parent) -Recurse -Force
Remove-Item -LiteralPath (Split-Path $two -Parent | Split-Path -Parent) -Recurse -Force
Remove-Item -LiteralPath (Split-Path $three -Parent | Split-Path -Parent) -Recurse -Force
Write-Output 'LIFECYCLE_NO_DOCKER=PASS'
$mainRoot = Join-Path $env:TEMP ('lmm-main-start-' + [guid]::NewGuid().ToString('N'))
$mainApp = Join-Path $mainRoot 'app'
Copy-Item -LiteralPath 'fnos\app' -Destination $mainApp -Recurse -Force
$bashMainApp = ConvertTo-BashPath (Resolve-Path $mainApp).Path
$mainStart = bash -c "PATH=/usr/bin:/bin TRIM_APPDEST='$bashMainApp' TRIM_PKGTMP='/tmp/lmm-main-state' TRIM_DATA_ACCESSIBLE_PATHS='' bash fnos/cmd/main start"; if ($LASTEXITCODE -ne 0) { throw 'cmd/main start failed without Docker CLI' }
$mainStop = bash -c 'PATH=/usr/bin:/bin bash fnos/cmd/main stop'; if ($LASTEXITCODE -ne 0) { throw 'cmd/main stop failed without Docker CLI' }
bash -c 'PATH=/usr/bin:/bin bash fnos/cmd/main status' *> $null
if ($LASTEXITCODE -ne 3) { throw 'cmd/main status did not return 3 without Docker CLI' }
$mockDir = Join-Path $env:TEMP ('lmm-status-docker-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $mockDir -Force | Out-Null
$mockDocker = Join-Path $mockDir 'docker'
@'
#!/bin/sh
printf '%s\n' "$*" >> "$LMM_DOCKER_ARGS"
if [ "$1" = "ps" ]; then printf '%s\n' fake-container-id; exit 0; fi
if [ "$1" = "inspect" ]; then printf '%s\n' "${LMM_MOCK_RUNNING}"; exit 0; fi
exit 1
'@ | Set-Content -LiteralPath $mockDocker -NoNewline -Encoding utf8
$argsFile = Join-Path $mockDir 'args'
$bashMock = ConvertTo-BashPath (Resolve-Path $mockDir).Path
$bashArgs = ConvertTo-BashPath $argsFile
$main = ConvertTo-BashPath (Resolve-Path 'fnos\cmd\main').Path
bash -c "PATH='$bashMock`:/usr/bin:/bin' LMM_DOCKER_ARGS='$bashArgs' LMM_MOCK_RUNNING=true bash '$main' status" *> $null
if ($LASTEXITCODE -ne 0) { throw 'cmd/main status did not return 0 for label-selected running container' }
$dockerArgs = Get-Content -LiteralPath $argsFile -Raw
if ($dockerArgs -notmatch 'label=com\.docker\.compose\.project=localmediamanager' -or $dockerArgs -notmatch 'label=com\.docker\.compose\.service=localmediamanager-server') { throw 'status did not filter containers by Compose labels' }
Clear-Content -LiteralPath $argsFile
bash -c "PATH='$bashMock`:/usr/bin:/bin' LMM_DOCKER_ARGS='$bashArgs' LMM_MOCK_RUNNING=false bash '$main' status" *> $null
if ($LASTEXITCODE -ne 3) { throw 'cmd/main status did not return 3 for stopped container' }
Remove-Item -LiteralPath $mockDir -Recurse -Force
Write-Output 'STATUS_RUNNING=PASS'
Write-Output 'STATUS_STOPPED=PASS'
Write-Output 'STATUS_NO_DOCKER=PASS'
Remove-Item -LiteralPath $mainRoot -Recurse -Force

& (Join-Path $PSScriptRoot 'fnos-media-authorization-regression.ps1') -ServerImage $ServerImage
if ($LASTEXITCODE -ne 0) { throw 'fnOS media authorization regression failed' }
