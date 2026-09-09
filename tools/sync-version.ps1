param(
  [string]$VersionFile = (Join-Path $PSScriptRoot '..\VERSION')
)

$ErrorActionPreference = 'Stop'
$version = (Get-Content -Raw -LiteralPath $VersionFile).Trim()
if ($version -notmatch '^[0-9]\.[0-9]\.[0-9]$') { throw "Invalid VERSION (must be x.y.z with single digits): $version" }

function Update-Text([string]$Path, [string]$Pattern, [string]$Replacement) {
  $text = Get-Content -Raw -LiteralPath $Path -Encoding utf8
  if (-not [regex]::IsMatch($text, $Pattern)) { throw "Version marker not found: $Path" }
  $updated = [regex]::Replace($text, $Pattern, $Replacement, 1)
  if ($updated -ne $text) { [IO.File]::WriteAllText($Path, $updated, [Text.UTF8Encoding]::new($false)) }
}

Update-Text (Join-Path $PSScriptRoot '..\package.json') '"version"\s*:\s*"[^"]+"' ('"version": "' + $version + '"')
Update-Text (Join-Path $PSScriptRoot '..\fnos\manifest') '(?m)^version\s*=\s*[^\r\n]+' ('version               = ' + $version)
Update-Text (Join-Path $PSScriptRoot '..\fnos\app\docker\docker-compose.yaml') '(?m)(image:\s*ghcr\.io/xiaoxuan19911030-commits/localmediamanager-server:)[^\s\r\n]+' ('${1}' + $version)
Update-Text (Join-Path $PSScriptRoot '..\fnos\app\docker\docker-compose.yaml') '(?m)(image:\s*ghcr\.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:)[^\s\r\n]+' ('${1}' + $version)
Update-Text (Join-Path $PSScriptRoot '..\fnos\app\docker\docker-compose.media-template.yaml') '(?m)(image:\s*ghcr\.io/xiaoxuan19911030-commits/localmediamanager-server:)[^\s\r\n]+' ('${1}' + $version)
Update-Text (Join-Path $PSScriptRoot '..\fnos\app\docker\docker-compose.media-template.yaml') '(?m)(image:\s*ghcr\.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:)[^\s\r\n]+' ('${1}' + $version)
Update-Text (Join-Path $PSScriptRoot '..\fnos\cmd\media-auth.compose.yaml') '(?m)(image:\s*ghcr\.io/xiaoxuan19911030-commits/localmediamanager-server:)[^\s\r\n]+' ('${1}' + $version)
Update-Text (Join-Path $PSScriptRoot '..\fnos\cmd\media-auth.compose.yaml') '(?m)(image:\s*ghcr\.io/xiaoxuan19911030-commits/localmediamanager-remote-edge:)[^\s\r\n]+' ('${1}' + $version)
Update-Text (Join-Path $PSScriptRoot '..\src-tauri\Cargo.toml') '(?m)^version\s*=\s*"[^"]+"' ('version = "' + $version + '"')
Update-Text (Join-Path $PSScriptRoot '..\src-tauri\tauri.conf.json') '(?m)"version"\s*:\s*"[^"]+"' ('"version": "' + $version + '"')

Write-Output "VERSION_SYNC=PASS ($version)"
