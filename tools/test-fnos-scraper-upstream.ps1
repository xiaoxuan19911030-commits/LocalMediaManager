[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$NodeConfigPath,

    [string]$SelectedNode = 'Japan-Tokyo'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$network = 'lmm-scraper-egress-test'
$egress = 'lmm-xray-egress-test'
$proxy = 'lmm-scraper-proxy-test'
$metatube = 'lmm-scraper-metatube-test'
$proxyRoot = Join-Path $repoRoot 'fnos\app\docker\scraper-proxy'
$egressRoot = Join-Path $repoRoot 'fnos\app\docker\xray-egress'
$nodeConfig = (Resolve-Path -LiteralPath $NodeConfigPath).Path
$xrayImage = 'docker.io/teddysun/xray:26.9.9@sha256:0b86108225086a4bf831f6250c102c0d5ee162a5afa01417000c8b77d8e081d5'

function Invoke-Docker {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & docker @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "docker command failed: docker $($Arguments -join ' ')"
    }
}

function Remove-TestDockerState {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'SilentlyContinue'
    foreach ($container in @($proxy, $metatube, $egress)) {
        & docker container inspect $container *> $null
        if ($LASTEXITCODE -eq 0) {
            & docker stop -t 1 $container *> $null
            & docker rm $container *> $null
        }
    }
    & docker network inspect $network *> $null
    if ($LASTEXITCODE -eq 0) {
        & docker network rm $network *> $null
    }
    $ErrorActionPreference = $previousPreference
}

function Wait-Tcp {
    param([string]$Container, [int]$Port)
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        Start-Sleep -Milliseconds 500
        & docker run --rm --network $network alpine:3.20 nc -z $Container $Port 2>$null
        if ($LASTEXITCODE -eq 0) { return }
    }
    $state = (& docker inspect $Container --format '{{.State.Status}}/{{.State.ExitCode}}' 2>$null | Out-String).Trim()
    throw "container port did not become ready: container=$Container port=$Port state=$state"
}

function Read-ContainerLogs {
    param([string]$Container)
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $result = (& docker logs $Container 2>&1 | ForEach-Object { $_.ToString() } | Out-String)
    $ErrorActionPreference = $previousPreference
    return $result
}

