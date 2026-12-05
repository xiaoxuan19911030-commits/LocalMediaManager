import test from 'node:test'
import assert from 'node:assert/strict'
import fs from 'node:fs'
import path from 'node:path'

const repoRoot = path.resolve(import.meta.dirname, '..')

test('SectionTitle guards right action buttons against wrapping and squeezing', () => {
  const src = fs.readFileSync(path.join(repoRoot, 'src/components/ProductComponents.tsx'), 'utf8')
  assert.ok(src.includes("minWidth: 0, flex: '1 1 auto'"))
  assert.ok(src.includes('maxWidth: 680'))
  assert.ok(src.includes('flexShrink: 0'))
  assert.ok(src.includes("whiteSpace: 'nowrap'"))
})

test('LibrariesPage describes all four library types including read-only and folder collection use case', () => {
  const src = fs.readFileSync(path.join(repoRoot, 'src/pages/LibrariesPage.tsx'), 'utf8')
  assert.ok(src.includes('标准影片库'))
  assert.ok(src.includes('不移动原影片位置'))
  assert.ok(src.includes('只读资料库'))
  assert.ok(src.includes('Emby / MDCX / Kodi'))
  assert.ok(src.includes('普通媒体库'))
  assert.ok(src.includes('文件夹媒体库'))
  assert.ok(src.includes('AI短剧、剧集'))
  assert.ok(!src.includes('只读保护承诺：'))
})

test('Recent playback limits to 30 days and exposes manual clear action', () => {
  const collectionSrc = fs.readFileSync(path.join(repoRoot, 'src/pages/CollectionPage.tsx'), 'utf8')
  const wallSrc = fs.readFileSync(path.join(repoRoot, 'src/components/workspace/MovieWall.tsx'), 'utf8')
  const bridgeSrc = fs.readFileSync(path.join(repoRoot, 'src/services/bridge.ts'), 'utf8')

  assert.ok(collectionSrc.includes('playedWithinDays: 30'))
  assert.ok(collectionSrc.includes("label: clearingHistory ? '清理中…' : '清空播放记录'"))
  assert.ok(collectionSrc.includes('bridge.clearPlaybackHistory()'))
  assert.ok(wallSrc.includes("played: '最近播放'"))
  assert.ok(wallSrc.includes("defaults.playedWithinDays ? 'played'"))
  assert.ok(bridgeSrc.includes("if (filters.playedWithinDays && filters.playedWithinDays > 0) query.set('playedWithinDays', String(filters.playedWithinDays))"))
  assert.ok(bridgeSrc.includes("request<import('@/types/media').PlaybackHistoryClearResult>('/api/collections/history', { method: 'DELETE' })"))

  const programSrc = fs.readFileSync(path.join(repoRoot, 'backend/LocalMediaManager.Bridge/Program.cs'), 'utf8')
  const safeDeleteSrc = fs.readFileSync(path.join(repoRoot, 'backend/LocalMediaManager.Bridge/SafeDeleteWorkflow.cs'), 'utf8')
  assert.ok(safeDeleteSrc.includes('bool autoCleanupManagedResources = false'))
  assert.ok(programSrc.includes('autoCleanupManagedResources: true'))
})
