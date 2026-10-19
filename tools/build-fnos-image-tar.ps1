param(
  [string]$Version = "",
  [string]$OutputDirectory = "artifacts\fnos-release",
  [string]$ServerImage = "",
  [string]$EdgeImage = "",
  [string]$AmaneImage = "ghcr.io/sqzw-x/amane:0.22.0",
  [string]$SourceRevision = ""
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = (Get-Content -Raw 'VERSION').Trim() }
if ($Version -notmatch '^[0-9]\.[0-9]\.[0-9]$') { throw "Invalid release version (must be x.y.z with single digits): $Version" }
if ([string]::IsNullOrWhiteSpace($ServerImage)) { $ServerImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:$Version" }
if ([string]::IsNullOrWhiteSpace($EdgeImage)) { $EdgeImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:$Version" }
if ([string]::IsNullOrWhiteSpace($SourceRevision)) {
  $SourceRevision = (git rev-parse HEAD).Trim()
  if ($LASTEXITCODE -ne 0) { throw 'git rev-parse HEAD failed' }
}
if ($SourceRevision -notmatch '^[0-9a-f]{40}$') { throw "Invalid full source revision: $SourceRevision" }
$maintenance = Join-Path (Get-Location) 'tools\lmm-maintenance.ps1'
if (-not (Test-Path -LiteralPath $maintenance -PathType Leaf)) { throw "LMM maintenance module missing: $maintenance" }
& $maintenance -Action PrepareBuild

function Get-ReleaseImage([string]$Reference) {
  $json = docker image inspect $Reference
  if ($LASTEXITCODE -ne 0) { throw "Required release image is unavailable: $Reference" }
  $item = @($json | ConvertFrom-Json)[0]
  if ($null -eq $item) { throw "Image inspect returned no data: $Reference" }
  $revision = [string]$item.Config.Labels.'org.opencontainers.image.revision'
  if ($revision -ne $SourceRevision) { throw "Release image revision mismatch: $Reference expected=$SourceRevision actual=$revision" }
  if ([string]$item.Os -ne 'linux' -or [string]$item.Architecture -ne 'amd64') {
    throw "Release image platform mismatch: $Reference expected=linux/amd64 actual=$($item.Os)/$($item.Architecture)"
  }
  if (@($item.RepoTags) -notcontains $Reference) { throw "Release image tag is missing: $Reference" }
  return $item
}

$server = Get-ReleaseImage $ServerImage
$edge = Get-ReleaseImage $EdgeImage
$amaneJson = docker image inspect $AmaneImage
if ($LASTEXITCODE -ne 0) { throw "Required Amane image is unavailable: $AmaneImage" }
$amane = @($amaneJson | ConvertFrom-Json)[0]
if ([string]$amane.Config.Labels.'org.opencontainers.image.version' -ne '0.22.0' -or
    [string]$amane.Config.Labels.'org.opencontainers.image.revision' -ne 'fd627d318839011c58e59b738d6822f505792390' -or
    [string]$amane.Os -ne 'linux' -or [string]$amane.Architecture -ne 'amd64') {
  throw 'Amane image must be verified 0.22.0 linux/amd64 revision fd627d318839011c58e59b738d6822f505792390'
}
$composeJson = docker compose -f 'fnos\app\docker\docker-compose.yaml' config --format json
if ($LASTEXITCODE -ne 0) { throw 'fnOS Compose config failed' }
$compose = $composeJson | ConvertFrom-Json -AsHashtable
if ([string]$compose['services']['localmediamanager-server']['image'] -ne $ServerImage) { throw 'Compose Server image does not match the release image tag' }
if ([string]$compose['services']['localmediamanager-remote-edge']['image'] -ne $EdgeImage) { throw 'Compose Remote Edge image does not match the release image tag' }

$outputRoot = Join-Path (Get-Location) $OutputDirectory
$output = Join-Path $outputRoot ("localmediamanager-images-{0}.tar" -f $Version)
New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
if (Test-Path -LiteralPath $output) { throw "Output already exists: $output" }

docker image save --output $output $ServerImage $EdgeImage $AmaneImage
if ($LASTEXITCODE -ne 0) { throw 'docker image save failed' }

$audit = Join-Path $env:TEMP ('lmm-image-tar-audit-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $audit -Force | Out-Null
try {
  tar -xf $output -C $audit manifest.json
  if ($LASTEXITCODE -ne 0) { throw 'image tar manifest extraction failed' }
  $manifestJson = Get-Content -Raw (Join-Path $audit 'manifest.json')
  $manifest = @(ConvertFrom-Json -InputObject $manifestJson | ForEach-Object { $_ })
  $tags = @($manifest | ForEach-Object { @($_.RepoTags) })
  $expected = @($ServerImage, $EdgeImage)
  if ($manifest.Count -ne 3) { throw "image tar must contain exactly three images (Server, Edge, Amane); manifests=$($manifest.Count)" }
  foreach ($reference in $expected) {
    if ($tags -notcontains $reference) { throw "image tar is missing expected tag: $reference" }
  }
  foreach ($reference in $tags) {
    if ($expected -notcontains $reference -and $reference -ne $AmaneImage) { throw "image tar contains unexpected tag: $reference" }
  }
  if (-not ($tags -contains $AmaneImage)) { throw 'image tar is missing the verified Amane tag' }
}
finally {
  if (Test-Path -LiteralPath $audit) { Remove-Item -LiteralPath $audit -Recurse -Force }
}

$hash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
Write-Output 'IMAGE_TAR_BUILD=PASS'
Write-Output 'IMAGE_TAR_CONTENTS=PASS'
Write-Output "IMAGE_TAR=$output"
Write-Output "IMAGE_TAR_SHA256=$hash"
Write-Output "SOURCE_REVISION=$SourceRevision"
Write-Output "SERVER_IMAGE=$ServerImage"
Write-Output "SERVER_IMAGE_ID=$($server.Id)"
Write-Output "EDGE_IMAGE=$EdgeImage"
Write-Output "EDGE_IMAGE_ID=$($edge.Id)"
Write-Output "AMANE_IMAGE=$AmaneImage"
Write-Output "AMANE_IMAGE_ID=$($amane.Id)"
