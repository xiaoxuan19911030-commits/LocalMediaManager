import { execFileSync } from 'node:child_process'
import fs from 'node:fs'
import path from 'node:path'

const args = process.argv.slice(2)
const mode = args[0]
const targetDir = path.resolve(args[1] || '')

if (!args[1] || !['wipe', 'pre', 'post', 'clear-keep-gitkeep'].includes(mode)) {
  console.error('Usage: node scripts/clean-publish-dir.mjs <wipe|pre|post|clear-keep-gitkeep> <dir>')
  process.exit(1)
}

function unlinkForce(filePath) {
  try {
    fs.unlinkSync(filePath)
  } catch (err) {
    if (err && (err.code === 'EPERM' || err.code === 'EACCES')) {
      fs.chmodSync(filePath, 0o666)
      fs.unlinkSync(filePath)
    } else if (!err || err.code !== 'ENOENT') {
      throw err
    }
  }
}

function removeTreeSync(targetPath) {
  if (!fs.existsSync(targetPath)) return
  const stat = fs.lstatSync(targetPath)
  if (!stat.isDirectory() || stat.isSymbolicLink()) {
    unlinkForce(targetPath)
  } else {
    for (const entry of fs.readdirSync(targetPath, { withFileTypes: true })) {
      removeTreeSync(path.join(targetPath, entry.name))
    }
    try {
      fs.rmdirSync(targetPath)
    } catch {
      if (process.platform === 'win32' && fs.existsSync(targetPath)) {
        execFileSync('cmd.exe', ['/d', '/s', '/c', 'rmdir', '/s', '/q', targetPath], { stdio: 'ignore' })
      } else {
        throw new Error(`Failed to remove directory: ${targetPath}`)
      }
    }
  }
  if (fs.existsSync(targetPath)) {
    throw new Error(`Target still exists after deletion: ${targetPath}`)
  }
}

if (mode === 'wipe') {
  removeTreeSync(targetDir)
  process.exit(0)
}

if (mode === 'pre' || mode === 'clear-keep-gitkeep') {
  fs.mkdirSync(targetDir, { recursive: true })
  for (const entry of fs.readdirSync(targetDir)) {
    if (entry === '.gitkeep') continue
    removeTreeSync(path.join(targetDir, entry))
  }
  if (mode === 'clear-keep-gitkeep') {
    const keepFile = path.join(targetDir, '.gitkeep')
    if (!fs.existsSync(keepFile)) fs.writeFileSync(keepFile, '', 'utf8')
    console.log('Migration is bundled into LocalMediaManager.Bridge.exe (--migration).')
  }
  process.exit(0)
}

// mode === 'post': recursively unlink debug symbols, import libs, web.config,
// and redundant Migration apphost executable (Migration CLI runs via Bridge --migration).
let removed = 0
function isExtraneous(name) {
  const lower = name.toLowerCase()
  return (
    lower.endsWith('.pdb')
    || lower.endsWith('.lib')
    || lower === 'web.config'
    || lower === 'localmediamanager.migration.exe'
  )
}

function walkAndClean(dir, verifyOnly) {
  if (!fs.existsSync(dir)) return
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name)
    if (entry.isDirectory()) {
      walkAndClean(full, verifyOnly)
      continue
    }
    if (isExtraneous(entry.name)) {
      if (verifyOnly) {
        throw new Error(`Extraneous publish artifact remained after cleanup: ${full}`)
      }
      unlinkForce(full)
      removed += 1
    }
  }
}

walkAndClean(targetDir, false)
walkAndClean(targetDir, true)
console.log(`Cleaned ${removed} extraneous publish artifact(s) under ${targetDir}`)
