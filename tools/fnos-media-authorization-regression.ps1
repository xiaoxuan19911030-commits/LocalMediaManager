#Requires -Version 7.0
param(
  [Parameter(Mandatory = $true)][string]$ServerImage,
  [string]$TestParent = ''
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $TestParent) { $TestParent = Join-Path (Split-Path (Split-Path $repo -Parent) -Parent) '测试目录' }
$parent = (Resolve-Path -LiteralPath $TestParent).Path
if ($parent -notmatch '^[D-Z]:\\') { throw 'Use the approved non-system test directory.' }
$endpoint = docker context inspect --format '{{.Endpoints.docker.Host}}'
if ($LASTEXITCODE -ne 0 -or $endpoint -ne 'npipe:////./pipe/dockerDesktopLinuxEngine' -or $env:DOCKER_HOST) {
  throw 'Native regression requires the local Docker Desktop Linux context without DOCKER_HOST override.'
}
docker image inspect $ServerImage --format '{{.Id}}' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Required local Server image missing; no pull is permitted.' }
$edgeImage = $ServerImage.Replace('localmediamanager-server:', 'localmediamanager-remote-edge:')
docker image inspect $edgeImage --format '{{.Id}}' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Required local Edge image missing; no pull is permitted.' }
$root = Join-Path $parent ('fnos-native-auth-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
$daemonRoot = '/run/desktop/mnt/host/' + $root.Substring(0,1).ToLowerInvariant() + $root.Substring(2).Replace('\','/')
$testCommand = @(
  'set -eu'
  'apk add --no-cache python3 docker-cli docker-cli-compose >/dev/null'
  'addgroup -g 979 localmediamanager'
  'adduser -D -u 984 -G localmediamanager localmediamanager'
  'python3 -B /repo/tools/test_fnos_shell_line_endings.py'
  'python3 -B /repo/tools/test_fnos_media_controller.py'
  'python3 -B /repo/tools/fnos_native_media_integration.py'
) -join "`n"
$arguments = @('run', '--rm', '--name', 'lmm-test-native-auth', '--pull', 'never',
  '--tmpfs', '/tmp:rw,exec,mode=1777,size=512m',
  '--mount', "type=bind,source=$repo,target=/repo,readonly",
  '--mount', "type=bind,source=$root,target=$daemonRoot",
  '--mount', 'type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock',
  '-e', "LMM_TEST_ROOT=$daemonRoot", '-e', "LMM_NATIVE_TEST_IMAGE=$ServerImage",
  'alpine:3.21', 'sh', '-c', $testCommand)
docker @arguments
if ($LASTEXITCODE -ne 0) { throw "Native media regression failed; fixture retained at $root" }
# Only this invocation's generated fixtures are removed. Docker volumes are never deleted.
$resolved = (Resolve-Path -LiteralPath $root).Path
if (-not $resolved.StartsWith($parent.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
    (Split-Path -Leaf $resolved) -notmatch '^fnos-native-auth-[0-9a-f]{32}$' -or
    ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
  throw 'Unsafe cleanup target'
}
Remove-Item -LiteralPath $resolved -Recurse -Force
Write-Output 'FNOS_MEDIA_AUTHORIZATION_REGRESSION=PASS (native controller + simulated official API + real Docker; not fnOS platform acceptance)'
