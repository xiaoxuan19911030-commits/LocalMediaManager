import test from 'node:test'
import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'

const repoRoot = path.resolve(import.meta.dirname, '..')

function read(relPath: string) {
  return fs.readFileSync(path.join(repoRoot, relPath), 'utf8')
}

test('AppShell hides AI Provider sidebar entry while keeping route registered', () => {
  const appShell = read('src/layouts/AppShell.tsx')
  assert.doesNotMatch(appShell, /['"]AI Provider['"]/)
  assert.doesNotMatch(appShell, /\/ai-providers/)
  const router = read('src/app/router.tsx')
  assert.match(router, /folder-collection\/:libraryId/)
  assert.match(router, /ai-providers/)
})

test('SettingsPage removes duplicate DiagnosticsCardWall from plugins tab while keeping diagnostics tab', () => {
  const settings = read('src/pages/SettingsPage.tsx')
  const diagnosticsIdx = settings.indexOf("category === 'diagnostics'")
  const pluginsIdx = settings.indexOf('function PluginsSection(')
  assert.ok(diagnosticsIdx > 0 && pluginsIdx > diagnosticsIdx)
  const pluginsBody = settings.slice(pluginsIdx)
  assert.doesNotMatch(pluginsBody, /<DiagnosticsCardWall/)
  const diagnosticsBlock = settings.slice(diagnosticsIdx, settings.indexOf("category === 'about'", diagnosticsIdx))
  assert.match(diagnosticsBlock, /<DiagnosticsCardWall/)
})

test('LibrariesPage provides unified top scan-all buttons and moves single-library scan to card menu', () => {
  const libraries = read('src/pages/LibrariesPage.tsx')
  const bridge = read('src/services/bridge.ts')
  assert.match(bridge, /scanAllLibraries:\s*\(fullScan = false, autoSync = true\)/)
  assert.match(libraries, /bridge\.scanAllLibraries\(fullScan, true\)/)
  assert.match(libraries, /scanAll\(false\)/)
  assert.match(libraries, /scanAll\(true\)/)
  assert.match(libraries, /单库增量扫描/)
  assert.match(libraries, /单库全量扫描/)
})

test('MovieWall collapses folder collections cleanly and FolderCollectionPage handles TV-series detail UX', () => {
  const movieWall = read('src/components/workspace/MovieWall.tsx')
  const mediaCard = read('src/components/MediaCard.tsx')
  const folderPage = read('src/pages/FolderCollectionPage.tsx')
  const bridge = read('src/services/bridge.ts')

  assert.match(movieWall, /collapseFolders:/)
  assert.match(movieWall, /\/folder-collection\/\$\{item\.folderLibraryId\}/)
  assert.doesNotMatch(movieWall, /folderSortOptions/)
  assert.match(mediaCard, /item\.isFolderCollection/)
  assert.match(mediaCard, /合集 · \$\{episodeCount\} 集/)
  assert.match(folderPage, /bridge\.folderCollectionDetail/)
  assert.match(folderPage, /bridge\.folderCollectionMovieIds/)
  assert.match(folderPage, /整夹重命名/)
  assert.match(folderPage, /整夹截图/)
  assert.match(bridge, /\/api\/libraries\/\$\{libraryId\}\/folder-collection/)
})
