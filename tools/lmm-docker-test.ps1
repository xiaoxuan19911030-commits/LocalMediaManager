param(
  [ValidateSet('build', 'config', 'up', 'status', 'logs', 'health', 'down')]
  [string]$Action = 'status',
  [string]$Image = '',
  [switch]$RemoveVolumes
)

$ErrorActionPreference = 'Stop'
$compose = Join-Path (Get-Location) 'docker\compose.test.yml'
if (-not (Test-Path -LiteralPath $compose)) { throw "Test compose not found: $compose" }
$maintenance = Join-Path (Get-Location) 'tools\lmm-maintenance.ps1'
if (-not (Test-Path -LiteralPath $maintenance -PathType Leaf)) { throw "LMM maintenance module missing: $maintenance" }
if ($RemoveVolumes) { throw 'Volume deletion is disabled; LMM test data volumes are protected.' }

if ([string]::IsNullOrWhiteSpace($Image)) {
  $Image = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:$((Get-Content -Raw 'VERSION').Trim())"
}
$env:LMM_TEST_IMAGE = $Image

switch ($Action) {
  'build' {
    & $maintenance -Action PrepareBuild
    & $maintenance -Action DockerBeforeTest
    $builders = @(docker buildx ls --format '{{.Name}}')
    if ($LASTEXITCODE -ne 0) { throw 'Unable to enumerate Docker builders.' }
    if ($builders -notcontains 'lmm-test-builder') {
      docker buildx create --name lmm-test-builder --driver docker-container | Out-Null
      if ($LASTEXITCODE -ne 0) { throw 'Unable to create the dedicated LMM test builder.' }
      & $maintenance -Action RegisterBuilder
    }
    & $maintenance -Action AssertBuilderOwned
    if ($LASTEXITCODE -ne 0) { throw 'Dedicated LMM test builder ownership check failed.' }
    & (Join-Path (Get-Location) 'tools\build-lmm-runtime.ps1') -Builder 'lmm-test-builder'
    if ($LASTEXITCODE -ne 0) { throw 'Fixed LMM runtime build failed.' }
    $revision = (git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $revision -notmatch '^[0-9a-f]{40}$') { throw 'Cannot identify LMM test source revision.' }
    docker buildx build --builder lmm-test-builder --load --platform linux/amd64 -f (Join-Path (Get-Location) 'docker\Dockerfile') `
      --build-arg "SOURCE_REVISION=$revision" `
      --label 'lmm.local-test=true' --label 'lmm.project=local-media-manager' `
      -t 'lmm-local-test:current' (Get-Location).Path
    if ($LASTEXITCODE -ne 0) { throw 'LMM local test image build failed; builder and diagnostic state were retained.' }
    & $maintenance -Action DockerBeforeTest
  }
  'config' { docker compose -f $compose -p lmm-test config }
  'up' {
    & $maintenance -Action DockerBeforeTest
    docker compose -f $compose -p lmm-test up -d --remove-orphans
  }
  'status' { docker compose -f $compose -p lmm-test ps }
  'logs' { docker compose -f $compose -p lmm-test logs --tail 200 }
  'health' {
    $response = Invoke-WebRequest -UseBasicParsing http://127.0.0.1:47851/health -TimeoutSec 5
    Write-Output "SERVER_HTTP=$($response.StatusCode)"
    Write-Output $response.Content
  }
  'down' {
    docker compose -f $compose -p lmm-test down
    if ($LASTEXITCODE -eq 0) { & $maintenance -Action DockerAfterTest }
  }
}
if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
