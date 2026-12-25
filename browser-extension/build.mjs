import { build } from 'vite'
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { execFileSync } from 'node:child_process'
import crypto from 'node:crypto'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const repoRoot = path.resolve(__dirname, '..')
const distDir = path.join(__dirname, 'dist')
const manifest = JSON.parse(fs.readFileSync(path.join(__dirname, 'manifest.json'), 'utf8'))
const version = manifest.version || '1.0.0'

fs.rmSync(distDir, { recursive: true, force: true })
fs.mkdirSync(distDir, { recursive: true })

const entries = [
  { name: 'serviceWorker', input: path.join(__dirname, 'src/background/serviceWorker.ts'), outDir: 'background', fileName: 'serviceWorker.js' },
  { name: 'lmmHandshake', input: path.join(__dirname, 'src/content/lmmHandshake.ts'), outDir: 'content', fileName: 'lmmHandshake.js' },
  { name: 'javbusAdapter', input: path.join(__dirname, 'src/content/javbusAdapter.ts'), outDir: 'content', fileName: 'javbusAdapter.js' },
  { name: 'popup', input: path.join(__dirname, 'src/popup/popup.ts'), outDir: 'popup', fileName: 'popup.js' },
]

for (const entry of entries) {
  await build({
    root: __dirname,
    configFile: false,
    publicDir: false,
    logLevel: 'warn',
    build: {
      copyPublicDir: false,
      outDir: path.join(distDir, entry.outDir),
      emptyOutDir: false,
      minify: false,
      sourcemap: false,
      lib: {
        entry: entry.input,
        name: `LmmExt_${entry.name}`,
        formats: ['iife'],
        fileName: () => entry.fileName,
      },
      rollupOptions: {
        output: {
          extend: false,
        },
      },
    },
  })
}

// Copy static assets (and strip any Vite default publicDir leaks)
for (const sub of ['background', 'content', 'popup']) {
  fs.rmSync(path.join(distDir, sub, 'webview-bootstrap.js'), { force: true })
}
const copies = [
  ['manifest.json', 'manifest.json'],
  ['src/content/styles.css', 'content/styles.css'],
  ['src/popup/popup.html', 'popup/popup.html'],
  ['src/popup/popup.css', 'popup/popup.css'],
]
for (const [srcRel, dstRel] of copies) {
  const dst = path.join(distDir, dstRel)
  fs.mkdirSync(path.dirname(dst), { recursive: true })
  fs.copyFileSync(path.join(__dirname, srcRel), dst)
}

const iconsOut = path.join(distDir, 'icons')
fs.mkdirSync(iconsOut, { recursive: true })
for (const file of fs.readdirSync(path.join(__dirname, 'icons'))) {
  if (file.endsWith('.png')) {
    fs.copyFileSync(path.join(__dirname, 'icons', file), path.join(iconsOut, file))
  }
}

// Package zip using strict POSIX forward-slash entry names so Chrome/Edge
// direct drag-and-drop zip installation unpacks every subdirectory cleanly.
// Build into an ASCII temp filename first, then rename via Node's native UTF-16
// Win32 API so Unicode Chinese filenames never trip Windows PowerShell codepages.
const releaseDir = path.join(repoRoot, 'artifacts', 'fnos-release')
fs.mkdirSync(releaseDir, { recursive: true })
const zipName = `Local Media Manager（浏览器插件）-${version}.zip`
const zipPath = path.join(releaseDir, zipName)
const tmpZipPath = path.join(releaseDir, `_tmp-lmm-ext-${version}.zip`)
if (fs.existsSync(zipPath)) fs.unlinkSync(zipPath)
if (fs.existsSync(tmpZipPath)) fs.unlinkSync(tmpZipPath)

const psZipScript = [
  'Add-Type -AssemblyName System.IO.Compression',
  'Add-Type -AssemblyName System.IO.Compression.FileSystem',
  `$src = (Resolve-Path "${distDir}").Path`,
  `$dst = "${tmpZipPath}"`,
  'if (Test-Path -LiteralPath $dst) { Remove-Item -LiteralPath $dst -Force }',
  '$zip = [System.IO.Compression.ZipFile]::Open($dst, [System.IO.Compression.ZipArchiveMode]::Create)',
  'try {',
  '  Get-ChildItem -LiteralPath $src -Recurse -File | ForEach-Object {',
  '    $rel = $_.FullName.Substring($src.Length).TrimStart("\\", "/").Replace("\\", "/")',
  '    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $rel, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null',
  '  }',
  '} finally {',
  '  $zip.Dispose()',
  '}',
].join('; ')

execFileSync('powershell.exe', ['-NoProfile', '-Command', psZipScript], { stdio: 'inherit' })

// Verify strict POSIX forward-slash zip entries (zero backslashes, zero stray files)
const verifyPs = [
  'Add-Type -AssemblyName System.IO.Compression.FileSystem',
  `$z = [System.IO.Compression.ZipFile]::OpenRead("${tmpZipPath}")`,
  'try {',
  '  $names = $z.Entries | ForEach-Object { $_.FullName }',
  '  $bad = $names | Where-Object { $_ -like "*\\*" -or $_ -like "*webview-bootstrap*" }',
  '  if ($bad.Count -gt 0) { throw ("Invalid zip entries: " + ($bad -join ", ")) }',
  '  if (-not ($names -contains "manifest.json") -or -not ($names -contains "background/serviceWorker.js")) { throw "Missing required extension files in zip" }',
  '} finally { $z.Dispose() }',
].join('; ')
execFileSync('powershell.exe', ['-NoProfile', '-Command', verifyPs], { stdio: 'inherit' })

fs.renameSync(tmpZipPath, zipPath)

const skipDesktopRootCopy = process.argv.includes('--skip-desktop-root-copy')
const desktopDir = path.join(process.env.USERPROFILE || 'C:\\Users\\Administrator', 'Desktop')
const desktopZip = path.join(desktopDir, zipName)
if (!skipDesktopRootCopy && fs.existsSync(desktopDir)) {
  fs.copyFileSync(zipPath, desktopZip)
}

const sha256 = crypto.createHash('sha256').update(fs.readFileSync(zipPath)).digest('hex')
const sizeBytes = fs.statSync(zipPath).size
console.log(`EXT_BUILD_OK version=${version} size=${sizeBytes} sha256=${sha256}`)
console.log(`EXT_DIST=${distDir}`)
console.log(`EXT_ZIP=${zipPath}`)
if (!skipDesktopRootCopy) {
  console.log(`EXT_DESKTOP_ZIP=${desktopZip}`)
}
