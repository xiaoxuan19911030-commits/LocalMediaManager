param(
    [string]$InstallDir = 'D:\自用软件\部署安装目录\本地媒体管理器',
    [string]$DataDir = 'D:\自用软件\部署安装目录\本地媒体管理器\数据',
    [string]$BackupRoot = 'D:\自用软件\备份目录\本地媒体管理器',
    [string]$ReleaseVersion = '',
    [switch]$SkipBuild,
    [switch]$Launch,
    [switch]$SmokeVerify,
    [int]$SmokeTimeoutSeconds = 25
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ReleaseVersion)) {
  $releaseSource = Join-Path $PSScriptRoot '..\VERSION'
  $releaseVersionValue = (Get-Content -Raw -LiteralPath $releaseSource).Trim()
  if ($releaseVersionValue -notmatch '^[0-9]\.[0-9]\.[0-9]$') { throw "Invalid VERSION (must be x.y.z with single digits): $releaseVersionValue" }
  $ReleaseVersion = "v$releaseVersionValue"
}

function Resolve-StrictPath([string]$Path) {
    return (Resolve-Path -LiteralPath $Path -ErrorAction Stop).Path
}

function Assert-ChildPath([string]$Parent, [string]$Child) {
    $parentResolved = Resolve-StrictPath $Parent
    $childParent = Split-Path -Parent $Child
    if (-not (Test-Path -LiteralPath $childParent)) {
        New-Item -ItemType Directory -Path $childParent -Force | Out-Null
    }
    $childFull = [System.IO.Path]::GetFullPath($Child)
    if (-not $childFull.StartsWith($parentResolved, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to operate outside install directory: $childFull"
    }
}

function Copy-DirectoryClean([string]$Source, [string]$Destination, [string]$AllowedParent) {
    if (-not (Test-Path -LiteralPath $Source)) {
        throw "Missing source directory: $Source"
    }

    Assert-ChildPath -Parent $AllowedParent -Child $Destination
    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }

    New-Item -ItemType Directory -Path (Split-Path -Parent $Destination) -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $Destination -Recurse -Force
}

function Stop-InstalledProcesses([string]$InstallPath) {
    $installFull = [System.IO.Path]::GetFullPath($InstallPath)
    $processes = Get-Process | Where-Object {
        try {
            $_.Path -and ([System.IO.Path]::GetFullPath($_.Path)).StartsWith($installFull, [System.StringComparison]::OrdinalIgnoreCase)
        } catch {
            $false
        }
    }

    foreach ($process in $processes) {
        if ($process.MainWindowHandle -ne 0) {
            [void]$process.CloseMainWindow()
        }
    }

    Start-Sleep -Seconds 2

    foreach ($process in $processes) {
        $fresh = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
        if ($fresh) {
            Stop-Process -Id $fresh.Id -Force
        }
    }
}

function Invoke-NativeCommand([string]$Name, [scriptblock]$Command) {
    $global:LASTEXITCODE = 0
    & $Command
    if ($LASTEXITCODE -ne 0) {
        throw "$Name failed with exit code $LASTEXITCODE"
    }
}

