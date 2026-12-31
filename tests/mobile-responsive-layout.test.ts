import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'

const root = resolve(import.meta.dirname, '..')

test('mobile LAN layout configures safe viewport, drawer, bottom nav, landscape cutout, and Scheme A native handoff', () => {
  const html = readFileSync(resolve(root, 'index.html'), 'utf8')
  const shell = readFileSync(resolve(root, 'src/layouts/AppShell.tsx'), 'utf8')
  assert.match(html, /viewport-fit=cover/)
  assert.match(shell, /\(pointer:\s*coarse\) and \(max-height:540px\)/)
  assert.match(shell, /<Drawer\b/)
  assert.match(shell, /<BottomNavigation\b/)
  assert.match(shell, /mountArtPlayerCore/)
  assert.match(shell, /showArtControls:true/)
  assert.match(shell, /enterMobileFullscreen/)
  assert.match(shell, /safe-area-inset-bottom/)
  assert.match(shell, /safe-area-inset-left/)
  assert.match(shell, /safe-area-inset-right/)
})

test('movie wall cards and workspace chrome support mobile 3-column grid, touch menu, and safe pagination', () => {
  const mediaCard = readFileSync(resolve(root, 'src/components/MediaCard.tsx'), 'utf8')
  const pagination = readFileSync(resolve(root, 'src/components/workspace/FloatingPagination.tsx'), 'utf8')
  const workspace = readFileSync(resolve(root, 'src/components/workspace/Workspace.tsx'), 'utf8')
  const movieWall = readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const settings = readFileSync(resolve(root, 'src/pages/SettingsPage.tsx'), 'utf8')

  assert.match(mediaCard, /posterOrientation === 'portrait' \? 'repeat\(3, minmax\(0, 1fr\)\)' : 'repeat\(2, minmax\(0, 1fr\)\)'/)
  assert.match(mediaCard, /aria-label="更多操作"/)
  assert.match(pagination, /calc\(58px \+ env\(safe-area-inset-bottom\)\)/)
  assert.match(workspace, /flexWrap:\s*compact \? \{ xs: 'wrap', md: 'nowrap' \} : 'wrap'/)
  assert.match(movieWall, /overflowX:\s*\{ xs: 'auto', md: 'visible' \}/)
  assert.match(settings, /flexDirection:\s*\{ xs: 'row', lg: 'column' \}/)
})

test('movie wall provides recent 7-day sort option, missing-media status option, and bridge forwards recentDays', () => {
  const movieWall = readFileSync(resolve(root, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const bridge = readFileSync(resolve(root, 'src/services/bridge.ts'), 'utf8')
  assert.match(movieWall, /recent7:\s*'最近 7 天新增'/)
  assert.match(movieWall, /value:\s*'missing-media',\s*label:\s*'仅看缺失文件'/)
  assert.match(bridge, /query\.set\('recentDays', String\(filters\.recentDays\)\)/)
})

test('mobile UI polish prevents horizontal overflow, removes redundant top bar, and applies viewing-first density', () => {
  const shell = readFileSync(resolve(root, 'src/layouts/AppShell.tsx'), 'utf8')
  const detail = readFileSync(resolve(root, 'src/pages/MovieDetailPage.tsx'), 'utf8')
  const settings = readFileSync(resolve(root, 'src/pages/SettingsPage.tsx'), 'utf8')
  const entity = readFileSync(resolve(root, 'src/pages/EntityPage.tsx'), 'utf8')
  const home = readFileSync(resolve(root, 'src/pages/HomePage.tsx'), 'utf8')
  const tags = readFileSync(resolve(root, 'src/pages/TagCategoriesPage.tsx'), 'utf8')
  const actorDetail = readFileSync(resolve(root, 'src/pages/ActorDetailPage.tsx'), 'utf8')

  assert.match(shell, /max-height:540px\) and \(max-width:1024px\)/)
  assert.match(shell, /preload:mobileCompatMode\|\|activeMobileDirectStream\?'auto':'metadata'/)
  assert.doesNotMatch(shell, /aria-label="打开菜单"/)
  assert.match(detail, /display:\s*\{\s*xs:\s*'none',\s*md:\s*'block'\s*\}/)
  assert.doesNotMatch(detail, /资料状态与文件管理/)
  assert.match(detail, /mobileInfoOpen/)
  assert.match(settings, /gridTemplateColumns:\s*\{\s*xs:\s*'minmax\(0, 1fr\)',\s*lg:\s*'230px minmax\(0,1fr\)'/)
  assert.match(settings, /mobileSettingsLevel/)
  assert.match(entity, /xs:\s*'wrap',\s*md:\s*'nowrap'/)
  assert.match(home, /xs:\s*'repeat\(3, minmax\(0, 1fr\)\)'/)
  assert.match(tags, /gridTemplateColumns:\s*'repeat\(2, minmax\(0, 1fr\)\)'/)
  assert.match(actorDetail, /aria-label="演员更多操作"/)
})

test('public cinema keeps its keyboard and pagination scroll target inside the viewport', () => {
  const workspace = readFileSync(resolve(root, 'src/components/CamouflageWorkspace.tsx'), 'utf8')
  const shell = workspace.match(/<Box sx=\{\{ display: 'flex', [^>]+>\s*\{!isMobile \?/)?.[0] ?? ''
  const main = workspace.match(/<Box\s+component="main"[^>]*>/)?.[0] ?? ''

  assert.match(shell, /\bheight: '100%'/)
  assert.match(main, /ref=\{mainRef\}/)
  assert.match(main, /tabIndex=\{0\}/)
  assert.match(main, /overflowY: 'auto'/)
})
