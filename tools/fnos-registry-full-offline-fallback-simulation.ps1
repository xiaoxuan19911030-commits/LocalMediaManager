<#
.SYNOPSIS
  Exercises the registry candidate's full seven-image offline fallback.

.DESCRIPTION
  Creates unique loopback-only aliases for the current Compose image set,
  saves those aliases to a temporary docker-save archive, removes only those
  aliases, then runs the candidate in Apply mode with Registry unavailable.
  It never runs Compose services or changes containers, volumes, data, or the
  Docker daemon configuration.
#>
[CmdletBinding()]
param(
  [string]$ComposeFile = 'fnos\app\docker\docker-compose.yaml',
  [string]$CandidateScript = 'tools\fnos-registry-update-candidate.ps1'
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Get-Location).Path
$composeSource = (Resolve-Path -LiteralPath $ComposeFile).Path
$candidatePath = (Resolve-Path -LiteralPath $CandidateScript).Path
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
if (-not $tempRoot.EndsWith([IO.Path]::DirectorySeparatorChar)) {
  $tempRoot += [IO.Path]::DirectorySeparatorChar
}
$testRoot = Join-Path $tempRoot ('lmm-registry-full-offline-' + [guid]::NewGuid().ToString('N'))
$archive = Join-Path $testRoot 'all-compose-images.tar'
$testCompose = Join-Path $testRoot 'compose.yaml'
$reportPath = Join-Path $testRoot 'candidate-report.json'
$aliasByService = @{}
$aliasReferences = [System.Collections.Generic.List[string]]::new()
$sourceByAlias = @{}
$result = [ordered]@{ Result = 'FAILED'; Scope = 'local-docker-only'; ExpectedImageCount = 7 }

function Invoke-Docker([string[]]$Arguments) {
  $previousPreference = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try {
    $output = & docker @Arguments 2>&1
    $code = $LASTEXITCODE
  }
  finally {
    $ErrorActionPreference = $previousPreference
  }
  if ($code -ne 0) {
    # Avoid forwarding Docker credential-helper or Registry diagnostics.
    throw ('docker-command-failed:' + ($Arguments -join ' '))
  }
  return @($output)
}

function Get-Image([string]$Reference) {
  $raw = Invoke-Docker @('image', 'inspect', $Reference) -join "`n"
  $items = @($raw | ConvertFrom-Json)
  if ($items.Count -ne 1) { throw 'image-inspect-result-invalid' }
  return $items[0]
}

