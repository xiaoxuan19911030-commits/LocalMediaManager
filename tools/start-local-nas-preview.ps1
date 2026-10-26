param(
    [int]$WebPort = 1427,
    [int]$BridgePort = 47833,
    [string]$PreviewRoot = 'E:\LMM-local-preview-nas-20261023',
    [string]$MediaLibraryRoot = 'Z:\'
)

$ErrorActionPreference = 'Stop'
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$runtimeRoot = Join-Path $PreviewRoot 'runtime'
$databasePath = Join-Path $runtimeRoot 'data\LocalMediaManager.db'
$configDatabasePath = Join-Path $PreviewRoot 'config\app_configs.sqlite'
$imageRoot = Join-Path $PreviewRoot 'preview-assets\MediaStorage'
$manifestPath = Join-Path $PreviewRoot 'preview-manifest.json'

if (-not (Test-Path -LiteralPath $manifestPath)) { throw "找不到本地 NAS 预览快照：$manifestPath" }
if (-not (Test-Path -LiteralPath $databasePath)) { throw "找不到本地预览数据库：$databasePath" }
if (-not (Test-Path -LiteralPath $imageRoot)) { throw "找不到本地预览图片目录：$imageRoot" }

# The imported database keeps the historical Linux image paths.  Keep the
# compatibility bridge local and reversible; never alter the database or NAS.
$junctionRoot = 'D:\data\MediaStorage'
$imageDirectories = @('Posters', 'Fanart', 'Previews', 'Thumbnails', 'Screenshots', 'Actresses', 'Cache', 'WallCrops')
New-Item -ItemType Directory -Force -Path $junctionRoot | Out-Null
foreach ($name in $imageDirectories) {
    $link = Join-Path $junctionRoot $name
    $target = Join-Path $imageRoot $name
    if (-not (Test-Path -LiteralPath $target)) { continue }
    if (Test-Path -LiteralPath $link) {
        $item = Get-Item -LiteralPath $link -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            $existing = $item.Target
            if ($existing -and ((Resolve-Path $existing).Path -ne (Resolve-Path $target).Path)) {
                throw "图片映射已存在但目标不一致：$link"
            }
        } else {
            throw "图片映射位置不是安全的 Junction，已停止：$link"
        }
    } else {
        New-Item -ItemType Junction -Path $link -Target $target | Out-Null
    }
}

$token = [Guid]::NewGuid().ToString('N')
$bridgeUrl = "http://127.0.0.1:$BridgePort"

foreach ($port in @($BridgePort, $WebPort)) {
    if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
        throw "端口 $port 已被占用。为避免误复用未知服务，请先关闭上一轮本地预览进程后再启动。"
    }
}

$env:LMM_BRIDGE_URL = $bridgeUrl
$env:LMM_PUBLIC_SERVER_ORIGIN = $bridgeUrl
$env:LMM_DATA_ROOT = $runtimeRoot
$env:LMM_DATABASE_PATH = $databasePath
$env:LMM_CONFIG_DATABASE_PATH = $configDatabasePath
$env:LMM_IMAGE_ROOT = $imageRoot
$env:LMM_BRIDGE_TOKEN = $token
$env:LMM_LIBRARY_ROOTS = $MediaLibraryRoot
$env:ASPNETCORE_URLS = $bridgeUrl

$bridgeProject = Join-Path $sourceRoot 'backend\LocalMediaManager.Bridge\LocalMediaManager.Bridge.csproj'
$bridge = Start-Process -FilePath 'dotnet' -ArgumentList @('run', '--project', $bridgeProject, '--no-launch-profile', '--no-restore') -WorkingDirectory $sourceRoot -PassThru
try {
    $healthy = $false
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 500
        try {
            $response = Invoke-WebRequest -Uri "$bridgeUrl/health" -Headers @{ 'X-LMM-Session' = $token } -TimeoutSec 2
            if ($response.StatusCode -eq 200) { $healthy = $true; break }
        } catch { }
        if ($bridge.HasExited) { throw "最新源码 Bridge 启动失败，退出码 $($bridge.ExitCode)" }
    }
    if (-not $healthy) { throw "Bridge 未在规定时间内健康启动" }

    $env:LMM_PREVIEW_PORT = [string]$WebPort
    $env:LMM_PREVIEW_BRIDGE = $bridgeUrl
    $env:VITE_LMM_BRIDGE_TOKEN = $token
    $web = Start-Process -FilePath 'pnpm.cmd' -ArgumentList @('dev', '--host', '127.0.0.1', '--port', [string]$WebPort) -WorkingDirectory $sourceRoot -PassThru
    Write-Host "本地 NAS 数据预览已启动（不会写入 NAS）。"
    Write-Host "Web:    http://127.0.0.1:$WebPort/#/media"
    Write-Host "Bridge: $bridgeUrl"
    Write-Host "Bridge PID: $($bridge.Id); Web PID: $($web.Id)"
    Write-Host "关闭测试时只结束这两个 PID，不要删除预览快照或图片目录。"
} catch {
    if ($bridge -and -not $bridge.HasExited) { Stop-Process -Id $bridge.Id -Force }
    throw
}
