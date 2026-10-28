<#
.SYNOPSIS
  Verifies Compose keeps a healthy old service when Registry pull fails and
  can retry from a manually loaded offline image archive.

.DESCRIPTION
  Uses only unique local image tags, a temporary bind directory, and a loopback
  Registry reference with no listener. It never contacts GHCR or fnOS and never
  uses or changes Docker global proxy settings.
#>
[CmdletBinding()]
param(
  [string]$BaseImage = 'alpine:3.21',
  [string]$TestRoot = '',
  [string]$ReportPath = ''
)

$ErrorActionPreference = 'Stop'
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
if (-not $tempRoot.EndsWith([IO.Path]::DirectorySeparatorChar)) { $tempRoot += [IO.Path]::DirectorySeparatorChar }
$root = if ([string]::IsNullOrWhiteSpace($TestRoot)) {
  Join-Path $tempRoot ('lmm-compose-fallback-' + [guid]::NewGuid().ToString('N'))
} else {
  [IO.Path]::GetFullPath($TestRoot)
}
if (-not $root.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
    -not (Split-Path -Leaf $root).StartsWith('lmm-compose-fallback-')) { throw 'unsafe-test-root' }
$data = Join-Path $root 'data'
$compose = Join-Path $root 'compose.yaml'
$archive = Join-Path $root 'candidate.tar'
$project = 'lmm-compose-fallback-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$port = Get-Random -Minimum 54000 -Maximum 56000
$repository = "127.0.0.1:$port/lmm-server"
$oldImage = "$($repository):old"
$candidateImage = "$($repository):candidate"
$result = [ordered]@{ Project = $project; PullPolicy = 'missing'; RegistryReference = $repository; Result = 'FAILED' }

function Invoke-Docker([string[]]$Arguments) {
  $previousPreference = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try {
    $output = & docker @Arguments 2>&1
    $code = $LASTEXITCODE
  }
  finally { $ErrorActionPreference = $previousPreference }
  return [pscustomobject]@{ Code = $code; Output = @($output) }
}

function Write-Compose([string]$Image) {
  $escapedData = $data -replace '\\', '/'
  @"
services:
  server:
    image: $Image
    pull_policy: missing
    command: ["sh", "-c", "while true; do sleep 3600; done"]
    restart: "no"
    volumes:
      - "${escapedData}:/data"
"@ | Set-Content -LiteralPath $compose -Encoding utf8
}

function Assert-Docker([string[]]$Arguments, [string]$ErrorCode) {
  $response = Invoke-Docker $Arguments
  if ($response.Code -ne 0) { throw $ErrorCode }
  return $response.Output
}

