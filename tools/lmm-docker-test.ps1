param(
  [ValidateSet('config', 'up', 'status', 'logs', 'health', 'down')]
  [string]$Action = 'status',
  [string]$Image = '',
  [switch]$RemoveVolumes
)

$ErrorActionPreference = 'Stop'
$compose = Join-Path (Get-Location) 'docker\compose.test.yml'
if (-not (Test-Path -LiteralPath $compose)) { throw "Test compose not found: $compose" }

if ([string]::IsNullOrWhiteSpace($Image)) {
  $Image = "ghcr.io/xiaoxuan19911030-commits/localmediamanager-server:$((Get-Content -Raw 'VERSION').Trim())"
}
$env:LMM_TEST_IMAGE = $Image

switch ($Action) {
  'config' { docker compose -f $compose -p lmm-test config }
  'up' { docker compose -f $compose -p lmm-test up -d }
  'status' { docker compose -f $compose -p lmm-test ps }
  'logs' { docker compose -f $compose -p lmm-test logs --tail 200 }
  'health' {
    $response = Invoke-WebRequest -UseBasicParsing http://127.0.0.1:47851/health -TimeoutSec 5
    Write-Output "SERVER_HTTP=$($response.StatusCode)"
    Write-Output $response.Content
  }
  'down' {
    if ($RemoveVolumes) { docker compose -f $compose -p lmm-test down -v }
    else { docker compose -f $compose -p lmm-test down }
  }
}
if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