function Build-ReleaseArtifacts([string]$RepoRoot) {
    $origPath = $env:PATH
    $shimDir = $null
    try {
        $cargoBin = Join-Path $env:USERPROFILE '.cargo\bin'
        if ((Test-Path -LiteralPath $cargoBin -PathType Container) -and ($env:PATH -notlike "*$cargoBin*")) {
            $env:PATH = "$cargoBin;$env:PATH"
        }
        if (-not (Get-Command pnpm.cmd -ErrorAction SilentlyContinue)) {
            $nodeExe = (Get-Command node.exe -ErrorAction Stop).Source
            $preferredPnpm = Join-Path $env:LOCALAPPDATA 'node\corepack\v1\pnpm\11.3.0\bin\pnpm.cjs'
            $pnpmCjs = if (Test-Path -LiteralPath $preferredPnpm -PathType Leaf) { $preferredPnpm } else {
                $corepackRoot = Join-Path $env:LOCALAPPDATA 'node\corepack\v1\pnpm'
                $cand = Get-ChildItem -Path $corepackRoot -Filter 'pnpm.cjs' -File -Recurse -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
                if ($cand) { $cand.FullName } else { $null }
            }
            if (-not $pnpmCjs) { throw 'pnpm.cmd missing on PATH and no corepack pnpm.cjs cache found.' }
            $shimDir = Join-Path $env:TEMP ('lmm-pnpm-shim-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path $shimDir -Force | Out-Null
            [IO.File]::WriteAllText((Join-Path $shimDir 'pnpm.cmd'), "@echo off`r`n`"$nodeExe`" `"$pnpmCjs`" %*`r`n", [Text.ASCIIEncoding]::new())
            $env:PATH = "$shimDir;$env:PATH"
        }

        Invoke-NativeCommand -Name 'Web build' -Command { pnpm.cmd build:web }
        Invoke-NativeCommand -Name 'Bridge publish' -Command { pnpm.cmd bridge:publish }
        Invoke-NativeCommand -Name 'Migration publish' -Command { pnpm.cmd migration:publish }

        $vsDev = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\VC\Auxiliary\Build\vcvars64.bat'
        if (Test-Path -LiteralPath $vsDev) {
            $buildCommand = 'call "{0}" && pnpm.cmd tauri:build' -f $vsDev
            Invoke-NativeCommand -Name 'Tauri release build' -Command { cmd.exe /d /s /c $buildCommand }
        } else {
            Invoke-NativeCommand -Name 'Tauri release build' -Command { pnpm.cmd tauri:build }
        }
    } finally {
        $env:PATH = $origPath
        if ($shimDir -and (Test-Path -LiteralPath $shimDir)) {
            Remove-Item -LiteralPath $shimDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

$repoRoot = Resolve-StrictPath (Join-Path $PSScriptRoot '..')
$installFull = Resolve-StrictPath $InstallDir
if ($ReleaseVersion -notmatch '^v[0-9]\.[0-9]\.[0-9]$') {
    throw "ReleaseVersion must use a versioned backup name such as v0.7.9."
}
$backupDir = Join-Path $BackupRoot $ReleaseVersion
$programBackupDir = Join-Path $backupDir 'program-before'
$dataBackupDir = Join-Path $backupDir 'user-data'

$maintenance = Join-Path $PSScriptRoot '..\tools\lmm-maintenance.ps1'
if (-not (Test-Path -LiteralPath $maintenance -PathType Leaf)) { throw "LMM maintenance module missing: $maintenance" }
& $maintenance -Action PrepareBuild

New-Item -ItemType Directory -Path $backupDir -Force | Out-Null

Push-Location $repoRoot
try {
    Stop-InstalledProcesses -InstallPath $installFull

    if (Test-Path -LiteralPath $DataDir) {
        New-Item -ItemType Directory -Path (Split-Path -Parent $dataBackupDir) -Force | Out-Null
        Copy-Item -LiteralPath $DataDir -Destination $dataBackupDir -Recurse -Force
    }

    New-Item -ItemType Directory -Path $programBackupDir -Force | Out-Null
    foreach ($programItem in @('local-media-manager.exe', 'resources\bridge', 'resources\migration')) {
        $sourceItem = Join-Path $installFull $programItem
        if (Test-Path -LiteralPath $sourceItem) {
            $targetItem = Join-Path $programBackupDir $programItem
            New-Item -ItemType Directory -Path (Split-Path -Parent $targetItem) -Force | Out-Null
            Copy-Item -LiteralPath $sourceItem -Destination $targetItem -Recurse -Force
        }
    }

    if (-not $SkipBuild) {
        Build-ReleaseArtifacts -RepoRoot $repoRoot
    }

    $releaseExe = Join-Path $repoRoot 'src-tauri\target\release\local-media-manager.exe'
    $bridgeResources = Join-Path $repoRoot 'src-tauri\resources\bridge'
    $migrationResources = Join-Path $repoRoot 'src-tauri\resources\migration'
    $distIndex = Join-Path $repoRoot 'dist\index.html'

    foreach ($required in @(
        $releaseExe,
        (Join-Path $bridgeResources 'LocalMediaManager.Bridge.exe'),
        (Join-Path $migrationResources 'LocalMediaManager.Migration.exe'),
        $distIndex
    )) {
        if (-not (Test-Path -LiteralPath $required)) {
            throw "Missing build artifact: $required"
        }
    }

    Copy-Item -LiteralPath $releaseExe -Destination (Join-Path $installFull 'local-media-manager.exe') -Force
    New-Item -ItemType Directory -Path (Join-Path $installFull 'resources') -Force | Out-Null
    Copy-DirectoryClean -Source $bridgeResources -Destination (Join-Path $installFull 'resources\bridge') -AllowedParent $installFull
    Copy-DirectoryClean -Source $migrationResources -Destination (Join-Path $installFull 'resources\migration') -AllowedParent $installFull

    $staleWebAssets = Get-ChildItem -LiteralPath $installFull -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -in @('index.html', 'assets', 'dist') } |
        Select-Object -ExpandProperty FullName

    $installedExe = Join-Path $installFull 'local-media-manager.exe'
    $installedBridge = Join-Path $installFull 'resources\bridge\LocalMediaManager.Bridge.exe'
    $installedMigration = Join-Path $installFull 'resources\migration\LocalMediaManager.Migration.exe'

    $exeVerInfo = (Get-Item -LiteralPath $installedExe).VersionInfo
    $summary = [ordered]@{
        InstalledExe = $installedExe
        InstalledBridge = $installedBridge
        InstalledMigration = $installedMigration
        InstallDir = $installFull
        DataDir = if (Test-Path -LiteralPath $DataDir) { Resolve-StrictPath $DataDir } else { $DataDir }
        BackupDir = $backupDir
        ExpectedVersion = $ReleaseVersion.TrimStart('v')
        InstalledFileVersion = $exeVerInfo.FileVersion
        ReleaseExeLastWriteTime = (Get-Item -LiteralPath $installedExe).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
        BridgeLastWriteTime = (Get-Item -LiteralPath $installedBridge).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
        MigrationLastWriteTime = (Get-Item -LiteralPath $installedMigration).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
        StaleTopLevelWebAssets = @($staleWebAssets)
        SmokeResult = 'NOT_RUN'
    }

    if ($Launch -or $SmokeVerify) {
        Start-Process -FilePath $installedExe -WorkingDirectory $installFull | Out-Null
    }

    if ($SmokeVerify) {
        $expectedVer = $ReleaseVersion.TrimStart('v')
        if ([string]$exeVerInfo.FileVersion -ne $expectedVer) {
            throw "Installed EXE FileVersion mismatch: expected=$expectedVer actual=$($exeVerInfo.FileVersion)"
        }
        if (@($staleWebAssets).Count -gt 0) {
            throw "Stale top-level web assets detected in ${installFull}: $($staleWebAssets -join ', ')"
        }

        $runtimeCfgPath = Join-Path $env:APPDATA 'local.media.manager\runtime\client-runtime.json'
        $serverMode = 'Local'
        if (Test-Path -LiteralPath $runtimeCfgPath -PathType Leaf) {
            try {
                $rt = Get-Content -Raw -LiteralPath $runtimeCfgPath -Encoding utf8 | ConvertFrom-Json
                if (-not [string]::IsNullOrWhiteSpace([string]$rt.server_mode)) {
                    $serverMode = [string]$rt.server_mode
                }
            } catch { }
        }

        if ($serverMode -ieq 'Remote') {
            Start-Sleep -Seconds 3
            $runningApp = @(Get-Process | Where-Object {
                try { $_.Path -and ([System.IO.Path]::GetFullPath($_.Path)).Equals($installedExe, [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
            })
            if ($runningApp.Count -eq 0) {
                throw "Installed EXE exited unexpectedly in Remote mode: $installedExe"
            }
            $summary['SmokeResult'] = 'PASS (RemoteMode; LocalBridgeSkipped)'
            Write-Output 'LOCAL_DEPLOY_SMOKE=PASS (RemoteMode; LocalBridgeSkipped)'
        } else {
            $deadline = (Get-Date).AddSeconds($SmokeTimeoutSeconds)
            $healthOk = $false
            $lastErr = ''
            $http = [System.Net.Http.HttpClient]::new()
            $http.Timeout = [TimeSpan]::FromSeconds(3)
            try {
                while ((Get-Date) -lt $deadline) {
                    try {
                        $resp = $http.GetAsync('http://127.0.0.1:47831/health').GetAwaiter().GetResult()
                        if ([int]$resp.StatusCode -eq 200) {
                            $body = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
                            if ([string]$body.product -eq 'Local Media Manager' -and
                                [string]$body.status -eq 'ok' -and
                                [string]$body.version -eq $expectedVer -and
                                [bool]$body.databaseAvailable) {
                                $healthOk = $true
                                break
                            }
                            $lastErr = "Unexpected /health payload: version=$($body.version) status=$($body.status) db=$($body.databaseAvailable)"
                        } else {
                            $lastErr = "HTTP $([int]$resp.StatusCode)"
                        }
                    } catch {
                        $lastErr = $_.Exception.Message
                    }
                    Start-Sleep -Milliseconds 700
                }
            } finally {
                $http.Dispose()
            }
            if (-not $healthOk) {
                throw "Local deploy /health smoke timed out after ${SmokeTimeoutSeconds}s: $lastErr"
            }
            $runningApp = @(Get-Process | Where-Object {
                try { $_.Path -and ([System.IO.Path]::GetFullPath($_.Path)).Equals($installedExe, [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
            })
            if ($runningApp.Count -eq 0) {
                throw "Local Bridge responded healthy, but installed desktop EXE is not running: $installedExe"
            }
            $summary['SmokeResult'] = 'PASS'
            Write-Output "LOCAL_DEPLOY_SMOKE=PASS (version=$expectedVer, exe=$installedExe)"
        }
    }

    $summaryPath = Join-Path $backupDir 'deploy-summary.json'
    $summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $summaryPath -Encoding UTF8
    $summary | ConvertTo-Json -Depth 4

    & $maintenance -Action PruneBackups -BackupRoot $BackupRoot -KeepVersions 10
} finally {
    Pop-Location
}
