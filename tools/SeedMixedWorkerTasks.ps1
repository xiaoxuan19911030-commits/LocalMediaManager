param(
  [Parameter(Mandatory)][string]$Database,
  [Parameter(Mandatory)][string]$MediaRoot,
  [int]$SyncCount = 8,
  [int]$ImageCount = 4,
  [int]$ActorCount = 4
)
$ErrorActionPreference = 'Stop'
$sqlite = Join-Path $PSScriptRoot '..\backend\LocalMediaManager.Bridge\bin\Debug\net8.0\Microsoft.Data.Sqlite.dll'
if (-not (Test-Path $sqlite)) { throw "Build Bridge first: $sqlite" }
Add-Type -Path $sqlite
$cs = "Data Source=$([IO.Path]::GetFullPath($Database));Mode=ReadWrite;Cache=Private"
$c = [Microsoft.Data.Sqlite.SqliteConnection]::new($cs); $c.Open(); $tx=$c.BeginTransaction()
try {
  $now=[DateTimeOffset]::UtcNow.ToString('O'); $movies=@()
  $q=$c.CreateCommand(); $q.Transaction=$tx; $q.CommandText='SELECT Id FROM Movies WHERE Id>0 ORDER BY Id LIMIT $n'; $q.Parameters.AddWithValue('$n',([Math]::Max($SyncCount,$ImageCount)))|Out-Null; $r=$q.ExecuteReader(); while($r.Read()){$movies+=$r.GetInt64(0)}; $r.Dispose()
  if($movies.Count -eq 0){throw 'No isolated movies found; scan the fixture library first.'}
  for($i=0;$i -lt $ActorCount;$i++){
    $name="Mock Actor $i"; $a=$c.CreateCommand();$a.Transaction=$tx;$a.CommandText='INSERT OR IGNORE INTO Actors(Name,NormalizedName,SortName,Alias,CreatedAt,UpdatedAt) VALUES($n,$nn,$n,$a,$at,$at)';$a.Parameters.AddWithValue('$n',$name)|Out-Null;$a.Parameters.AddWithValue('$nn',$name.ToLowerInvariant())|Out-Null;$a.Parameters.AddWithValue('$a','')|Out-Null;$a.Parameters.AddWithValue('$at',$now)|Out-Null;$a.ExecuteNonQuery()|Out-Null
    $idq=$c.CreateCommand();$idq.Transaction=$tx;$idq.CommandText='SELECT Id FROM Actors WHERE NormalizedName=$nn';$idq.Parameters.AddWithValue('$nn',$name.ToLowerInvariant())|Out-Null;$aid=[long]$idq.ExecuteScalar();$m=[long]$movies[$i%$movies.Count];$ma=$c.CreateCommand();$ma.Transaction=$tx;$ma.CommandText='INSERT OR IGNORE INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES($m,$a,$r,0)';$ma.Parameters.AddWithValue('$m',$m)|Out-Null;$ma.Parameters.AddWithValue('$a',$aid)|Out-Null;$ma.Parameters.AddWithValue('$r','')|Out-Null;$ma.ExecuteNonQuery()|Out-Null
  }
  $addTask={param($type,$movie,$payload);$x=$c.CreateCommand();$x.Transaction=$tx;$x.CommandText='INSERT INTO Tasks(TaskType,Status,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt,CurrentMovieId) VALUES($t,''Pending'',0,1,0,$p,$at,$at,$m)';$x.Parameters.AddWithValue('$t',$type)|Out-Null;$x.Parameters.AddWithValue('$p',$payload)|Out-Null;$x.Parameters.AddWithValue('$at',$now)|Out-Null;$x.Parameters.AddWithValue('$m',$movie)|Out-Null;$x.ExecuteNonQuery()|Out-Null}
  for($i=0;$i -lt $SyncCount;$i++){&$addTask 'Sync' ([long]$movies[$i%$movies.Count]) (ConvertTo-Json @{MovieId=[long]$movies[$i%$movies.Count];Source='Mock';TargetFields=@('Title','Actors','Poster','Fanart')} -Compress)}
  for($i=0;$i -lt $ImageCount;$i++){&$addTask 'Screenshot' ([long]$movies[$i%$movies.Count]) (ConvertTo-Json @{MovieId=[long]$movies[$i%$movies.Count];Type='Screenshot'} -Compress)}
  $tx.Commit()
} finally { if($tx.Connection){$tx.Dispose()};$c.Dispose() }
Write-Output "Seeded Sync=$SyncCount Screenshot=$ImageCount Actors=$ActorCount in isolated database."
