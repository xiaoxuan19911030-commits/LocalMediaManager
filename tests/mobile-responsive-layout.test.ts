import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '..')

test('mobile LAN layout configures safe viewport, drawer, bottom nav, landscape cutout, and inline theater video', () => {
  const html = readFileSync(resolve(root, 'index.html'), 'utf8')
  const shell = readFileSync(resolve(root, 'src/layouts/AppShell.tsx'), 'utf8')
  assert.match(html, /viewport-fit=cover/)
  assert.match(shell, /\(pointer:\s*coarse\) and \(max-height:540px\)/)
  assert.match(shell, /<Drawer\b/)
  assert.match(shell, /<BottomNavigation\b/)
  assert.match(shell, /<video[^>]+playsInline/)
  assert.match(shell, /webkit-playsinline/)
  assert.match(shell, /x5-playsinline/)
  assert.match(shell, /safe-area-inset-bottom/)
  assert.match(shell, /safe-area-inset-left/)
  assert.match(shell, /safe-area-inset-right/)
})

test('movie wall cards and workspace chrome support mobile 2-column grid, touch menu, and safe pagination', () => {
  const mediaCard = readFileSync(resolve(root, 'src/components/MediaCard.tsx'), 'utf8')
  const pagination = readFileSync(resolve(root, 'src/components/workspace/FloatingPagination.tsx'), 'utf8')
  const workspace = readFileSync(resolve(root, 'src/components/workspace/Workspace.tsx'), 'utf8')
  const movieWall = readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const settings = readFileSync(resolve(root, 'src/pages/SettingsPage.tsx'), 'utf8')

  assert.match(mediaCard, /posterOrientation === 'portrait' \? 'repeat\(2, minmax\(0, 1fr\)\)' : '1fr'/)
  assert.match(mediaCard, /aria-label="更多操作"/)
  assert.match(pagination, /calc\(68px \+ env\(safe-area-inset-bottom\)\)/)
  assert.match(workspace, /flexWrap:\s*compact \? \{ xs: 'wrap', md: 'nowrap' \} : 'wrap'/)
  assert.match(movieWall, /overflowX:\s*\{ xs: 'auto', md: 'visible' \}/)
  assert.match(settings, /flexDirection:\s*\{ xs: 'row', lg: 'column' \}/)
})

test('movie wall provides recent 7-day sort option, missing-media status option, and bridge forwards recentDays', () => {
  const movieWall = readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const bridge = readFileSync(resolve(root, 'src/services/bridge.ts'), 'utf8')
  assert.match(movieWall, /value:\s*'recent7',\s*label:\s*'最近 7 天新增'/)
  assert.match(movieWall, /value:\s*'missing-media',\s*label:\s*'仅看缺失文件'/)
  assert.match(bridge, /query\.set\('recentDays', String\(filters\.recentDays\)\)/)
})
