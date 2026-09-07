param(
  [string]$Version = "",
  [string]$Fnpack = ".codex-temp\fnpack.exe",
  [string]$OutputDirectory = "artifacts\fnpack-installfix",
  [string]$ServerImage = "",
  [string]$EdgeImage = "",
  [string]$SourceRevision = ""
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = (Get-Content -Raw 'VERSION').Trim() }
if ($Version -notmatch '^[0-9]\.[0-9]\.[0-9]$') { throw "Invalid release version (must be x.y.z with single digits): $Version" }
if ([string]::IsNullOrWhiteSpace($ServerImage)) { $ServerImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:$Version" }
if ([string]::IsNullOrWhiteSpace($EdgeImage)) { $EdgeImage = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:$Version" }
if ([string]::IsNullOrWhiteSpace($SourceRevision)) {
  $SourceRevision = (git rev-parse HEAD).Trim()
  $gitExitCode = $LASTEXITCODE
} else {
  $gitExitCode = 0
}
if ($gitExitCode -ne 0 -or $SourceRevision -notmatch '^[0-9a-f]{40}$') { throw "Invalid full source revision: $SourceRevision" }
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

$imageDirectory = Join-Path $staging 'app\docker\images'
$imageTar = Join-Path (Get-Location) ("tmp\release-images-{0}-{1}.tar" -f $Version, (Get-Date -Format 'yyyyMMddHHmmssfff'))
$imageBundle = Join-Path $imageDirectory 'release-images.tar.gz'
New-Item -ItemType Directory -Path $imageDirectory -Force | Out-Null

foreach ($image in @($ServerImage, $EdgeImage)) {
  $inspect = docker image inspect $image | ConvertFrom-Json
  if ($LASTEXITCODE -ne 0 -or $null -eq $inspect) { throw "Required release image is unavailable: $image" }
  $revision = [string]$inspect[0].Config.Labels.'org.opencontainers.image.revision'
  if ($revision -ne $SourceRevision) { throw "Release image revision mismatch: $image expected=$SourceRevision actual=$revision" }
}

try {
  docker image save --output $imageTar $ServerImage $EdgeImage
  if ($LASTEXITCODE -ne 0) { throw 'docker image save failed' }
  $input = [IO.File]::OpenRead($imageTar)
  try {
    $outputStream = [IO.File]::Create($imageBundle)
    try {
      $gzip = [IO.Compression.GZipStream]::new($outputStream, [IO.Compression.CompressionLevel]::Optimal, $false)
      try { $input.CopyTo($gzip) } finally { $gzip.Dispose() }
    }
    finally { $outputStream.Dispose() }
  }
  finally { $input.Dispose() }
}
finally {
  if (Test-Path -LiteralPath $imageTar) { Remove-Item -LiteralPath $imageTar -Force }
}

$bundleHash = (Get-FileHash -LiteralPath $imageBundle -Algorithm SHA256).Hash.ToLowerInvariant()
$metadata = @(
  "SERVER_IMAGE=$ServerImage"
  "EDGE_IMAGE=$EdgeImage"
  "SOURCE_REVISION=$SourceRevision"
  "BUNDLE_SHA256=$bundleHash"
) -join "`n"
[IO.File]::WriteAllText((Join-Path $imageDirectory 'release-images.env'), $metadata + "`n", [Text.UTF8Encoding]::new($false))
Write-Output "BUNDLED_IMAGES_SIZE=$((Get-Item -LiteralPath $imageBundle).Length)"
Write-Output "BUNDLED_IMAGES_SHA256=$bundleHash"
Write-Output "BUNDLED_IMAGES_REVISION=$SourceRevision"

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
