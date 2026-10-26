param(
  [int]$Port = 47901,
  [string]$ImagePath
)
$ErrorActionPreference = 'Stop'
if (-not $ImagePath) { throw 'ImagePath is required and must point to an isolated fixture image.' }
$bytes = [IO.File]::ReadAllBytes((Resolve-Path $ImagePath))
$listener = [Net.HttpListener]::new(); $listener.Prefixes.Add("http://127.0.0.1:$Port/"); $listener.Start()
Write-Output "MOCK_PROVIDER_ORIGIN=http://127.0.0.1:$Port"
try {
  while ($listener.IsListening) {
    $context = $listener.GetContext(); $path = $context.Request.Url.AbsolutePath
    if ($path -in '/poster.jpg','/fanart.jpg','/actor.jpg') {
      $context.Response.ContentType = 'image/jpeg'; $context.Response.ContentLength64 = $bytes.Length
      $context.Response.OutputStream.Write($bytes,0,$bytes.Length)
    } elseif ($path -like '/health*') {
      $payload = [Text.Encoding]::UTF8.GetBytes('{"status":"ok","provider":"Mock"}')
      $context.Response.ContentType = 'application/json'; $context.Response.OutputStream.Write($payload,0,$payload.Length)
    } else { $context.Response.StatusCode = 404 }
    $context.Response.Close()
  }
} finally { $listener.Stop(); $listener.Close() }