try {
  New-Item -ItemType Directory -Path $data -Force | Out-Null
  [IO.File]::WriteAllText((Join-Path $data 'offline-sentinel.txt'), 'preserve', [Text.UTF8Encoding]::new($false))
  Assert-Docker @('image', 'inspect', $BaseImage) 'base-image-not-cached' | Out-Null
  Assert-Docker @('image', 'tag', $BaseImage, $oldImage) 'old-image-tag-failed' | Out-Null
  Write-Compose $oldImage
  Assert-Docker @('compose', '-f', $compose, '-p', $project, 'up', '-d', '--pull', 'missing', '--no-build') 'old-service-start-failed' | Out-Null
  $oldId = (Assert-Docker @('compose', '-f', $compose, '-p', $project, 'ps', '-q', 'server') 'old-service-container-missing') -join ''
  if ([string]::IsNullOrWhiteSpace($oldId)) { throw 'old-service-container-missing' }
  $result.OldContainerId = $oldId
  $result.OldImage = $oldImage

  # This unique loopback Registry port has no listener.  The target image tag
  # is absent locally, so a pull attempt must fail before replacing the old
  # container. No remote Registry or WAN endpoint can be contacted.
  Write-Compose $candidateImage
  $failedUpdate = Invoke-Docker @('compose', '-f', $compose, '-p', $project, 'up', '-d', '--force-recreate', '--pull', 'missing', '--no-build')
  if ($failedUpdate.Code -eq 0) { throw 'unavailable-registry-update-unexpectedly-succeeded' }
  $oldState = (Assert-Docker @('inspect', '--format', '{{.State.Running}}|{{.Config.Image}}', $oldId) 'old-container-inspect-failed') -join ''
  $oldStateParts = $oldState -split '\|', 2
  if ($oldStateParts.Count -ne 2 -or $oldStateParts[0] -ne 'true' -or $oldStateParts[1] -ne $oldImage) {
    throw ('old-container-not-preserved-after-pull-failure state=' + $oldState)
  }
  if ([IO.File]::ReadAllText((Join-Path $data 'offline-sentinel.txt')) -ne 'preserve') { throw 'data-sentinel-changed-after-pull-failure' }
  $result.RegistryPullFailureDetected = $true
  $result.OldContainerPreserved = $true
  $result.DataSentinelPreservedAfterFailure = $true

  # Simulate the user's existing offline procedure: prepare an exact-tag
  # docker-save archive, remove only this test tag, load the archive, then retry.
  Assert-Docker @('image', 'tag', $BaseImage, $candidateImage) 'candidate-image-tag-failed' | Out-Null
  Assert-Docker @('save', '--output', $archive, $candidateImage) 'offline-archive-save-failed' | Out-Null
  Assert-Docker @('image', 'rm', $candidateImage) 'temporary-candidate-tag-removal-failed' | Out-Null
  Assert-Docker @('load', '--input', $archive) 'offline-archive-load-failed' | Out-Null
  Write-Compose $candidateImage
  Assert-Docker @('compose', '-f', $compose, '-p', $project, 'up', '-d', '--force-recreate', '--pull', 'missing', '--no-build') 'offline-compose-retry-failed' | Out-Null
  $candidateId = (Assert-Docker @('compose', '-f', $compose, '-p', $project, 'ps', '-q', 'server') 'candidate-container-missing') -join ''
  $candidateState = (Assert-Docker @('inspect', '--format', '{{.State.Running}}|{{.Config.Image}}', $candidateId) 'candidate-container-inspect-failed') -join ''
  $candidateStateParts = $candidateState -split '\|', 2
  if ($candidateStateParts.Count -ne 2 -or $candidateStateParts[0] -ne 'true' -or $candidateStateParts[1] -ne $candidateImage) { throw ('offline-candidate-not-running state=' + $candidateState) }
  if ([IO.File]::ReadAllText((Join-Path $data 'offline-sentinel.txt')) -ne 'preserve') { throw 'data-sentinel-changed-after-offline-retry' }
  $result.CandidateImage = $candidateImage
  $result.CandidateRunningAfterOfflineLoad = $true
  $result.DataSentinelPreservedAfterOfflineRetry = $true
  $result.OfflineArchiveBytes = (Get-Item -LiteralPath $archive).Length
  $result.Result = 'PASS'
}
finally {
  try { Invoke-Docker @('compose', '-f', $compose, '-p', $project, 'down', '--remove-orphans') | Out-Null } catch { }
  try { Invoke-Docker @('image', 'rm', $oldImage, $candidateImage) | Out-Null } catch { }
  if (Test-Path -LiteralPath $root) {
    $resolvedRoot = [IO.Path]::GetFullPath($root)
    if (-not $resolvedRoot.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'unsafe-test-cleanup-path' }
    Remove-Item -LiteralPath $resolvedRoot -Recurse -Force -ErrorAction SilentlyContinue
  }
}

if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
  $parent = Split-Path -Parent $ReportPath
  if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
  [IO.File]::WriteAllText($ReportPath, ($result | ConvertTo-Json -Depth 5) + "`n", [Text.UTF8Encoding]::new($false))
}
$result | ConvertTo-Json -Depth 5
