[CmdletBinding()]
param(
  [string]$Image = 'lmm-server-runtime:ffmpeg-current',
  [string]$RuntimeLock = 'debian-bookworm-ffmpeg-vaapi-20261223',
  [string]$Builder = 'desktop-linux',
  # Rebuilding re-downloads ~200 Debian/FFmpeg packages and yields a new image
  # ID (new layers for every later Server image). Only rebuild on purpose.
  [switch]$Rebuild
)

$ErrorActionPreference = 'Stop'
# The FFmpeg runtime recipe is docker/runtime.Dockerfile (tracked in Git).
# docker/Dockerfile only consumes the finished runtime image; building its
# `runtime` stage would require the very image it is supposed to produce.
$dockerfile = Join-Path (Get-Location) 'docker\runtime.Dockerfile'
if (-not (Test-Path -LiteralPath $dockerfile -PathType Leaf)) { throw "Runtime Dockerfile missing: $dockerfile" }
$revision = (git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $revision -notmatch '^[0-9a-f]{40}$') { throw 'Cannot identify source revision for runtime build record.' }
$lockPath = Join-Path (Get-Location) 'docker\runtime.lock.json'
if (-not $Rebuild -and (Test-Path -LiteralPath $lockPath -PathType Leaf)) {
  $existingLock = Get-Content -Raw -LiteralPath $lockPath | ConvertFrom-Json
  $existing = docker image inspect $Image 2>$null | ConvertFrom-Json
  if ($LASTEXITCODE -eq 0 -and $existing -and [string]$existing[0].Id -eq [string]$existingLock.imageId) {
    Write-Output 'LMM_RUNTIME_BUILD=REUSED'
    Write-Output "LMM_RUNTIME_IMAGE=$Image"
    Write-Output "LMM_RUNTIME_IMAGE_ID=$($existing[0].Id)"
    return
  }
  throw "LMM_RUNTIME_LOCK_MISMATCH: local $Image does not match docker\runtime.lock.json imageId $($existingLock.imageId). Restore the locked runtime image or rerun with -Rebuild deliberately."
}
docker buildx build --builder $Builder --load --platform linux/amd64 -f $dockerfile --build-arg "RUNTIME_LOCK=$RuntimeLock" -t $Image (Get-Location).Path
if ($LASTEXITCODE -ne 0) { throw 'Fixed runtime build failed.' }
$info = @(docker image inspect $Image | ConvertFrom-Json)
if (@($info).Count -ne 1) { throw 'Fixed runtime inspect returned no image.' }
$layers = @($info[0].RootFS.Layers)
if ($layers.Count -lt 1) { throw 'Fixed runtime has no RootFS layers.' }
$lock = [ordered]@{
  image = $Image
  imageId = [string]$info[0].Id
  runtimeLock = $RuntimeLock
  os = [string]$info[0].Os
  architecture = [string]$info[0].Architecture
  rootfsLayers = $layers
}
[IO.File]::WriteAllText($lockPath, ($lock | ConvertTo-Json -Depth 5) + "`n", [Text.UTF8Encoding]::new($false))
if ($lock.os -ne 'linux' -or $lock.architecture -ne 'amd64') { throw 'Fixed runtime platform mismatch.' }
Write-Output 'LMM_RUNTIME_BUILD=PASS'
Write-Output "LMM_RUNTIME_IMAGE=$Image"
Write-Output "LMM_RUNTIME_LOCK=$RuntimeLock"
Write-Output "LMM_RUNTIME_IMAGE_ID=$($info[0].Id)"
Write-Output "LMM_RUNTIME_LAYER_COUNT=$($layers.Count)"
Write-Output ('LMM_RUNTIME_ROOTFS=' + ($layers -join ','))
Write-Output "LMM_RUNTIME_LOCK_FILE=$lockPath"
