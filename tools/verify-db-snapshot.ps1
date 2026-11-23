[CmdletBinding()]
param(
  [Parameter(Mandatory)]
  [string]$DatabasePath,
  [string]$BaselineSnapshot = '',
  [string]$SaveSnapshot = '',
  [switch]$QuickCheck,
  [switch]$Immutable
)

$ErrorActionPreference = 'Stop'
$tempExtractDir = $null
$tempPyPath = $null

try {
  $resolvedInput = (Resolve-Path -LiteralPath $DatabasePath -ErrorAction Stop).Path
  $targetDb = $resolvedInput
  $useImmutable = [bool]$Immutable

  if ($resolvedInput.EndsWith('.zip', [StringComparison]::OrdinalIgnoreCase)) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $tempExtractDir = Join-Path $env:TEMP ('lmm-db-snap-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tempExtractDir -Force | Out-Null
    $zip = [System.IO.Compression.ZipFile]::OpenRead($resolvedInput)
    try {
      $dbEntries = @($zip.Entries | Where-Object { $_.Name -match '\.db$' })
      if ($dbEntries.Count -eq 0) { throw "No .db file found inside backup archive: $resolvedInput" }
      $preferred = $dbEntries | Where-Object { $_.Name -ieq 'LocalMediaManager.db' } | Select-Object -First 1
      if (-not $preferred) {
        $preferred = $dbEntries | Sort-Object Length -Descending | Select-Object -First 1
      }
      $extractedDb = Join-Path $tempExtractDir $preferred.Name
      [System.IO.Compression.ZipFileExtensions]::ExtractToFile($preferred, $extractedDb, $true)
      $targetDb = $extractedDb
      $useImmutable = $true
    } finally {
      $zip.Dispose()
    }
  }

  $pyScript = @'
import json
import pathlib
import sqlite3
import sys

db_path = pathlib.Path(sys.argv[1]).resolve()
quick = sys.argv[2] == "1"
immutable = sys.argv[3] == "1"

uri = db_path.as_uri() + "?mode=ro"
if immutable:
    uri += "&immutable=1"

conn = sqlite3.connect(uri, uri=True, timeout=5.0)
try:
    cur = conn.cursor()
    pragma_name = "quick_check" if quick else "integrity_check"
    cur.execute(f"PRAGMA {pragma_name}")
    integrity_rows = [r[0] for r in cur.fetchall()]
    integrity_ok = (len(integrity_rows) == 1 and str(integrity_rows[0]).lower() == "ok")

    cur.execute("SELECT name FROM sqlite_master WHERE type='table'")
    existing_tables = {r[0] for r in cur.fetchall()}

    schema_version = None
    if "DatabaseMetadata" in existing_tables:
        cur.execute("SELECT Value FROM DatabaseMetadata WHERE Key='SchemaVersion'")
        row = cur.fetchone()
        if row:
            schema_version = str(row[0])

    tracked_tables = [
        "Libraries",
        "Movies",
        "MediaFiles",
        "Actors",
        "MovieActors",
        "Tags",
        "MovieTags",
        "Images",
        "PlaybackRecords",
        "Tasks",
        "AutomationPlans",
        "MovieTagExclusions",
        "MovieManualEdits",
        "RecommendationFeedback",
    ]
    counts = {}
    for tbl in tracked_tables:
        if tbl in existing_tables:
            cur.execute(f'SELECT COUNT(*) FROM "{tbl}"')
            counts[tbl] = int(cur.fetchone()[0])

    rated_movies = None
    if "Movies" in existing_tables:
        cur.execute("PRAGMA table_info(Movies)")
        movie_cols = {r[1] for r in cur.fetchall()}
        if "PersonalRating" in movie_cols:
            cur.execute("SELECT COUNT(*) FROM Movies WHERE PersonalRating IS NOT NULL AND PersonalRating > 0")
            rated_movies = int(cur.fetchone()[0])

    payload = {
        "databasePath": str(db_path),
        "sizeBytes": db_path.stat().st_size,
        "integrityPragma": pragma_name,
        "integrityOk": integrity_ok,
        "integrityMessages": integrity_rows[:10],
        "schemaVersion": schema_version,
        "ratedMovies": rated_movies,
        "counts": counts,
    }
    print(json.dumps(payload, ensure_ascii=False))
finally:
    conn.close()
'@

  $tempPyPath = Join-Path $env:TEMP ('lmm-db-snap-' + [guid]::NewGuid().ToString('N') + '.py')
  [IO.File]::WriteAllText($tempPyPath, $pyScript, [Text.UTF8Encoding]::new($false))

  $jsonText = & python $tempPyPath $targetDb ($(if ($QuickCheck) { '1' } else { '0' })) ($(if ($useImmutable) { '1' } else { '0' }))
  if ($LASTEXITCODE -ne 0) {
    throw "SQLite snapshot inspection failed with exit code $LASTEXITCODE"
  }

  $snapshot = $jsonText | ConvertFrom-Json -AsHashtable
  $snapshot['sourceInput'] = $resolvedInput
  $snapshot['capturedAt'] = (Get-Date).ToString('o')

  if (-not [string]::IsNullOrWhiteSpace($SaveSnapshot)) {
    $saveFull = [IO.Path]::GetFullPath($SaveSnapshot)
    New-Item -ItemType Directory -Path (Split-Path -Parent $saveFull) -Force | Out-Null
    [IO.File]::WriteAllText($saveFull, ($snapshot | ConvertTo-Json -Depth 6) + "`n", [Text.UTF8Encoding]::new($false))
    Write-Output "DB_SNAPSHOT_SAVED=$saveFull"
  }

  Write-Output ("DB_INTEGRITY={0} ({1})" -f $(if ($snapshot['integrityOk']) { 'OK' } else { 'FAIL' }), $snapshot['integrityPragma'])
  Write-Output ("DB_SCHEMA_VERSION={0}" -f $snapshot['schemaVersion'])
  Write-Output ("DB_SIZE_BYTES={0}" -f $snapshot['sizeBytes'])

  if (-not $snapshot['integrityOk']) {
    throw ("SQLite integrity check failed: {0}" -f ($snapshot['integrityMessages'] -join '; '))
  }

  if (-not [string]::IsNullOrWhiteSpace($BaselineSnapshot)) {
    $baseFull = (Resolve-Path -LiteralPath $BaselineSnapshot -ErrorAction Stop).Path
    $baseline = Get-Content -Raw -LiteralPath $baseFull -Encoding utf8 | ConvertFrom-Json -AsHashtable
    $protectedTables = @('Libraries', 'Movies', 'MediaFiles', 'Actors', 'MovieActors', 'Tags', 'MovieTags', 'Images', 'PlaybackRecords')
    $regressions = New-Object System.Collections.Generic.List[string]

    Write-Output ("SchemaVersion: {0} -> {1}" -f $baseline['schemaVersion'], $snapshot['schemaVersion'])
    $allKeys = @($baseline['counts'].Keys + $snapshot['counts'].Keys | Select-Object -Unique)
    foreach ($k in $allKeys) {
      $bVal = if ($baseline['counts'].ContainsKey($k)) { [long]$baseline['counts'][$k] } else { 0 }
      $cVal = if ($snapshot['counts'].ContainsKey($k)) { [long]$snapshot['counts'][$k] } else { 0 }
      $delta = $cVal - $bVal
      $deltaText = if ($delta -ge 0) { "+$delta" } else { "$delta" }
      Write-Output ("  {0,-22}: {1} -> {2} ({3})" -f $k, $bVal, $cVal, $deltaText)
      if (($protectedTables -contains $k) -and $baseline['counts'].ContainsKey($k) -and $delta -lt 0) {
        $regressions.Add("$k decreased ($bVal -> $cVal)")
      }
    }

    if ($regressions.Count -gt 0) {
      Write-Output ("DB_SNAPSHOT_DIFF=REGRESSION ({0})" -f ($regressions -join '; '))
      exit 2
    }
    Write-Output 'DB_SNAPSHOT_DIFF=PASS'
  } else {
    foreach ($k in $snapshot['counts'].Keys) {
      Write-Output ("  {0,-22}: {1}" -f $k, $snapshot['counts'][$k])
    }
    Write-Output 'DB_SNAPSHOT=PASS'
  }
} finally {
  if ($tempPyPath -and (Test-Path -LiteralPath $tempPyPath)) {
    Remove-Item -LiteralPath $tempPyPath -Force -ErrorAction SilentlyContinue
  }
  if ($tempExtractDir -and (Test-Path -LiteralPath $tempExtractDir)) {
    Remove-Item -LiteralPath $tempExtractDir -Recurse -Force -ErrorAction SilentlyContinue
  }
}
