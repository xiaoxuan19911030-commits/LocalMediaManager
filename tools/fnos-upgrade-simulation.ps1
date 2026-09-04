$ErrorActionPreference = 'Stop'
$root = Join-Path $env:TEMP 'lmm-fnos-upgrade-sim-20260901'
New-Item -ItemType Directory -Path $root -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $root 'data') -Force | Out-Null
Set-Content -LiteralPath (Join-Path $root 'data\sentinel') -Value 'preserve-me' -NoNewline
$compose = Join-Path $root 'compose.yaml'
@'
name: lmm-upgrade-sim
services:
  server:
    image: alpine:3.20
    command: ["sh", "-c", "sleep 300"]
    volumes:
      - ./data:/data
  gateway:
    image: nginx:1.27-alpine
'@ | Set-Content -LiteralPath $compose -Encoding utf8
docker compose -f $compose -p lmm-upgrade-sim up -d
if ($LASTEXITCODE -ne 0) { throw 'simulation v1 create failed' }
$before = docker compose -f $compose -p lmm-upgrade-sim ps --services
docker compose -f $compose -p lmm-upgrade-sim stop
docker compose -f $compose -p lmm-upgrade-sim rm -sf
if ($LASTEXITCODE -ne 0) { throw 'simulation old container removal failed' }
(Get-Content -Raw $compose).Replace('alpine:3.20','alpine:3.21') | Set-Content -LiteralPath $compose -Encoding utf8
docker compose -f $compose -p lmm-upgrade-sim up -d
if ($LASTEXITCODE -ne 0) { throw 'simulation v2 create failed' }
$after = docker compose -f $compose -p lmm-upgrade-sim ps --services
$sentinel = Get-Content -Raw (Join-Path $root 'data\sentinel')
docker compose -f $compose -p lmm-upgrade-sim stop
docker compose -f $compose -p lmm-upgrade-sim rm -sf
if ($before -notcontains 'server' -or $after -notcontains 'server' -or $sentinel -ne 'preserve-me') { throw 'simulation assertions failed' }
Write-Output 'UPGRADE_SIMULATION=PASS'
Write-Output 'PROJECT=lmm-upgrade-sim'
Write-Output 'OLD_STOP_REMOVE_NEW_CREATE=PASS'
Write-Output 'DATA_SENTINEL_PRESERVED=PASS'