try {
    Remove-TestDockerState
    Invoke-Docker -Arguments @('network', 'create', $network) | Out-Null

    Invoke-Docker -Arguments @(
        'run', '-d', '--name', $egress, '--network', $network, '--network-alias', 'xray-egress',
        '--env', "LMM_XRAY_EGRESS_NODE=$SelectedNode",
        '--mount', "type=bind,source=$(Join-Path $egressRoot 'entrypoint.sh'),target=/opt/lmm-xray-egress/entrypoint.sh,readonly",
        '--mount', "type=bind,source=$nodeConfig,target=/etc/lmm-xray-egress/node.yaml,readonly",
        '--entrypoint', '/bin/sh', $xrayImage, '/opt/lmm-xray-egress/entrypoint.sh'
    ) | Out-Null
    Wait-Tcp -Container $egress -Port 18080

    Invoke-Docker -Arguments @(
        'run', '-d', '--name', $proxy, '--network', $network, '--network-alias', 'scraper-proxy',
        '--mount', "type=bind,source=$(Join-Path $proxyRoot 'squid.conf'),target=/opt/lmm-scraper-proxy/squid.conf,readonly",
        '--mount', "type=bind,source=$(Join-Path $proxyRoot 'entrypoint.sh'),target=/opt/lmm-scraper-proxy/entrypoint.sh,readonly",
        '--mount', "type=bind,source=$(Join-Path $proxyRoot 'upstream.conf'),target=/etc/lmm-scraper-proxy/upstream.conf,readonly",
        '--entrypoint', '/bin/sh', 'ubuntu/squid:latest', '/opt/lmm-scraper-proxy/entrypoint.sh'
    ) | Out-Null
    Wait-Tcp -Container $proxy -Port 17890

    Invoke-Docker -Arguments @(
        'run', '-d', '--name', $metatube, '--network', $network, '--network-alias', 'metatube',
        '--env', 'HTTP_PROXY=http://scraper-proxy:17890',
        '--env', 'HTTPS_PROXY=http://scraper-proxy:17890',
        '--env', 'ALL_PROXY=http://scraper-proxy:17890',
        '--env', 'http_proxy=http://scraper-proxy:17890',
        '--env', 'https_proxy=http://scraper-proxy:17890',
        '--env', 'all_proxy=http://scraper-proxy:17890',
        '--env', 'NO_PROXY=localhost,127.0.0.1,::1,metatube,scraper-proxy,xray-egress',
        '--env', 'no_proxy=localhost,127.0.0.1,::1,metatube,scraper-proxy,xray-egress',
        'ghcr.io/metatube-community/metatube-server:latest', '-dsn', '/tmp/metatube.db'
    ) | Out-Null

    $metatubeReady = $false
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        Start-Sleep -Milliseconds 500
        & docker run --rm --network $network alpine:3.20 wget -qO- http://metatube:8080/ 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { $metatubeReady = $true; break }
    }
    if (-not $metatubeReady) { throw 'metatube internal direct probe failed' }
    $logsBeforeExternal = Read-ContainerLogs -Container $proxy
    if ($logsBeforeExternal -match 'metatube:8080') { throw 'internal MetaTube probe traversed scraper proxy' }

    $countryOutput = & docker run --rm --network $network --entrypoint /usr/bin/curl `
        nginx:1.27-alpine --fail --silent --show-error `
        --proxy http://scraper-proxy:17890 https://ipinfo.io/country
    $countryExitCode = $LASTEXITCODE
    $country = ($countryOutput | Out-String).Trim()
    if ($countryExitCode -ne 0 -or $country -ne 'JP') {
        throw 'external probe did not use the selected Japanese egress'
    }

    Start-Sleep -Seconds 1
    $proxyLogs = Read-ContainerLogs -Container $proxy
    if ($proxyLogs -notmatch '(?:FIRSTUP|HIER)_PARENT') {
        throw 'Squid log does not prove Xray parent usage'
    }
    if ($proxyLogs -match 'HIER_DIRECT') {
        throw 'Squid used a direct route'
    }

    Invoke-Docker -Arguments @('stop', '-t', '1', $egress) | Out-Null
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & docker run --rm --network $network --entrypoint /usr/bin/curl `
        nginx:1.27-alpine --fail --silent --show-error --max-time 5 `
        --proxy http://scraper-proxy:17890 http://example.com/ *> $null
    $failClosedExitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousPreference
    if ($failClosedExitCode -eq 0) { throw 'proxy fell back to direct after Xray stopped' }
    $proxyLogs = Read-ContainerLogs -Container $proxy
    if ($proxyLogs -match 'HIER_DIRECT') { throw 'fail-closed probe used HIER_DIRECT' }

    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $missingOutput = (& docker run --rm `
        --env "LMM_XRAY_EGRESS_NODE=$SelectedNode" `
        --mount "type=bind,source=$(Join-Path $egressRoot 'entrypoint.sh'),target=/opt/lmm-xray-egress/entrypoint.sh,readonly" `
        --entrypoint /bin/sh $xrayImage /opt/lmm-xray-egress/entrypoint.sh 2>&1 | Out-String)
    $missingExitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousPreference
    if ($missingExitCode -eq 0 -or $missingOutput -notmatch 'private-node-config-missing') {
        throw 'missing private node configuration did not fail closed'
    }

    'FNOS_XRAY_CONFIG_START=PASS'
    'FNOS_SCRAPER_EGRESS_COUNTRY_JP=PASS'
    'FNOS_SQUID_TO_XRAY_PARENT_ROUTE=PASS'
    'FNOS_SCRAPER_NO_HIER_DIRECT=PASS'
    'FNOS_SCRAPER_FAIL_CLOSED=PASS'
    'FNOS_METATUBE_INTERNAL_DIRECT=PASS'
    'FNOS_PRIVATE_NODE_CONFIG_MISSING_FAIL_CLOSED=PASS'
}
finally {
    Remove-TestDockerState
}
