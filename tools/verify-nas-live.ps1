[CmdletBinding()]
param(
  [string]$NasHost = '192.168.10.21',
  [int]$EdgePort = 47931,
  [int]$FnosPort = 5666,
  [string]$ExpectedVersion = '',
  [string]$FnosProfile = 'lmm-nas',
  [string]$FnosCliScript = 'C:\Users\Administrator\.gemini\config\plugins\fnos-nas\skills\fnos-cli\scripts\fnos-cli.ps1',
  [switch]$SkipFnosCli,
  [switch]$SkipTlsVerify,
  [switch]$DryRun,
  [string]$OutJson = ''
)

$ErrorActionPreference = 'Stop'

# Hard read-only whitelist for fnOS inspection commands.
$allowedCliCommands = @(
  @('app', 'status', 'localmediamanager'),
  @('docker', 'compose', 'ls'),
  @('docker', 'container', 'ls', '--all'),
  @('docker', 'image', 'ls')
)

$healthUrl = "https://${NasHost}:${EdgePort}/health"
$caUrl = "https://${NasHost}:${EdgePort}/ca.crt"

if ($DryRun) {
  Write-Output "NAS_LIVE_CHECK_MODE=DRY_RUN (no network calls made)"
  Write-Output "READONLY_HTTP_GET=$healthUrl"
  Write-Output "READONLY_HTTP_GET=$caUrl"
  foreach ($cmdArgs in $allowedCliCommands) {
    Write-Output ("READONLY_FNOS_CLI=--profile {0} --host {1} --port {2} {3}" -f $FnosProfile, $NasHost, $FnosPort, ($cmdArgs -join ' '))
  }
  Write-Output "VERIFY_NAS_LIVE=DRY_RUN_PASS"
  return
}

$handler = [System.Net.Http.HttpClientHandler]::new()
if ($SkipTlsVerify) {
  $handler.ServerCertificateCustomValidationCallback = [System.Net.Http.HttpClientHandler]::DangerousAcceptAnyServerCertificateValidator
}
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(10)

$report = [ordered]@{
  nasHost = $NasHost
  edgePort = $EdgePort
  expectedVersion = $ExpectedVersion
  checkedAt = (Get-Date).ToString('o')
  health = $null
  caCertificate = $null
  fnosCli = [ordered]@{}
  warnings = @()
  passed = $false
}

try {
  $healthResp = $client.GetAsync($healthUrl).GetAwaiter().GetResult()
  $healthBody = $healthResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
  if ([int]$healthResp.StatusCode -ne 200) {
    throw "Edge /health returned HTTP $([int]$healthResp.StatusCode): $healthBody"
  }
  $healthJson = $healthBody | ConvertFrom-Json -AsHashtable
  if ([string]$healthJson['product'] -ne 'Local Media Manager' -or [string]$healthJson['status'] -ne 'ok') {
    throw "Unexpected /health payload: $healthBody"
  }
  $actualVer = [string]$healthJson['version']
  if (-not [string]::IsNullOrWhiteSpace($ExpectedVersion) -and $actualVer -ne $ExpectedVersion) {
    throw "NAS version mismatch: expected=$ExpectedVersion actual=$actualVer"
  }
  $report['health'] = $healthJson
  Write-Output ("[OK] Edge /health: HTTP 200, version={0}, db={1}, configDb={2}" -f $actualVer, $healthJson['databaseAvailable'], $healthJson['configDatabaseAvailable'])

  $caResp = $client.GetAsync($caUrl).GetAwaiter().GetResult()
  $caBody = $caResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
  if ([int]$caResp.StatusCode -ne 200 -or $caBody -notmatch 'BEGIN CERTIFICATE') {
    throw "Edge /ca.crt check failed (HTTP $([int]$caResp.StatusCode))"
  }
  $report['caCertificate'] = @{ statusCode = [int]$caResp.StatusCode; validPem = $true }
  Write-Output "[OK] Edge /ca.crt: HTTP 200 (PEM valid)"

  if (-not $SkipFnosCli) {
    if (-not (Test-Path -LiteralPath $FnosCliScript -PathType Leaf)) {
      throw "fnos-cli script not found: $FnosCliScript (pass -SkipFnosCli to check HTTPS endpoints only)."
    }

    function Invoke-ReadOnlyFnosCli([string[]]$CmdArgs) {
      $joined = $CmdArgs -join ' '
      if ($joined -match '\b(login|logout|start|stop|restart|install|uninstall|remove|rm|delete|pull|create)\b|--yes') {
        throw "Refusing non-readonly fnos-cli arguments: $joined"
      }
      $allArgs = @('--profile', $FnosProfile, '--host', $NasHost, '--port', "$FnosPort") + $CmdArgs
      $out = & pwsh -NoProfile -File $FnosCliScript @allArgs 2>&1
      if ($LASTEXITCODE -ne 0) {
        throw "fnos-cli failed ($joined):`n$($out -join "`n")"
      }
      return ($out -join "`n")
    }

    foreach ($cmdArgs in $allowedCliCommands) {
      $key = $cmdArgs -join ' '
      $text = Invoke-ReadOnlyFnosCli $cmdArgs
      $report['fnosCli'][$key] = $text
      if ($key -eq 'docker compose ls' -and $text -match 'localmediamanager[23]') {
        $report['warnings'] += 'Detected duplicate compose project localmediamanager2/3'
        Write-Warning 'Detected duplicate compose project localmediamanager2/3'
      }
    }
    Write-Output "[OK] fnos-cli readonly queries completed (4 commands)"
  }

  $report['passed'] = $true
  if (-not [string]::IsNullOrWhiteSpace($OutJson)) {
    New-Item -ItemType Directory -Path (Split-Path -Parent ([IO.Path]::GetFullPath($OutJson))) -Force | Out-Null
    [IO.File]::WriteAllText($OutJson, ($report | ConvertTo-Json -Depth 6) + "`n", [Text.UTF8Encoding]::new($false))
    Write-Output "NAS_LIVE_REPORT=$OutJson"
  }
  Write-Output "VERIFY_NAS_LIVE=PASS"
} finally {
  $client.Dispose()
  $handler.Dispose()
}
