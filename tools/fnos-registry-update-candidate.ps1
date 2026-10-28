<#
.SYNOPSIS
  Isolated Docker Registry update candidate for LMM fnOS releases.

.DESCRIPTION
  This script is deliberately not part of the fnOS lifecycle callbacks. It
  resolves all runtime images from the selected Compose document and, when
  explicitly requested, fetches only missing or invalid images. It never
  starts Compose, changes Docker daemon configuration, touches volumes, or
  modifies a database/media directory.

  Docker pulls are layer-aware: an existing image store reuses blobs that are
  already present and downloads only missing blobs.  If the Registry cannot
  provide all Compose images, an offline docker-save tar can be loaded and
  verified as a complete first-install/upgrade fallback.
#>

[CmdletBinding()]
param(
  [ValidateSet('Plan', 'Apply')]
  [string]$Mode = 'Plan',
  [Parameter(Mandatory = $true)]
  [string]$ServerImage,
  [Parameter(Mandatory = $true)]
  [string]$EdgeImage,
  [string]$OfflineTar = '',
  [string]$ExpectedRevision = '',
  [string]$CurrentServerImage = '',
  [string]$CurrentEdgeImage = '',
  [string]$ComposeFile = 'fnos\app\docker\docker-compose.yaml',
  [string]$ReportPath = ''
)

$ErrorActionPreference = 'Stop'
$releaseReferences = @($ServerImage, $EdgeImage)

function Invoke-Docker([string[]]$Arguments) {
  $output = & docker @Arguments 2>&1
  $code = $LASTEXITCODE
  if ($code -ne 0) {
    throw "docker command failed (exit $code): docker $($Arguments -join ' ')"
  }
  return @($output)
}

function Get-ImageInfo([string]$Reference) {
  try {
    $json = Invoke-Docker @('image', 'inspect', $Reference) -join "`n"
    $items = @($json | ConvertFrom-Json)
    if ($items.Count -ne 1) { return $null }
    return $items[0]
  }
  catch {
    return $null
  }
}

function Test-Image([string]$Reference) {
  $item = Get-ImageInfo $Reference
  if ($null -eq $item) {
    return [pscustomobject]@{ Reference = $Reference; Present = $false; Valid = $false; Reason = 'missing' }
  }
  $revision = [string]$item.Config.Labels.'org.opencontainers.image.revision'
  $platformValid = ([string]$item.Os -eq 'linux' -and [string]$item.Architecture -eq 'amd64')
  $revisionValid = ($Reference -notin $releaseReferences -or [string]::IsNullOrWhiteSpace($ExpectedRevision) -or $revision -eq $ExpectedRevision)
  $tagValid = @($item.RepoTags) -contains $Reference
  $reason = if (-not $platformValid) { 'platform-mismatch' } elseif (-not $revisionValid) { 'revision-mismatch' } elseif (-not $tagValid) { 'tag-not-loadable' } else { 'ok' }
  return [pscustomobject]@{
    Reference = $Reference
    Present = $true
    Valid = ($platformValid -and $revisionValid -and $tagValid)
    Reason = $reason
    Id = [string]$item.Id
    Size = [int64]$item.Size
    Revision = $revision
  }
}

function Test-Registry([string[]]$References) {
  $results = foreach ($reference in $References) {
    try {
      # buildx understands OCI indexes emitted by current Docker versions;
      # docker manifest inspect rejects an OCI index on some fnOS/Docker builds.
      Invoke-Docker @('buildx', 'imagetools', 'inspect', $reference) | Out-Null
      [pscustomobject]@{ Reference = $reference; Available = $true; Error = '' }
    }
    catch {
      [pscustomobject]@{ Reference = $reference; Available = $false; Error = 'manifest-unavailable' }
    }
  }
  return @($results)
}