try {
  New-Item -ItemType Directory -Path $testRoot | Out-Null
  $composeJson = (Invoke-Docker @('compose', '-f', $composeSource, 'config', '--format', 'json')) -join "`n"
  $compose = $composeJson | ConvertFrom-Json -AsHashtable
  $services = $compose['services']
  if ($services.Count -ne 7) { throw ('expected-seven-compose-services:' + $services.Count) }

  $yaml = Get-Content -Raw -LiteralPath $composeSource
  $sourceReferences = [System.Collections.Generic.List[string]]::new()
  $testId = [guid]::NewGuid().ToString('N')
  foreach ($service in $services.GetEnumerator()) {
    $sourceReference = [string]$service.Value['image']
    if ([string]::IsNullOrWhiteSpace($sourceReference)) { throw ('compose-image-missing:' + $service.Key) }
    if ([string]$service.Value['pull_policy'] -ne 'missing') { throw ('compose-pull-policy-invalid:' + $service.Key) }
    if ($sourceReferences.Contains($sourceReference)) { throw 'compose-image-reference-not-unique' }

    $alias = '127.0.0.1:1/lmm-' + $service.Key + ':' + $testId
    Invoke-Docker @('image', 'tag', $sourceReference, $alias) | Out-Null
    $aliasReferences.Add($alias)
    $sourceByAlias[$alias] = $sourceReference
    $aliasByService[$service.Key] = $alias
    $sourceReferences.Add($sourceReference)
    $yaml = $yaml.Replace($sourceReference, $alias)
  }

  [IO.File]::WriteAllText($testCompose, $yaml, [Text.UTF8Encoding]::new($false))
  $tempConfig = (Invoke-Docker @('compose', '-f', $testCompose, 'config', '--format', 'json')) -join "`n"
  $tempServices = ($tempConfig | ConvertFrom-Json -AsHashtable)['services']
  if ($tempServices.Count -ne 7) { throw 'temporary-compose-image-count-mismatch' }

  $serverOriginal = [string]$services['localmediamanager-server']['image']
  $edgeOriginal = [string]$services['localmediamanager-remote-edge']['image']
  $serverInfo = Get-Image $serverOriginal
  $serverRevision = [string]$serverInfo.Config.Labels.'org.opencontainers.image.revision'
  if ([string]::IsNullOrWhiteSpace($serverRevision)) { throw 'server-image-revision-missing' }
  $result.SourceRevision = $serverRevision
  $result.SourceReferences = @($sourceReferences.ToArray())

  $beforeContainers = @(Invoke-Docker @('container', 'ls', '--all', '--quiet'))
  $tagArgs = $aliasReferences.ToArray()
  $saveArguments = @('image', 'save', '--output', $archive) + $tagArgs
  Invoke-Docker $saveArguments | Out-Null

  foreach ($alias in $aliasReferences.ToArray()) {
    Invoke-Docker @('image', 'rm', $alias) | Out-Null
  }
  $missing = [System.Collections.Generic.List[string]]::new()
  foreach ($alias in $aliasReferences) {
    $present = $true
    try { Get-Image $alias | Out-Null } catch { $present = $false }
    if (-not $present) { $missing.Add($alias) }
  }
  if ($missing.Count -ne 7) { throw ('alias-tags-not-removed:' + (7 - $missing.Count)) }
  $result.ImagesAbsentBeforeFallback = $missing.Count
  $result.OfflineArchiveBytes = (Get-Item -LiteralPath $archive).Length

  $pwsh = (Get-Command pwsh -ErrorAction Stop).Source
  & $pwsh -NoProfile -File $candidatePath `
    -Mode Apply `
    -ServerImage $aliasByService['localmediamanager-server'] `
    -EdgeImage $aliasByService['localmediamanager-remote-edge'] `
    -ExpectedRevision $serverRevision `
    -CurrentServerImage $serverOriginal `
    -CurrentEdgeImage $edgeOriginal `
    -OfflineTar $archive `
    -ComposeFile $testCompose `
    -ReportPath $reportPath | Out-Null
  $candidateExit = $LASTEXITCODE
  if ($candidateExit -ne 0) { throw ('candidate-apply-failed:' + $candidateExit) }

  $report = Get-Content -Raw -LiteralPath $reportPath | ConvertFrom-Json
  if ([string]$report.SelectedSource -ne 'offline-tar') { throw ('fallback-source-mismatch:' + $report.SelectedSource) }
  if ([bool]$report.RegistryAvailable) { throw 'loopback-registry-unexpectedly-available' }
  $loaded = @($aliasReferences | ForEach-Object { Get-Image $_ })
  if ($loaded.Count -ne 7) { throw ('loaded-image-count-mismatch:' + $loaded.Count) }
  if (@($loaded | Where-Object { $_.Os -ne 'linux' -or $_.Architecture -ne 'amd64' }).Count -ne 0) {
    throw 'loaded-image-platform-mismatch'
  }
  foreach ($serviceName in @('localmediamanager-server', 'localmediamanager-remote-edge')) {
    $info = Get-Image $aliasByService[$serviceName]
    if ([string]$info.Config.Labels.'org.opencontainers.image.revision' -ne $serverRevision) {
      throw ('loaded-release-revision-mismatch:' + $serviceName)
    }
  }
  foreach ($alias in $aliasReferences) {
    $expectedSource = [string]$sourceByAlias[$alias]
    if ((Get-Image $expectedSource).Id -ne (Get-Image $alias).Id) {
      throw ('source-image-id-changed:' + $expectedSource)
    }
  }
  $afterContainers = @(Invoke-Docker @('container', 'ls', '--all', '--quiet'))
  if (Compare-Object ($beforeContainers | Sort-Object) ($afterContainers | Sort-Object)) {
    throw 'container-set-changed-during-image-fallback'
  }

  $result.RegistryUnavailable = $true
  $result.CandidateSelectedOfflineTar = $true
  $result.CandidateSelectedSource = [string]$report.SelectedSource
  $result.OfflineAvailable = [bool]$report.OfflineAvailable
  $result.RegistryAvailable = [bool]$report.RegistryAvailable
  $result.LoadSeconds = [double]$report.LoadSeconds
  $result.LoadedImageCount = $loaded.Count
  $result.AllImagesLinuxAmd64 = $true
  $result.OriginalImageIdsUnchanged = $true
  $result.ContainerSetUnchanged = $true
  $result.Result = 'PASS'
}
finally {
  foreach ($alias in $aliasReferences.ToArray()) {
    try { Invoke-Docker @('image', 'rm', $alias) | Out-Null } catch { }
  }
  if (Test-Path -LiteralPath $testRoot) {
    $resolvedRoot = [IO.Path]::GetFullPath($testRoot)
    if (-not $resolvedRoot.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
        -not (Split-Path -Leaf $resolvedRoot).StartsWith('lmm-registry-full-offline-')) {
      throw 'unsafe-test-cleanup-path'
    }
    Remove-Item -LiteralPath $resolvedRoot -Recurse -Force -ErrorAction SilentlyContinue
  }
}

$result | ConvertTo-Json -Depth 8
