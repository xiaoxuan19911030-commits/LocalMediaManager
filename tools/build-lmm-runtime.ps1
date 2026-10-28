[CmdletBinding()]
param(
  [string]$Image = 'lmm-server-runtime:ffmpeg-current',
  [string]$RuntimeLock = 'debian-bookworm-ffmpeg-20261028',
  [string]$Builder = 'desktop-linux'
)

$ErrorActionPreference = 'Stop'
$dockerfile = Join-Path (Get-Location) 'docker\Dockerfile'
if (-not (Test-Path -LiteralPath $dockerfile -PathType Leaf)) { throw "Server Dockerfile missing: $dockerfile" }
$revision = (git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $revision -notmatch '^[0-9a-f]{40}$') { throw 'Cannot identify source revision for runtime build record.' }
docker buildx build --builder $Builder --load --platform linux/amd64 --target runtime -f $dockerfile --build-arg "LMM_RUNTIME_LOCK=$RuntimeLock" -t $Image (Get-Location).Path
if ($LASTEXITCODE -ne 0) { throw 'Fixed runtime build failed.' }
$info = @(docker image inspect $Image | ConvertFrom-Json)
if (@($info).Count -ne 1) { throw 'Fixed runtime inspect returned no image.' }
$layers = @($info[0].RootFS.Layers)
if ($layers.Count -lt 1) { throw 'Fixed runtime has no RootFS layers.' }
$lockPath = Join-Path (Get-Location) 'docker\runtime.lock.json'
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