function Assert-OfflineTar([string]$Path, [string[]]$References) {
  if ([string]::IsNullOrWhiteSpace($Path)) { throw 'offline-tar-not-specified' }
  if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw 'offline-tar-missing' }
  $manifestDir = Join-Path ([IO.Path]::GetTempPath()) ('lmm-registry-manifest-' + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Path $manifestDir -Force | Out-Null
  try {
    & tar -xf $Path -C $manifestDir manifest.json
    if ($LASTEXITCODE -ne 0) { throw 'offline-tar-manifest-unreadable' }
    $manifest = @(Get-Content -Raw (Join-Path $manifestDir 'manifest.json') | ConvertFrom-Json)
    foreach ($entry in $manifest) {
      if (@($entry.RepoTags | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count -eq 0) {
        throw 'offline-tar-contains-untagged-image'
      }
    }
    $tags = @($manifest | ForEach-Object { @($_.RepoTags) } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)
    if ($tags.Count -ne $References.Count) { throw "offline-tar-image-count-mismatch:expected=$($References.Count):actual=$($tags.Count)" }
    foreach ($reference in $References) {
      if ($tags -notcontains $reference) { throw "offline-tar-missing-image:$reference" }
    }
    foreach ($tag in $tags) {
      if ($References -notcontains $tag) { throw "offline-tar-unexpected-image:$tag" }
    }
    return [pscustomobject]@{ Valid = $true; Size = (Get-Item -LiteralPath $Path).Length; Images = $tags }
  }
  finally {
    # The temporary directory contains only docker-save manifest metadata.
    Remove-Item -LiteralPath $manifestDir -Recurse -Force -ErrorAction SilentlyContinue
  }
}

$composeJson = (Invoke-Docker @('compose', '-f', $ComposeFile, 'config', '--format', 'json')) -join "`n"
$compose = $composeJson | ConvertFrom-Json -AsHashtable
$services = $compose['services']
$references = @(
  foreach ($service in $services.GetEnumerator()) {
    $reference = [string]$service.Value['image']
    if ([string]::IsNullOrWhiteSpace($reference)) { throw "compose-service-image-missing:$($service.Key)" }
    if ($reference.Contains('@')) { throw "compose-image-reference-not-loadable:$($service.Key)=$reference" }
    $slash = $reference.LastIndexOf('/')
    $colon = $reference.LastIndexOf(':')
    if ($colon -le $slash) { throw "compose-image-tag-missing:$($service.Key)=$reference" }
    if ($reference.Substring($colon + 1) -eq 'latest') { throw "compose-floating-latest-tag-breaks-missing-policy:$($service.Key)=$reference" }
    if ([string]$service.Value['pull_policy'] -ne 'missing') { throw "compose-pull-policy-must-be-missing:$($service.Key)" }
    $reference
  }
)
$references = @($references | Select-Object -Unique)
if ($references -notcontains $ServerImage -or [string]$services['localmediamanager-server']['image'] -ne $ServerImage) { throw 'compose-server-image-mismatch' }
if ($references -notcontains $EdgeImage -or [string]$services['localmediamanager-remote-edge']['image'] -ne $EdgeImage) { throw 'compose-edge-image-mismatch' }
if ($references.Count -lt 3) { throw "compose-image-set-too-small:$($references.Count)" }
$before = @($references | ForEach-Object { Test-Image $_ })
$projectName = [string]$compose['name']
if ([string]::IsNullOrWhiteSpace($projectName)) { $projectName = 'localmediamanager' }
$installedIds = @(Invoke-Docker @('container', 'ls', '--all', '--quiet', '--filter', "label=com.docker.compose.project=$projectName", '--filter', 'label=com.docker.compose.service=localmediamanager-server'))
$installedImages = @(
  foreach ($containerId in $installedIds) {
    $containerJson = (Invoke-Docker @('container', 'inspect', $containerId)) -join "`n"
    $container = @($containerJson | ConvertFrom-Json)[0]
    if ($null -ne $container -and -not [string]::IsNullOrWhiteSpace([string]$container.Config.Image)) { [string]$container.Config.Image }
  }
)
$currentReferences = @($CurrentServerImage, $CurrentEdgeImage) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
$currentImages = @(
  foreach ($reference in @($installedImages + $currentReferences | Select-Object -Unique)) {
    $item = Get-ImageInfo $reference
    [pscustomobject]@{ Reference = $reference; Present = ($null -ne $item); Id = if ($item) { [string]$item.Id } else { '' } }
  }
)
$existingRelease = ($installedImages.Count -gt 0 -or $currentReferences.Count -gt 0)
$missingReferences = @($before | Where-Object { -not $_.Valid } | Select-Object -ExpandProperty Reference)
$registry = @(Test-Registry $missingReferences)
$allLocal = @($before | Where-Object { -not $_.Valid }).Count -eq 0
$registryAvailable = ($missingReferences.Count -eq 0 -or @($registry | Where-Object { -not $_.Available }).Count -eq 0)
$offline = $null
if (-not [string]::IsNullOrWhiteSpace($OfflineTar)) {
  try { $offline = Assert-OfflineTar $OfflineTar $references }
  catch { $offline = [pscustomobject]@{ Valid = $false; Error = $_.Exception.Message; Size = 0 } }
}

$source = if ($allLocal) { 'local-complete' } elseif ($registryAvailable) { 'registry-layered' } elseif ($offline -and $offline.Valid) { 'offline-tar' } else { 'unavailable' }
$plan = [ordered]@{
  Mode = $Mode
  ComposeProject = $projectName
  FirstInstall = (-not $existingRelease)
  ExistingRelease = $existingRelease
  LocalComplete = $allLocal
  RequiredImageCount = $references.Count
  RequiredImages = $references
  MissingImages = $missingReferences
  InstalledImages = $installedImages
  RegistryAvailable = $registryAvailable
  OfflineAvailable = [bool]($offline -and $offline.Valid)
  SelectedSource = $source
  CurrentImages = $currentImages
  Images = $before
  Registry = $registry
  Offline = $offline
}

if ($Mode -eq 'Apply') {
  if ($source -eq 'registry-layered') {
    try {
      $pullResults = @()
      foreach ($reference in $missingReferences) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        Invoke-Docker @('pull', $reference) | ForEach-Object { Write-Output $_ }
        $sw.Stop()
        $pullResults += [pscustomobject]@{ Reference = $reference; Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 3) }
      }
      $plan.RegistryPulls = $pullResults
      $after = @($references | ForEach-Object { Test-Image $_ })
      if (@($after | Where-Object { -not $_.Valid }).Count -ne 0) { throw 'image-verification-failed-after-registry-pull' }
      $plan.RegistryPullStatus = 'completed'
    }
    catch {
      $plan.RegistryPullStatus = 'failed'
      # Do not echo raw Docker errors: credential helpers and private Registry
      # endpoints can include sensitive details in their diagnostics.
      $plan.RegistryPullFailure = 'pull-or-verification-failed'
      if (-not ($offline -and $offline.Valid)) { throw 'registry-pull-failed-and-no-valid-offline-tar' }
      $plan.FallbackReason = 'registry-pull-failed'
      $source = 'offline-tar'
    }
  }
  if ($source -eq 'offline-tar') {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Docker @('load', '--input', $OfflineTar) | ForEach-Object { Write-Output $_ }
    $sw.Stop()
    $plan.LoadSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 3)
    $plan.SelectedSource = 'offline-tar'
  }
  elseif ($source -eq 'local-complete') {
    Write-Output 'IMAGE_UPDATE=SKIPPED_LOCAL_COMPLETE'
  }
  elseif ($source -eq 'unavailable') {
    throw 'registry-and-offline-source-unavailable'
  }
  $after = @($references | ForEach-Object { Test-Image $_ })
  if (@($after | Where-Object { -not $_.Valid }).Count -ne 0) { throw 'image-verification-failed-after-update' }
  $plan.ImagesAfter = $after
}

if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
  $parent = Split-Path -Parent $ReportPath
  if (-not [string]::IsNullOrWhiteSpace($parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
  [IO.File]::WriteAllText($ReportPath, ($plan | ConvertTo-Json -Depth 8) + "`n", [Text.UTF8Encoding]::new($false))
}

$plan | ConvertTo-Json -Depth 8
exit 0
