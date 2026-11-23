[CmdletBinding()]
param(
  [ValidateSet('Fast', 'Backend', 'Fnos', 'All')]
  [string]$Profile = 'Fast',
  [string]$Filter = '',
  [switch]$IncludeRust,
  [switch]$SkipWebBuild,
  [string]$LogDir = 'artifacts\verify'
)

$ErrorActionPreference = 'Stop'
$startTime = Get-Date
$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
$origPath = $env:PATH

try {
  $cargoBin = Join-Path $env:USERPROFILE '.cargo\bin'
  if ((Test-Path -LiteralPath $cargoBin -PathType Container) -and ($env:PATH -notlike "*$cargoBin*")) {
    $env:PATH = "$cargoBin;$env:PATH"
  }

  $logRoot = Join-Path $repoRoot $LogDir
  New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
  $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
  $logPath = Join-Path $logRoot ("verify-{0}-{1}.log" -f $Profile.ToLowerInvariant(), $stamp)
  [IO.File]::WriteAllText($logPath, ("=== Local Media Manager Verify ($Profile) @ $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===`r`n"), [Text.UTF8Encoding]::new($false))

  $stepResults = New-Object System.Collections.Generic.List[object]

  function Append-VerifyLog([string]$Text) {
    [IO.File]::AppendAllText($logPath, $Text + "`r`n", [Text.UTF8Encoding]::new($false))
  }

  function Invoke-VerifyStep {
    param(
      [Parameter(Mandatory)][string]$Name,
      [Parameter(Mandatory)][scriptblock]$Command,
      [scriptblock]$MetricExtractor = $null
    )
    $t0 = Get-Date
    Append-VerifyLog "`r`n--- [$Name] ---"
    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $lines = New-Object System.Collections.Generic.List[string]
    $failed = $false
    $failMsg = ''
    try {
      $global:LASTEXITCODE = 0
      $raw = @(& $Command 2>&1)
      $rc = $LASTEXITCODE
      foreach ($entry in $raw) {
        $s = [string]$entry
        $lines.Add($s)
        Append-VerifyLog $s
      }
      if ($null -ne $rc -and $rc -ne 0) {
        $failed = $true
        $failMsg = "$Name exited with code $rc"
      }
    } catch {
      $failed = $true
      $failMsg = "$Name threw exception: $($_.Exception.Message)"
      Append-VerifyLog $failMsg
    } finally {
      $ErrorActionPreference = $prevPref
    }

    $sec = [math]::Round(((Get-Date) - $t0).TotalSeconds, 1)
    if ($failed) {
      Write-Host ("[FAIL] {0} ({1}s)" -f $Name, $sec) -ForegroundColor Red
      $failHints = @($lines | Where-Object { $_ -match 'FAILED|Error:|error TS|FAIL\b|Exception|not ok ' } | Select-Object -First 25)
      if ($failHints.Count -gt 0) {
        $failHints | ForEach-Object { Write-Host $_ -ForegroundColor Yellow }
      } else {
        $lines | Select-Object -Last 40 | ForEach-Object { Write-Host $_ }
      }
      Write-Host "Log: $logPath" -ForegroundColor Yellow
      throw $failMsg
    }

    $metric = 'pass'
    if ($MetricExtractor) {
      try {
        $extracted = & $MetricExtractor ($lines -join "`n")
        if (-not [string]::IsNullOrWhiteSpace($extracted)) { $metric = $extracted }
      } catch { }
    }
    $stepResults.Add([ordered]@{ name = $Name; status = 'PASS'; metric = $metric; seconds = $sec })
    Write-Output ("[OK] {0} ({1}, {2}s)" -f $Name, $metric, $sec)
  }

  function Invoke-NodeTsc {
    & node '.\node_modules\typescript\bin\tsc' --noEmit --noUnusedLocals
  }

  function Invoke-FrontendUnit {
    & node --experimental-strip-types --test tests/*.test.ts
  }

  function Invoke-WebBuild {
    & npm.cmd run build:web
  }

  function Invoke-RemoteEdgeTests {
    & dotnet test 'remote-edge\LocalMediaManager.RemoteEdge.Tests\LocalMediaManager.RemoteEdge.Tests.csproj' --verbosity minimal
  }

  function Invoke-BridgeTests([string]$TestFilter) {
    if ([string]::IsNullOrWhiteSpace($TestFilter)) {
      & dotnet test 'backend\LocalMediaManager.Bridge.Tests\LocalMediaManager.Bridge.Tests.csproj' --verbosity minimal
    } else {
      & dotnet test 'backend\LocalMediaManager.Bridge.Tests\LocalMediaManager.Bridge.Tests.csproj' --filter $TestFilter --verbosity minimal
    }
  }

  function Invoke-RustLibTests {
    $vsDev = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\VC\Auxiliary\Build\vcvars64.bat'
    if (Test-Path -LiteralPath $vsDev -PathType Leaf) {
      $cmdLine = 'call "{0}" && cargo test --manifest-path src-tauri\Cargo.toml --lib' -f $vsDev
      & cmd.exe /d /s /c $cmdLine
    } else {
      & cargo test --manifest-path src-tauri\Cargo.toml --lib
    }
  }

  function Invoke-FnosPythonTests {
    & python -B -m unittest tools.test_fnos_shell_line_endings tools.test_fnos_image_preflight tools.test_fnos_image_retention
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $alpineId = (docker image inspect 'alpine:3.21' --format '{{.Id}}' 2>$null)
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($alpineId)) {
      $pyLinuxCmd = 'apk add --no-cache python3 >/dev/null && python3 -B /repo/tools/test_fnos_data_source_guard.py && python3 -B /repo/tools/test_fnos_media_controller.py'
      & docker run --rm --pull never --mount "type=bind,source=$repoRoot,target=/repo,readonly" -w /repo alpine:3.21 sh -c $pyLinuxCmd
    } else {
      Write-Output 'SKIP_LINUX_FNOS_PYTHON=alpine:3.21_not_present'
    }
  }

  $dotnetMetric = {
    param($text)
    $m = [regex]::Match($text, '通过:\s*(\d+).*?跳过:\s*(\d+)|Passed!\s*-\s*Failed:\s*\d+,\s*Passed:\s*(\d+)')
    if ($m.Success) {
      $cnt = if ($m.Groups[1].Success) { $m.Groups[1].Value } else { $m.Groups[3].Value }
      return "$cnt passed"
    }
    return 'passed'
  }

  $nodeMetric = {
    param($text)
    $m = [regex]::Match($text, 'pass\s+(\d+)[\s\S]*?fail\s+(\d+)')
    if ($m.Success) { return "$($m.Groups[1].Value)/$($m.Groups[1].Value) passed" }
    return 'passed'
  }

  $viteMetric = {
    param($text)
    $m = [regex]::Match($text, '(\d+)\s+modules transformed')
    if ($m.Success) { return "$($m.Groups[1].Value) modules" }
    return 'built'
  }

  $rustMetric = {
    param($text)
    $m = [regex]::Match($text, 'test result:\s*ok\.\s*(\d+)\s+passed')
    if ($m.Success) { return "$($m.Groups[1].Value) passed" }
    return 'passed'
  }

  $pyMetric = {
    param($text)
    $testMatches = [regex]::Matches($text, 'Ran\s+(\d+)\s+tests')
    if ($testMatches.Count -gt 0) {
      $sum = 0
      foreach ($m in $testMatches) { $sum += [int]$m.Groups[1].Value }
      return "$sum passed"
    }
    return 'passed'
  }

  switch ($Profile) {
    'Fast' {
      Invoke-VerifyStep -Name 'TypeScript Check' -Command { Invoke-NodeTsc } -MetricExtractor { '0 errors' }
      Invoke-VerifyStep -Name 'Frontend Unit Tests' -Command { Invoke-FrontendUnit } -MetricExtractor $nodeMetric
      if (-not $SkipWebBuild) {
        Invoke-VerifyStep -Name 'Web Production Build' -Command { Invoke-WebBuild } -MetricExtractor $viteMetric
      }
      Invoke-VerifyStep -Name 'RemoteEdge Unit Tests' -Command { Invoke-RemoteEdgeTests } -MetricExtractor $dotnetMetric
      if ($IncludeRust) {
        Invoke-VerifyStep -Name 'Tauri Rust Lib Tests' -Command { Invoke-RustLibTests } -MetricExtractor $rustMetric
      }
    }
    'Backend' {
      $bName = if ([string]::IsNullOrWhiteSpace($Filter)) { 'Bridge Unit Tests' } else { "Bridge Unit Tests ($Filter)" }
      Invoke-VerifyStep -Name $bName -Command { Invoke-BridgeTests $Filter } -MetricExtractor $dotnetMetric
      if ([string]::IsNullOrWhiteSpace($Filter)) {
        Invoke-VerifyStep -Name 'RemoteEdge Unit Tests' -Command { Invoke-RemoteEdgeTests } -MetricExtractor $dotnetMetric
      }
    }
    'Fnos' {
      Invoke-VerifyStep -Name 'fnOS Controller Python Tests' -Command { Invoke-FnosPythonTests } -MetricExtractor $pyMetric
    }
    'All' {
      Invoke-VerifyStep -Name 'TypeScript Check' -Command { Invoke-NodeTsc } -MetricExtractor { '0 errors' }
      Invoke-VerifyStep -Name 'Frontend Unit Tests' -Command { Invoke-FrontendUnit } -MetricExtractor $nodeMetric
      if (-not $SkipWebBuild) {
        Invoke-VerifyStep -Name 'Web Production Build' -Command { Invoke-WebBuild } -MetricExtractor $viteMetric
      }
      Invoke-VerifyStep -Name 'RemoteEdge Unit Tests' -Command { Invoke-RemoteEdgeTests } -MetricExtractor $dotnetMetric
      Invoke-VerifyStep -Name 'Bridge Unit Tests' -Command { Invoke-BridgeTests $Filter } -MetricExtractor $dotnetMetric
      Invoke-VerifyStep -Name 'Tauri Rust Lib Tests' -Command { Invoke-RustLibTests } -MetricExtractor $rustMetric
      Invoke-VerifyStep -Name 'fnOS Controller Python Tests' -Command { Invoke-FnosPythonTests } -MetricExtractor $pyMetric
    }
  }

  $totalSec = [math]::Round(((Get-Date) - $startTime).TotalSeconds, 1)
  $headSha = (git rev-parse HEAD 2>$null)
  $summary = [ordered]@{
    profile = $Profile
    filter = $Filter
    gitHead = if ($headSha) { $headSha.Trim() } else { '' }
    timestamp = (Get-Date).ToString('o')
    durationSeconds = $totalSec
    logPath = $logPath
    steps = $stepResults.ToArray()
  }
  $latestPath = Join-Path $logRoot 'verify-latest.json'
  [IO.File]::WriteAllText($latestPath, ($summary | ConvertTo-Json -Depth 5) + "`n", [Text.UTF8Encoding]::new($false))
  Write-Output "VERIFY_ALL=PASS (profile=$Profile, duration=$($totalSec)s, summary=$latestPath)"
} finally {
  $env:PATH = $origPath
  Pop-Location
}
