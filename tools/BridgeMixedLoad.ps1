<#!
.SYNOPSIS
  Runs an isolated Bridge foreground/background HTTP load probe.

The script never creates tasks or changes media by itself. It only uses the
already running test Bridge and requires an explicit Bearer token (or session
header). Use a clone database and clone storage when exercising write routes.
#>
[CmdletBinding()]
param(
  [string]$Bridge = 'http://127.0.0.1:47834',
  [string]$BearerToken = $env:LMM_TEST_BEARER,
  [string]$SessionToken = $env:LMM_TEST_SESSION,
  [int]$DurationSeconds = 30,
  [int]$Concurrency = 8,
  [switch]$ExerciseSettingsWrite,
  [switch]$CancelTasks
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($BearerToken) -and [string]::IsNullOrWhiteSpace($SessionToken)) {
  throw 'Provide -BearerToken or -SessionToken for the isolated test Bridge. No token is generated or bypassed by this tool.'
}
$Bridge = $Bridge.TrimEnd('/')
$headers = @{}
if ($BearerToken) { $headers.Authorization = "Bearer $BearerToken" }
if ($SessionToken) { $headers.'X-LMM-Session' = $SessionToken }

function Invoke-Measured([string]$Method, [string]$Path, $Body = $null) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  try {
    $p = @{ Uri = "$Bridge$Path"; Method = $Method; Headers = $headers; SkipHttpErrorCheck = $true }
    if ($null -ne $Body) { $p.ContentType = 'application/json'; $p.Body = ($Body | ConvertTo-Json -Depth 20 -Compress) }
    $r = Invoke-WebRequest @p
    $sw.Stop()
    return [pscustomobject]@{ path=$Path; status=[int]$r.StatusCode; ms=[math]::Round($sw.Elapsed.TotalMilliseconds, 3); body=$r.Content }
  } catch {
    $sw.Stop(); return [pscustomobject]@{ path=$Path; status=0; ms=[math]::Round($sw.Elapsed.TotalMilliseconds, 3); body=$_.Exception.Message }
  }
}
function Percentile($values, [double]$p) {
  if (!$values -or $values.Count -eq 0) { return $null }
  $a = @($values | Sort-Object); $i = [math]::Min($a.Count-1, [math]::Max(0, [int][math]::Ceiling($p*$a.Count)-1)); return [math]::Round([double]$a[$i],3)
}

$health = Invoke-Measured GET '/health'
if ($health.status -ne 200) { throw "Bridge health failed ($($health.status)): $($health.body)" }
$videos = Invoke-Measured GET '/api/videos?limit=48&offset=0&sort=newest'
if ($videos.status -ne 200) { throw "Video page failed ($($videos.status))" }
$page = $videos.body | ConvertFrom-Json
$items = @($page.items ?? $page.videos ?? $page.data)
$ids = @($items | ForEach-Object { [long]($_.id ?? $_.movieId ?? $_.dataId) } | Where-Object { $_ -gt 0 } | Select-Object -First 48)
if ($ids.Count -eq 0) { throw 'No movie ids returned by the isolated Bridge.' }

$samples = [System.Collections.Generic.List[object]]::new()
$jobs = 1..$Concurrency | ForEach-Object {
  Start-ThreadJob -ArgumentList $Bridge,$headers,$ids,$DurationSeconds -ScriptBlock {
    param($bridge,$requestHeaders,$movieIds,$duration)
    function MeasureRequest([string]$method,[string]$path,$body=$null) {
      $watch=[Diagnostics.Stopwatch]::StartNew(); try {
        $p=@{Uri="$bridge$path";Method=$method;Headers=$requestHeaders;SkipHttpErrorCheck=$true}
        if($null -ne $body){$p.ContentType='application/json';$p.Body=($body|ConvertTo-Json -Depth 20 -Compress)}
        $r=Invoke-WebRequest @p; $watch.Stop(); $safePath=$path -replace '([?&]ticket=)[^&]+','$1<redacted>'; [pscustomobject]@{path=$safePath;status=[int]$r.StatusCode;ms=[math]::Round($watch.Elapsed.TotalMilliseconds,3);body=$r.Content}
      } catch {$watch.Stop(); $safePath=$path -replace '([?&]ticket=)[^&]+','$1<redacted>'; [pscustomobject]@{path=$safePath;status=0;ms=[math]::Round($watch.Elapsed.TotalMilliseconds,3);body=$_.Exception.Message}}
    }
    $until=[DateTime]::UtcNow.AddSeconds($duration); $out=@()
    while([DateTime]::UtcNow -lt $until){
      $id=$movieIds[(Get-Random -Minimum 0 -Maximum $movieIds.Count)]
      foreach($path in @('/api/videos?limit=48&offset=0&sort=newest','/api/videos?limit=48&offset=288&sort=newest',"/api/videos/$id", "/api/videos/$id/images", "/api/videos/$id/play-source")){ $out += MeasureRequest GET $path }
      $ticket=MeasureRequest GET "/api/resources/movie/$id/image-ticket"; $out += $ticket
      if($ticket.status -eq 200){$ticketBody=$ticket.body|ConvertFrom-Json; if($ticketBody.token){$out += MeasureRequest GET "/api/images/$id/primary?ticket=$([uri]::EscapeDataString([string]$ticketBody.token))"}}
      Start-Sleep -Milliseconds 20
    }
    $out
  }
}
Wait-Job $jobs | Out-Null
foreach($job in $jobs){$samples.AddRange(@(Receive-Job $job)); Remove-Job $job -Force}

$settingsWrite = $null
if ($ExerciseSettingsWrite) {
  $s = Invoke-Measured GET '/api/settings/all'
  if ($s.status -eq 200) {
    $write = Invoke-Measured PUT '/api/settings/all' ($s.body | ConvertFrom-Json)
    $settingsWrite = [pscustomobject]@{ path=$write.path; status=$write.status; ms=$write.ms; body='REDACTED' }
  } else { $settingsWrite = [pscustomobject]@{ path=$s.path; status=$s.status; ms=$s.ms; body='READ_FAILED' } }
}
$cancel = $null
if ($CancelTasks) {
  $t = Invoke-Measured GET '/api/tasks/page?limit=50&offset=0'
  if ($t.status -eq 200) {
    $taskIds = @((($t.body | ConvertFrom-Json).items) | ForEach-Object { [long]($_.id) } | Where-Object { $_ -gt 0 })
    if ($taskIds.Count) { $cancel = Invoke-Measured POST '/api/tasks/batch/cancel' $taskIds }
  }
}

$summary = [ordered]@{
  bridge=$Bridge; durationSeconds=$DurationSeconds; concurrency=$Concurrency; movieCount=$ids.Count
  requestCount=$samples.Count; statusErrors=@($samples | Where-Object status -ne 200).Count
  byRoute=@($samples | Group-Object path | ForEach-Object { [ordered]@{ path=$_.Name; count=$_.Count; p50=(Percentile ($_.Group.ms) .5); p95=(Percentile ($_.Group.ms) .95); errors=@($_.Group | Where-Object status -ne 200).Count } })
  settingsWrite=$settingsWrite; batchCancel=$cancel
  note='Image timings include normal image-ticket issuance and protected image content fetch; no ticket or authentication bypass is used.'
}
$stamp = Get-Date -Format yyyyMMdd-HHmmss
$out = Join-Path (Join-Path $PSScriptRoot 'results') "bridge-mixed-$stamp.json"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$summary | ConvertTo-Json -Depth 20 | Set-Content -Encoding UTF8 $out
$summary | ConvertTo-Json -Depth 20
Write-Host "Saved $out"
